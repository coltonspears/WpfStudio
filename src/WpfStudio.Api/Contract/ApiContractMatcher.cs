using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Contract;

internal enum ApiContractSegmentKind { Literal, Mixed, Parameter }

/// <summary>One segment of a path template: <c>pets</c>, <c>{petId}</c>, or a mix such as <c>{name}.json</c>.</summary>
internal sealed class ApiContractSegment
{
    private ApiContractSegment(ApiContractSegmentKind kind, string text, Regex? pattern)
    {
        Kind = kind;
        Text = text;
        Pattern = pattern;
    }

    public ApiContractSegmentKind Kind { get; }
    public string Text { get; }
    private Regex? Pattern { get; }

    public static IReadOnlyList<ApiContractSegment> Parse(string template) =>
        [.. ApiContractMatcher.Segments(template).Select(segment =>
        {
            if (!segment.Contains('{', StringComparison.Ordinal)) return new ApiContractSegment(ApiContractSegmentKind.Literal, segment, null);
            if (segment.Length > 2 && segment[0] == '{' && segment[^1] == '}' && segment.IndexOf('}', StringComparison.Ordinal) == segment.Length - 1)
                return new ApiContractSegment(ApiContractSegmentKind.Parameter, segment, null);
            // Escaped literal text around [^/]+ for each parameter: linear, but bounded in time all the same.
            var pattern = new StringBuilder("^");
            foreach (var part in Regex.Split(segment, @"(\{[^{}]*\})", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
                pattern.Append(part.StartsWith('{') && part.EndsWith('}') ? "[^/]+" : Regex.Escape(part));
            return new ApiContractSegment(ApiContractSegmentKind.Mixed, segment, new Regex(pattern.Append('$').ToString(), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
        })];

    /// <summary>
    /// Whether a segment of a request's address fits. A segment the request leaves as a placeholder (<c>{id}</c>, <c>:id</c> or an
    /// unfilled <c>{{id}}</c>) fits only a parameter.
    /// </summary>
    public bool Fits(string segment, bool placeholder)
    {
        if (placeholder) return Kind == ApiContractSegmentKind.Parameter;
        var decoded = Decode(segment);
        return Kind switch
        {
            ApiContractSegmentKind.Literal => string.Equals(Text, decoded, StringComparison.Ordinal) || string.Equals(Text, segment, StringComparison.Ordinal),
            ApiContractSegmentKind.Parameter => segment.Length > 0,
            _ => Matches(decoded),
        };
    }

    private bool Matches(string text)
    {
        try
        {
            return Pattern!.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static string Decode(string segment)
    {
        try
        {
            return Uri.UnescapeDataString(segment);
        }
        catch (UriFormatException)
        {
            return segment;
        }
    }
}

/// <summary>
/// Finds the documented operation a saved request calls: the same method, and a path template its address fits once the
/// server's address (or the <c>{{baseUrl}}</c> variable in front of it) is taken off. The query, a fragment and a trailing slash
/// do not count, and where two templates fit, the one with a literal segment where the other has a parameter wins.
/// </summary>
internal sealed partial class ApiContractMatcher
{
    private readonly ApiContractDocument _document;
    private readonly ILookup<string, ApiContractOperation> _byMethod;

    public ApiContractMatcher(ApiContractDocument document)
    {
        _document = document;
        _byMethod = document.OperationList.ToLookup(operation => operation.Method, StringComparer.Ordinal);
    }

    /// <summary>The method a request goes out with: as saved, upper case, GET when empty.</summary>
    public static string MethodOf(ApiRequest request) => request.Method.Trim() is { Length: > 0 } method ? method.ToUpperInvariant() : "GET";

    /// <summary>The operation the request calls, and the path it was matched on; the operation is null when none fits.</summary>
    public (ApiContractOperation? Operation, string Path) Match(ApiRequest request, VariableResolver variables)
    {
        var candidates = CandidatePaths(request, variables, _document.Servers);
        var method = MethodOf(request);
        foreach (var path in candidates)
            if (Best(method, path) is { } operation) return (operation, path);
        // The likeliest reading, with the server taken off, is what a finding shows.
        return (null, candidates.Count > 0 ? candidates[0] : "/");
    }

    private ApiContractOperation? Best(string method, string path)
    {
        var segments = Segments(path);
        var placeholders = segments.Select(IsPlaceholder).ToArray();
        ApiContractOperation? best = null;
        foreach (var operation in _byMethod[method])
        {
            var template = operation.Segments;
            if (template.Count != segments.Length) continue;
            var fits = true;
            for (var i = 0; i < segments.Length && fits; i++) fits = template[i].Fits(segments[i], placeholders[i]);
            if (fits && (best is null || MoreSpecific(template, best.Segments))) best = operation;
        }
        return best;
    }

    /// <summary>Whether <paramref name="a"/> has a literal segment before <paramref name="b"/> does, reading from the left.</summary>
    private static bool MoreSpecific(IReadOnlyList<ApiContractSegment> a, IReadOnlyList<ApiContractSegment> b)
    {
        for (var i = 0; i < a.Count; i++)
            if (a[i].Kind != b[i].Kind) return a[i].Kind < b[i].Kind;
        return false;
    }

    /// <summary>
    /// The paths a request's address may stand for, the likeliest first: with each server's address taken off the address as its
    /// variables resolve it, then with only each server's path taken off, then as it is; and the same for the address with its
    /// leading <c>{{variable}}</c> left out. Path parameters with a value are filled in; the rest stay placeholders.
    /// </summary>
    public static IReadOnlyList<string> CandidatePaths(ApiRequest request, VariableResolver variables, IReadOnlyList<string> servers)
    {
        var address = RequestUrl.Split(request.Url).Address;
        var filled = FillParameters(address, request.PathParameters, variables);
        var forms = new List<string> { variables.Resolve(filled) };
        if (filled.StartsWith("{{", StringComparison.Ordinal)) forms.Add(filled);
        var absolute = servers.Where(server => server.Contains("://", StringComparison.Ordinal)).Select(server => server.TrimEnd('/')).ToList();
        var prefixes = servers.Select(ServerPath).Where(prefix => prefix.Length > 0).Distinct(StringComparer.Ordinal).OrderByDescending(prefix => prefix.Length).ToList();
        var paths = new List<string>();
        void Add(string path)
        {
            path = Normalize(path);
            if (!paths.Contains(path, StringComparer.Ordinal)) paths.Add(path);
        }
        foreach (var form in forms)
        {
            var (authority, path, _, _) = RequestUrl.SplitParts(form);
            var whole = authority + path;
            foreach (var server in absolute)
                if (whole.StartsWith(server, StringComparison.OrdinalIgnoreCase) && (whole.Length == server.Length || whole[server.Length] == '/')) Add(whole[server.Length..]);
            foreach (var prefix in prefixes)
                if (path.StartsWith(prefix + "/", StringComparison.Ordinal) || path == prefix) Add(path[prefix.Length..]);
            Add(path);
        }
        return paths;
    }

    /// <summary>The path part of a server address: <c>/v1</c> for <c>https://api.example.com/v1/</c> or for <c>/v1</c>; empty for none.</summary>
    private static string ServerPath(string server)
    {
        var path = server.Contains("://", StringComparison.Ordinal) ? RequestUrl.SplitParts(server).Path : server;
        path = path.TrimEnd('/');
        return path.StartsWith('/') ? path : path.Length == 0 ? "" : "/" + path;
    }

    private static string Normalize(string path)
    {
        if (!path.StartsWith('/')) path = "/" + path;
        while (path.Length > 1 && path.EndsWith('/')) path = path[..^1];
        return path;
    }

    internal static string[] Segments(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static bool IsPlaceholder(string segment) =>
        segment.StartsWith(':') && segment.Length > 1
        || segment.Length > 2 && segment[0] == '{' && segment[^1] == '}';

    /// <summary>Fills <c>{id}</c> and <c>:id</c> with their rows' values; a parameter without a value stays as written.</summary>
    private static string FillParameters(string address, IReadOnlyList<KeyValue> parameters, VariableResolver variables)
    {
        var (authority, path, query, fragment) = RequestUrl.SplitParts(address);
        var filled = PathParameter().Replace(path, match =>
        {
            var name = match.Groups["brace"].Success ? match.Groups["brace"].Value : match.Groups["colon"].Value;
            var row = parameters.FirstOrDefault(parameter => parameter.Enabled && parameter.Key == name);
            var value = row is null ? "" : variables.Resolve(row.Value);
            return value.Length == 0 || value.Contains("{{", StringComparison.Ordinal) ? match.Value : VariableResolver.EncodeUrlComponent(value, pathSegment: true);
        });
        return authority + filled + query + fragment;
    }

    // {name} but not {{name}}; :name at the start of a segment. As the address bar reads them.
    [GeneratedRegex(@"(?<!\{)\{(?<brace>[A-Za-z_][A-Za-z0-9_.\-]*)\}(?!\})|(?<=/):(?<colon>[A-Za-z_][A-Za-z0-9_\-]*)", RegexOptions.CultureInvariant)]
    private static partial Regex PathParameter();
}
