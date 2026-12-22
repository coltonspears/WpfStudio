using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Import;

/// <summary>
/// The <c>.http</c> and <c>.rest</c> files of Visual Studio and VS Code's REST Client: requests separated by <c>###</c>,
/// <c>@name = value</c> variables, <c>{{name}}</c> placeholders, <c># @name</c> to name a request, then the request line,
/// headers, a blank line and the body. A reference to another request's response, such as
/// <c>{{login.response.body.$.token}}</c>, becomes a capture on that request into a variable of exactly that name, so
/// the chain works as it did there.
/// </summary>
public static partial class HttpFile
{
    public const int MaxCharacters = 8 * 1024 * 1024;
    public const int MaxRequests = 5000;
    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS", "TRACE", "CONNECT", .. ApiRequestBuilder.Methods];

    public static bool LooksLikeHttpFile(string location) =>
        location.EndsWith(".http", StringComparison.OrdinalIgnoreCase) || location.EndsWith(".rest", StringComparison.OrdinalIgnoreCase);

    /// <exception cref="FormatException">The text holds no request.</exception>
    public static (ApiCollection Collection, IReadOnlyList<string> Warnings) Import(string text, string location)
    {
        if (text.Length > MaxCharacters) throw new FormatException($"The file is larger than {MaxCharacters / (1024 * 1024)} MB.");
        var warnings = new List<string>();
        // The location may be a Windows path or an address whichever system reads it.
        var name = Path.GetFileNameWithoutExtension(location[(location.LastIndexOfAny(['/', '\\']) + 1)..]);
        var collection = new ApiCollection
        {
            Name = name.Length > 0 ? name : "Imported requests",
            Source = new ApiSource { Format = location.EndsWith(".rest", StringComparison.OrdinalIgnoreCase) ? ".rest file" : ".http file", Location = location },
        };
        // The name other requests use in {{name.response…}}: the # @name, or the request's name when it has none.
        var references = new List<(string Name, ApiRequest Request)>();
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var block = new List<string>();
        string? separatorTitle = null;
        foreach (var line in lines)
        {
            if (line.StartsWith("###", StringComparison.Ordinal))
            {
                Read(block, separatorTitle);
                block.Clear();
                separatorTitle = line[3..].Trim();
                continue;
            }
            block.Add(line);
        }
        Read(block, separatorTitle);
        if (collection.Requests.Count == 0) throw new FormatException("No request was found. A .http file has lines such as GET https://example.com/items, separated by ###.");
        LinkResponseReferences(references, warnings);
        return (collection, warnings);

        void Read(List<string> lines, string? title)
        {
            if (collection.Requests.Count >= MaxRequests) return;
            string? referenceName = null;
            var noRedirect = false;
            var captures = new List<ResponseCapture>();
            var i = 0;
            // Comments, variables and directives come before the request line.
            for (; i < lines.Count; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith('#') || line.StartsWith("//", StringComparison.Ordinal))
                {
                    var comment = line.TrimStart('#', '/').Trim();
                    if (comment.StartsWith("@name", StringComparison.Ordinal) && comment.Length > 5 && (comment[5] is ' ' or '\t' or '=')) referenceName = comment[5..].Trim().TrimStart('=').Trim();
                    else if (comment.StartsWith("@no-redirect", StringComparison.Ordinal)) noRedirect = true;
                    // What Export writes for a capture, which this format has no way to declare.
                    else if (CaptureComment().Match(comment) is { Success: true } captured && Sources.TryGetValue(captured.Groups["source"].Value, out var source))
                        captures.Add(new ResponseCapture { Variable = captured.Groups["variable"].Value.Trim(), Source = source, Expression = captured.Groups["expression"].Value.Trim() });
                    continue;
                }
                if (Variable().Match(line) is { Success: true } variable)
                {
                    var key = variable.Groups["name"].Value;
                    var value = variable.Groups["value"].Value.Trim();
                    collection.Variables.RemoveAll(existing => existing.Key == key);
                    collection.Variables.Add(new KeyValue(key, value));
                    continue;
                }
                break;
            }
            if (i >= lines.Count) return;

            var requestLine = lines[i++].Trim();
            var (method, url) = RequestLine(requestLine);
            // REST Client lets the query continue on the next lines, each starting with ? or &.
            while (i < lines.Count && lines[i].Trim() is { Length: > 0 } more && (more[0] is '?' or '&'))
            {
                url += more;
                i++;
            }
            var request = new ApiRequest { Method = method, Settings = new RequestSettings { FollowRedirects = !noRedirect } };
            var (address, query) = RequestUrl.Split(url);
            request.Url = address;
            request.Query = query;
            request.PathParameters = RequestUrl.SynchronizePathParameters(address, []);
            for (; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.Trim().Length == 0)
                {
                    i++;
                    break;
                }
                if (line.TrimStart().StartsWith('#') || line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                var colon = line.IndexOf(':', StringComparison.Ordinal);
                if (colon <= 0)
                {
                    warnings.Add($"'{Shorten(line.Trim())}' is not a header and was left out.");
                    continue;
                }
                request.Headers.Add(new KeyValue(line[..colon].Trim(), line[(colon + 1)..].Trim()));
            }
            var bodyLines = lines.Skip(i).ToList();
            // Trailing blank lines and comment lines after the body belong to the separator, not to the body.
            while (bodyLines.Count > 0 && bodyLines[^1].Trim().Length == 0) bodyLines.RemoveAt(bodyLines.Count - 1);
            Body(request, bodyLines, warnings);
            request.Name = Name(title, referenceName) ?? method + " " + (address.Length > 60 ? address[..60] + "…" : address);
            foreach (var capture in captures.Where(capture => !request.Captures.Exists(existing => existing.Variable == capture.Variable))) request.Captures.Add(capture);
            collection.Requests.Add(request);
            references.Add((referenceName ?? request.Name, request));
        }
    }

    /// <summary>
    /// The request's name. Export writes "### Folder / Get order" and "# @name Getorder": the title's end that
    /// <c>@name</c> was made from is the name. Otherwise <c>@name</c> wins, then the title.
    /// </summary>
    private static string? Name(string? title, string? reference)
    {
        if (title is not { Length: > 0 }) return reference;
        if (reference is null) return title;
        for (var start = 0; ;)
        {
            if (RequestName(title[start..]) == reference) return title[start..];
            var next = title.IndexOf(" / ", start, StringComparison.Ordinal);
            if (next < 0) return reference;
            start = next + 3;
        }
    }

    private static readonly Dictionary<string, CaptureSource> Sources = Enum.GetValues<CaptureSource>().ToDictionary(source => ResponseTestRules.Label(source).ToLowerInvariant(), StringComparer.Ordinal);

    private static (string Method, string Url) RequestLine(string line)
    {
        // "GET https://x HTTP/1.1", "https://x" alone (a GET), or "POST {{baseUrl}}/items".
        var version = HttpVersion().Match(line);
        if (version.Success) line = line[..version.Index].TrimEnd();
        var space = line.IndexOfAny([' ', '\t']);
        if (space > 0 && Methods.Contains(line[..space].ToUpperInvariant(), StringComparer.Ordinal)) return (line[..space].ToUpperInvariant(), line[(space + 1)..].Trim());
        return ("GET", line);
    }

    private static void Body(ApiRequest request, List<string> lines, List<string> warnings)
    {
        if (lines.Count == 0) return;
        var contentType = request.Headers.LastOrDefault(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value ?? "";
        var graphQL = request.Headers.FindIndex(header => header.Key.Equals("X-Request-Type", StringComparison.OrdinalIgnoreCase) && header.Value.Equals("GraphQL", StringComparison.OrdinalIgnoreCase));
        var text = string.Join("\n", lines);
        if (graphQL >= 0)
        {
            request.Headers.RemoveAt(graphQL);
            request.BodyMode = BodyMode.GraphQL;
            // The query, a blank line, then the variables as JSON.
            var split = text.IndexOf("\n\n", StringComparison.Ordinal);
            var variables = split < 0 ? "" : text[(split + 2)..].Trim();
            var looksLikeVariables = variables.StartsWith('{');
            request.Body = (looksLikeVariables ? text[..split] : text).Trim();
            request.GraphQLVariables = looksLikeVariables ? variables : "";
            RemoveContentType(request, "application/json");
            return;
        }
        if (lines.Count == 1 && lines[0].TrimStart().StartsWith("< ", StringComparison.Ordinal))
        {
            request.BodyMode = BodyMode.File;
            request.BodyFilePath = lines[0].TrimStart()[2..].Trim();
            if (!Path.IsPathRooted(request.BodyFilePath)) warnings.Add($"The body file '{request.BodyFilePath}' is relative to the .http file's folder; check the path under Body.");
            return;
        }
        if (contentType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            request.BodyMode = BodyMode.FormUrlEncoded;
            // Lines of a form may be split before each &.
            foreach (var pair in string.Concat(lines.Select(line => line.Trim())).Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var equals = pair.IndexOf('=', StringComparison.Ordinal);
                request.Form.Add(equals < 0 ? new KeyValue(Decode(pair), "") : new KeyValue(Decode(pair[..equals]), Decode(pair[(equals + 1)..])));
            }
            RemoveContentType(request, "application/x-www-form-urlencoded");
            return;
        }
        request.BodyMode = contentType.Contains("json", StringComparison.OrdinalIgnoreCase) ? BodyMode.Json : contentType.Contains("xml", StringComparison.OrdinalIgnoreCase) ? BodyMode.Xml : BodyMode.Text;
        request.Body = text;
        RemoveContentType(request, request.BodyMode switch { BodyMode.Json => "application/json", BodyMode.Xml => "application/xml", _ => "text/plain" });
        if (contentType.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase))
            warnings.Add($"'{request.Name}' has a multipart body; it is kept as written, with its Content-Type header. Lines such as '< ./file' in it are sent as text.");
    }

    // A header that only repeats what the body kind sends is dropped, so the request reads as it would have been made here.
    private static void RemoveContentType(ApiRequest request, string implied) =>
        request.Headers.RemoveAll(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) && header.Value.Trim().Equals(implied, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// <c>{{login.response.body.$.token}}</c> and <c>{{login.response.headers.Location}}</c>: a capture on the request named
    /// login, into a variable named exactly that, so the placeholder fills in once login has been sent.
    /// </summary>
    private static void LinkResponseReferences(List<(string Name, ApiRequest Request)> references, List<string> warnings)
    {
        var byName = references.GroupBy(entry => entry.Name, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First().Request, StringComparer.Ordinal);
        var texts = references.Select(entry => entry.Request).SelectMany(request => new[] { request.Url, request.Body, request.GraphQLVariables }
            .Concat(request.Headers.Select(header => header.Value)).Concat(request.Query.Select(row => row.Value)).Concat(request.Form.Select(row => row.Value)));
        foreach (var text in texts)
            foreach (Match match in ResponseReference().Matches(text))
            {
                var variable = match.Groups["all"].Value.Trim();
                var source = match.Groups["request"].Value;
                if (!byName.TryGetValue(source, out var target))
                {
                    warnings.Add($"{{{{{variable}}}}} refers to a request named '{source}', which the file does not have.");
                    continue;
                }
                if (target.Captures.Exists(capture => capture.Variable == variable)) continue;
                var part = match.Groups["part"].Value;
                var rest = match.Groups["rest"].Value;
                ResponseCapture? capture = part switch
                {
                    "body" when rest is "*" or "" => new ResponseCapture { Variable = variable, Source = CaptureSource.Body },
                    "body" when rest.StartsWith('$') => new ResponseCapture { Variable = variable, Source = CaptureSource.JsonValue, Expression = rest },
                    "headers" when rest.Length > 0 => new ResponseCapture { Variable = variable, Source = CaptureSource.Header, Expression = rest },
                    _ => null,
                };
                if (capture is null)
                {
                    warnings.Add($"{{{{{variable}}}}} uses an XPath or a part of the response that cannot be captured; set a capture on '{source}' by hand.");
                    continue;
                }
                target.Captures.Add(capture);
            }
    }

    // ------------------------------------------------------------------ writing

    /// <summary>
    /// A collection, or one folder of it, as a <c>.http</c> file Visual Studio and VS Code can send. Credentials are left
    /// out: a token or password typed into a sign-in becomes a <c>{{variable}}</c> to fill in, and secret variables are
    /// declared empty. Tests are not part of the format; captures are not either, so a comment lists them.
    /// </summary>
    public static string Export(ApiCollection collection, ApiFolder? folder = null)
    {
        var clean = ApiImporter.WithoutSecrets(collection);
        var builder = new StringBuilder();
        builder.Append("# ").Append(OneLine(collection.Name)).Append(folder is null ? "" : " / " + OneLine(folder.Name)).Append('\n');
        builder.Append("# Exported from WpfStudio. Secret variables are declared empty: fill them in, or set them in an environment file.\n\n");
        foreach (var variable in clean.Variables.Where(variable => variable.Enabled && IsVariableName(variable.Key.Trim())))
            builder.Append('@').Append(variable.Key.Trim()).Append(" = ").Append(variable.Secret ? "" : OneLine(variable.Value)).Append('\n');
        var requests = folder is null
            ? Requests(clean.Folders, clean.Requests, "")
            : FindFolder(clean.Folders, folder.Id) is { } found ? Requests(found.Folders, found.Requests, "") : [];
        foreach (var (request, path) in requests)
        {
            builder.Append("\n### ").Append(OneLine(path.Length > 0 ? path + " / " + request.Name : request.Name)).Append('\n');
            Write(builder, request, ApiRequestBuilder.EffectiveAuth(request, clean));
        }
        return builder.ToString();
    }

    private static List<(ApiRequest Request, string Path)> Requests(List<ApiFolder> folders, List<ApiRequest> requests, string path)
    {
        var list = new List<(ApiRequest, string)>();
        foreach (var folder in folders) list.AddRange(Requests(folder.Folders, folder.Requests, path.Length == 0 ? folder.Name : path + " / " + folder.Name));
        list.AddRange(requests.Select(request => (request, path)));
        return list;
    }

    private static ApiFolder? FindFolder(List<ApiFolder> folders, string id)
    {
        foreach (var folder in folders)
        {
            if (folder.Id == id) return folder;
            if (FindFolder(folder.Folders, id) is { } found) return found;
        }
        return null;
    }

    private static void Write(StringBuilder builder, ApiRequest request, ApiAuth auth)
    {
        var name = RequestName(request.Name);
        if (name.Length > 0) builder.Append("# @name ").Append(name).Append('\n');
        if (!request.Settings.FollowRedirects) builder.Append("# @no-redirect\n");
        foreach (var capture in request.Captures.Where(capture => capture.Enabled && capture.Variable.Trim().Length > 0))
            builder.Append("# Captures ").Append(OneLine(capture.Variable.Trim())).Append(" from ").Append(ResponseTestRules.Label(capture.Source).ToLowerInvariant())
                .Append(ResponseTestRules.NeedsExpression(capture.Source) ? " " + OneLine(capture.Expression) : "").Append(" in WpfStudio.\n");
        // Path parameters with a value are written into the address; the .http format has no table for them.
        var address = request.Url;
        foreach (var parameter in request.PathParameters.Where(row => row.Enabled && row.Value.Length > 0))
            address = address.Replace("{" + parameter.Key + "}", parameter.Value, StringComparison.Ordinal).Replace("/:" + parameter.Key, "/" + parameter.Value, StringComparison.Ordinal);
        var query = request.Query.ToList();
        if (auth is { Kind: AuthKind.ApiKey, KeyLocation: ApiKeyLocation.Query } && auth.KeyName.Trim().Length > 0) query.Add(new KeyValue(auth.KeyName.Trim(), Reference(auth.KeyValue, "apiKey")));
        builder.Append(request.Method.Trim().Length > 0 ? request.Method.Trim().ToUpperInvariant() : "GET").Append(' ').Append(OneLine(RequestUrl.Compose(address, query))).Append('\n');
        var headers = request.Headers.Where(row => row.Enabled && row.Key.Trim().Length > 0).Select(row => (Name: row.Key.Trim(), row.Value)).ToList();
        bool Has(string header) => headers.Exists(existing => existing.Name.Equals(header, StringComparison.OrdinalIgnoreCase));
        switch (auth.Kind)
        {
            case AuthKind.Bearer when !Has("Authorization"):
                headers.Add(("Authorization", "Bearer " + Reference(auth.Token, "token")));
                break;
            case AuthKind.OAuth2 when !Has("Authorization"):
                headers.Add(("Authorization", "Bearer {{accessToken}}"));
                break;
            // REST Client's form: it encodes the pair itself.
            case AuthKind.Basic when !Has("Authorization"):
                headers.Add(("Authorization", "Basic " + auth.UserName + ":" + Reference(auth.Password, "password")));
                break;
            case AuthKind.ApiKey when auth.KeyLocation == ApiKeyLocation.Header && auth.KeyName.Trim().Length > 0 && !Has(auth.KeyName.Trim()):
                headers.Add((auth.KeyName.Trim(), Reference(auth.KeyValue, "apiKey")));
                break;
        }
        var contentType = request.BodyMode switch
        {
            BodyMode.Json or BodyMode.GraphQL => "application/json",
            BodyMode.Xml => "application/xml",
            BodyMode.Text => "text/plain",
            BodyMode.FormUrlEncoded => "application/x-www-form-urlencoded",
            _ => null,
        };
        if (contentType is not null && !Has("Content-Type")) headers.Add(("Content-Type", contentType));
        const string Boundary = "WpfStudioBoundary";
        if (request.BodyMode == BodyMode.Multipart && !Has("Content-Type")) headers.Add(("Content-Type", "multipart/form-data; boundary=" + Boundary));
        if (request.BodyMode == BodyMode.GraphQL) headers.Add(("X-REQUEST-TYPE", "GraphQL"));
        foreach (var (header, value) in headers) builder.Append(OneLine(header)).Append(": ").Append(OneLine(value)).Append('\n');
        switch (request.BodyMode)
        {
            case BodyMode.Json or BodyMode.Text or BodyMode.Xml when request.Body.Length > 0:
                builder.Append('\n').Append(SafeBody(request.Body)).Append('\n');
                break;
            case BodyMode.GraphQL:
                builder.Append('\n').Append(SafeBody(request.Body.Trim())).Append('\n');
                if (request.GraphQLVariables.Trim().Length > 0) builder.Append('\n').Append(SafeBody(request.GraphQLVariables.Trim())).Append('\n');
                break;
            case BodyMode.FormUrlEncoded:
                builder.Append('\n').Append(string.Join("\n&", request.Form.Where(row => row.Enabled && row.Key.Length > 0).Select(row => Encode(row.Key) + "=" + Encode(row.Value)))).Append('\n');
                break;
            case BodyMode.Multipart:
                builder.Append('\n');
                foreach (var row in request.Form.Where(row => row.Enabled && row.Key.Length > 0))
                {
                    builder.Append("--").Append(Boundary).Append('\n');
                    builder.Append("Content-Disposition: form-data; name=\"").Append(OneLine(row.Key).Replace("\"", "%22", StringComparison.Ordinal)).Append('"');
                    if (row.IsFile) builder.Append("; filename=\"").Append(Path.GetFileName(OneLine(row.Value)).Replace("\"", "%22", StringComparison.Ordinal)).Append("\"\n\n< ").Append(OneLine(row.Value)).Append('\n');
                    else builder.Append("\n\n").Append(SafeBody(row.Value)).Append('\n');
                }
                builder.Append("--").Append(Boundary).Append("--\n");
                break;
            case BodyMode.File when request.BodyFilePath.Trim().Length > 0:
                builder.Append("\n< ").Append(OneLine(request.BodyFilePath.Trim())).Append('\n');
                break;
        }
    }

    /// <summary>A typed-in credential is written as a variable to fill in; a reference to a variable stays as it is.</summary>
    private static string Reference(string value, string fallback) => ApiImporter.IsReference(value) && value.Trim().Length > 0 ? value.Trim() : "{{" + fallback + "}}";

    /// <summary>A body line that starts with ### would end the request early; a space in front keeps it in the body.</summary>
    private static string SafeBody(string text) => string.Join("\n", text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(line => line.StartsWith("###", StringComparison.Ordinal) ? " " + line : line));

    private static string OneLine(string text) => text.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);

    private static string RequestName(string name) => new(name.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').ToArray());

    internal static bool IsVariableName(string name) => name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    private static string Encode(string value) => value.Contains("{{", StringComparison.Ordinal) ? value : Uri.EscapeDataString(value);

    private static string Decode(string text)
    {
        if (text.Contains("{{", StringComparison.Ordinal)) return text;
        try
        {
            return Uri.UnescapeDataString(text.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return text;
        }
    }

    private static string Shorten(string text) => text.Length > 60 ? text[..60] + "…" : text;

    [GeneratedRegex(@"^@(?<name>[A-Za-z_][A-Za-z0-9_.\-]*)\s*=(?<value>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Variable();

    [GeneratedRegex(@"^Captures (?<variable>.+?) from (?<source>json value|header|regex group in the body|whole body|status code)(?: (?<expression>.*))? in WpfStudio\.$", RegexOptions.CultureInvariant)]
    private static partial Regex CaptureComment();

    [GeneratedRegex(@"\s+HTTP/\d(\.\d)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex HttpVersion();

    [GeneratedRegex(@"\{\{\s*(?<all>(?<request>[A-Za-z_][A-Za-z0-9_\-]*)\.response\.(?<part>body|headers)(\.(?<rest>[^{}]*?))?)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex ResponseReference();
}
