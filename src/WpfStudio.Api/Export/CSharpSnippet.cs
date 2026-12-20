using System.Globalization;
using System.Text;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Export;

/// <summary>The request as an async C# method over <see cref="HttpClient"/>, ready to paste into a class.</summary>
internal static class CSharpSnippet
{
    private static readonly string[] KnownMethods = ["Get", "Post", "Put", "Patch", "Delete", "Head", "Options", "Trace"];

    public static string Generate(RequestSnapshot request)
    {
        var builder = new StringBuilder();
        var known = KnownMethods.FirstOrDefault(method => method.Equals(request.Method, StringComparison.OrdinalIgnoreCase));
        var typedContentType = request.Headers.LastOrDefault(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) is { Key: not null } typed ? typed.Value : null;
        var contentHeaders = request.Headers.Where(header => ApiRequestBuilder.IsContentHeader(header.Key) && !header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).ToList();
        var needsHeadersNamespace = false;

        var body = new StringBuilder();
        body.Append("    using var request = new HttpRequestMessage(").Append(known is null ? "new HttpMethod(" + Literal(request.Method) + ")" : "HttpMethod." + known).Append(", ").Append(Literal(request.Address.AbsoluteUri)).Append(");\n");
        foreach (var header in request.AllHeaders(basicAsHeader: true, withContentType: false).Where(header => !ApiRequestBuilder.IsContentHeader(header.Key)))
            body.Append("    request.Headers.TryAddWithoutValidation(").Append(Literal(header.Key)).Append(", ").Append(Literal(header.Value)).Append(");\n");
        var hasContent = true;
        switch (request.BodyMode)
        {
            case BodyMode.Json or BodyMode.Xml or BodyMode.Text or BodyMode.GraphQL:
                var mediaType = typedContentType ?? request.ContentType ?? "text/plain";
                // The three-argument constructor takes a bare media type; one with parameters is parsed onto the content instead.
                var simple = !mediaType.Contains(';', StringComparison.Ordinal) && mediaType.Contains('/', StringComparison.Ordinal);
                body.Append("    request.Content = new StringContent(").Append(TextLiteral(request.Text, "        ")).Append(", Encoding.UTF8").Append(simple ? ", " + Literal(mediaType) : "").Append(");\n");
                if (!simple)
                {
                    body.Append("    request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(").Append(Literal(mediaType)).Append(");\n");
                    needsHeadersNamespace = true;
                }
                break;
            case BodyMode.FormUrlEncoded:
                body.Append("    request.Content = new FormUrlEncodedContent(\n    [\n");
                foreach (var row in request.Form) body.Append("        new(").Append(Literal(row.Key)).Append(", ").Append(Literal(row.Value)).Append("),\n");
                body.Append("    ]);\n");
                if (typedContentType is not null)
                {
                    body.Append("    request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(").Append(Literal(typedContentType)).Append(");\n");
                    needsHeadersNamespace = true;
                }
                break;
            case BodyMode.Multipart:
                body.Append("    var form = new MultipartFormDataContent();\n");
                foreach (var row in request.Form)
                {
                    if (row.IsFile) body.Append("    form.Add(new StreamContent(File.OpenRead(").Append(Literal(row.Value)).Append(")), ").Append(Literal(row.Key)).Append(", ").Append(Literal(FileName(row.Value))).Append(");\n");
                    else body.Append("    form.Add(new StringContent(").Append(Literal(row.Value)).Append("), ").Append(Literal(row.Key)).Append(");\n");
                }
                body.Append("    request.Content = form;\n");
                break;
            case BodyMode.File when request.FilePath.Length > 0:
                body.Append("    request.Content = new StreamContent(File.OpenRead(").Append(Literal(request.FilePath)).Append("));\n");
                body.Append("    request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(").Append(Literal(typedContentType ?? MediaTypes.ForFile(request.FilePath))).Append(");\n");
                needsHeadersNamespace = true;
                break;
            default:
                hasContent = false;
                if (contentHeaders.Count > 0 || typedContentType is not null)
                {
                    body.Append("    request.Content = new ByteArrayContent([]);\n");
                    hasContent = true;
                }
                if (typedContentType is not null)
                {
                    body.Append("    request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(").Append(Literal(typedContentType)).Append(");\n");
                    needsHeadersNamespace = true;
                }
                break;
        }
        if (hasContent)
            foreach (var header in contentHeaders)
                body.Append("    request.Content.Headers.TryAddWithoutValidation(").Append(Literal(header.Key)).Append(", ").Append(Literal(header.Value)).Append(");\n");

        if (needsHeadersNamespace) builder.Append("using System.Net.Http.Headers;\n");
        if (request.HasTextBody) builder.Append("using System.Text;\n");
        if (builder.Length > 0) builder.Append('\n');
        if (!request.VerifyCertificates) builder.Append("// Certificate checking is off for this request in WpfStudio. To match, give the HttpClient a handler that accepts the\n// server's certificate, and only for a development server you trust.\n");
        if (!request.FollowRedirects) builder.Append("// Redirects are not followed in WpfStudio. To match, create the HttpClient with a handler whose AllowAutoRedirect is false.\n");
        if (request.TimeoutSeconds is > 0 and not 100) builder.Append("// The request's timeout in WpfStudio is ").Append(request.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)).Append(" seconds: set HttpClient.Timeout, or cancel through the token.\n");
        builder.Append("static async Task<string> SendAsync(HttpClient client, CancellationToken cancellationToken = default)\n{\n");
        builder.Append(body);
        builder.Append("    using var response = await client.SendAsync(request, cancellationToken);\n");
        builder.Append("    response.EnsureSuccessStatusCode();\n");
        builder.Append("    return await response.Content.ReadAsStringAsync(cancellationToken);\n}");
        return builder.ToString();
    }

    private static string FileName(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>A regular string literal with every character that needs it escaped.</summary>
    internal static string Literal(string value)
    {
        var builder = new StringBuilder(value.Length + 2).Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\0':
                    builder.Append("\\0");
                    break;
                default:
                    // Control characters, and the line and paragraph separators a compiler would read as a line break.
                    if (char.IsControl(c) || c is '\u2028' or '\u2029' or '\u0085') builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else builder.Append(c);
                    break;
            }
        }
        return builder.Append('"').ToString();
    }

    /// <summary>
    /// A body as a literal that can be read: a raw string when the text has quotes or several lines, so JSON stays as it
    /// is; otherwise, and for text a raw string cannot hold exactly, a regular escaped literal.
    /// </summary>
    internal static string TextLiteral(string value, string indent)
    {
        // Windows line ends become the source file's own, which is what a body typed on Windows had to begin with.
        value = value.Replace("\r\n", "\n", StringComparison.Ordinal);
        var plain = value.All(c => c is '\n' or '\t' || !char.IsControl(c) && c is not ('\u2028' or '\u2029' or '\u0085'));
        if (!plain || !value.Contains('"', StringComparison.Ordinal) && !value.Contains('\n', StringComparison.Ordinal) && !value.Contains('\\', StringComparison.Ordinal)) return Literal(value);
        var longest = 0;
        var run = 0;
        foreach (var c in value)
        {
            run = c == '"' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        var quotes = new string('"', Math.Max(3, longest + 1));
        if (!value.Contains('\n', StringComparison.Ordinal))
            // On one line the text may not touch the delimiters with a quote of its own.
            return value.StartsWith('"') || value.EndsWith('"') ? Literal(value) : quotes + value + quotes;
        var builder = new StringBuilder().Append('\n').Append(indent).Append(quotes).Append('\n');
        foreach (var line in value.Split('\n')) builder.Append(line.Length == 0 ? "" : indent + line).Append('\n');
        return builder.Append(indent).Append(quotes).ToString();
    }
}
