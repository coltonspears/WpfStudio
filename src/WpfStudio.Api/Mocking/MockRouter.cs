using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Mocking;

/// <summary>A request as the router sees it: the method, the decoded path segments, the query and a header lookup.</summary>
public sealed class MockRequestInfo
{
    public MockRequestInfo(string method, string target, IReadOnlyList<KeyValue> headers)
    {
        Method = method.ToUpperInvariant();
        Headers = headers;
        var (path, query) = SplitTarget(target);
        Path = path;
        Query = query;
    }

    public string Method { get; }
    /// <summary>The path without its query, as sent (still percent-encoded).</summary>
    public string Path { get; }
    public IReadOnlyList<KeyValue> Query { get; }
    public IReadOnlyList<KeyValue> Headers { get; }

    public string? Header(string name) => Headers.FirstOrDefault(header => string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))?.Value;

    // The request target is a path, or an absolute address when a client treats the mock as a proxy.
    private static (string Path, List<KeyValue> Query) SplitTarget(string target)
    {
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            target = Uri.TryCreate(target, UriKind.Absolute, out var absolute) ? absolute.PathAndQuery : "/";
        var hash = target.IndexOf('#', StringComparison.Ordinal);
        if (hash >= 0) target = target[..hash];
        var mark = target.IndexOf('?', StringComparison.Ordinal);
        var path = mark < 0 ? target : target[..mark];
        var query = new List<KeyValue>();
        if (mark >= 0)
            foreach (var pair in target[(mark + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var equals = pair.IndexOf('=', StringComparison.Ordinal);
                query.Add(equals < 0 ? new KeyValue(Decode(pair), "") : new KeyValue(Decode(pair[..equals]), Decode(pair[(equals + 1)..])));
            }
        return (path.Length == 0 ? "/" : path, query);
    }

    /// <summary>A query name or value as sent by a form: <c>+</c> is a space, and percent escapes are undone.</summary>
    internal static string Decode(string text)
    {
        try
        {
            return Uri.UnescapeDataString(text.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return text;
        }
    }

    /// <summary>A path segment: percent escapes are undone, and <c>+</c> stays a plus, as it is in a path.</summary>
    internal static string DecodePath(string text)
    {
        try
        {
            return Uri.UnescapeDataString(text);
        }
        catch (UriFormatException)
        {
            return text;
        }
    }
}

/// <summary>What a route answers one request with, its variables filled in.</summary>
public sealed record MockAnswer(int StatusCode, string ContentType, IReadOnlyList<KeyValue> Headers, byte[] Body, int DelayMilliseconds, string Route);

/// <summary>
/// Finds the route for a request and builds its answer. The most specific route wins: path segments are compared from
/// the left, a literal beating a <c>{parameter}</c> and a parameter beating a trailing <c>*</c>; then the route with more
/// query and header conditions; then one for the exact method over <see cref="AnyMethod"/>; then the one listed first.
/// A <c>HEAD</c> request falls back to the <c>GET</c> route. <c>{{name}}</c> in a body or header value is filled from
/// the route's path parameters first, then from the environment; secret variables are never filled in, so the mock
/// cannot hand them to whatever calls it.
/// </summary>
public sealed partial class MockRouter
{
    public const string AnyMethod = "ANY";
    private readonly List<Compiled> _routes;
    private readonly VariableResolver _environment;
    private readonly ConcurrentDictionary<string, int> _turns;

    /// <param name="turns">Where <see cref="MockResponseRule.Sequence"/> routes count their turns, kept across route edits by the server.</param>
    public MockRouter(IEnumerable<MockRoute> routes, IEnumerable<KeyValue>? environment = null, ConcurrentDictionary<string, int>? turns = null)
    {
        _routes = routes.Where(route => route.Enabled).Select((route, index) => new Compiled(route, index, Parse(route.Path))).ToList();
        _environment = new VariableResolver(null, (environment ?? []).Where(variable => !variable.Secret));
        _turns = turns ?? new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
    }

    /// <summary>Every enabled route as "GET /orders/{id}", in the order they were defined.</summary>
    public IReadOnlyList<string> Describe() => _routes.Select(route => Label(route.Route)).ToList();

    public static string Label(MockRoute route) => (route.Method.Trim().Length == 0 ? AnyMethod : route.Method.Trim().ToUpperInvariant()) + " " + NormalizePath(route.Path);

    /// <summary>The route that answers the request, with the path parameters it captured; null when none does.</summary>
    public (MockRoute Route, IReadOnlyDictionary<string, string> Parameters)? Match(MockRequestInfo request)
    {
        var segments = Segments(request.Path).Select(MockRequestInfo.DecodePath).ToArray();
        Compiled? best = null;
        Dictionary<string, string>? bestParameters = null;
        foreach (var route in _routes)
        {
            if (!MethodMatches(route.Route.Method, request.Method) || !Conditions(route.Route, request)) continue;
            if (TryCapture(route.Template, segments) is not { } parameters) continue;
            if (best is null || Compare(route, best, request.Method) < 0)
            {
                best = route;
                bestParameters = parameters;
            }
        }
        return best is null ? null : (best.Route, bestParameters!);
    }

    /// <summary>Picks the response by the route's rule and fills in its variables.</summary>
    public MockAnswer Answer(MockRoute route, IReadOnlyDictionary<string, string> parameters, MockRequestInfo request)
    {
        var response = Choose(route, request) ?? new MockResponse { StatusCode = 200, ContentType = "", Body = "" };
        var headers = new List<KeyValue>();
        foreach (var header in response.Headers.Where(header => header.Enabled && IsToken(header.Key.Trim())))
            headers.Add(new KeyValue(header.Key.Trim(), OneLine(Fill(header.Value, parameters))));
        var body = Encoding.UTF8.GetBytes(Fill(response.Body, parameters));
        return new MockAnswer(response.StatusCode is >= 100 and <= 999 ? response.StatusCode : 200, OneLine(response.ContentType.Trim()), headers, body, Math.Max(0, response.DelayMilliseconds), Label(route));
    }

    private MockResponse? Choose(MockRoute route, MockRequestInfo request)
    {
        var responses = route.Responses;
        if (responses.Count == 0) return null;
        switch (route.Rule)
        {
            case MockResponseRule.Sequence:
                var turn = _turns.AddOrUpdate(route.Id, 0, (_, previous) => previous + 1);
                return responses[(int)((uint)turn % (uint)responses.Count)];
            case MockResponseRule.ByHeader when request.Header("x-mock-response")?.Trim() is { Length: > 0 } wanted:
                return responses.FirstOrDefault(response => string.Equals(response.Name.Trim(), wanted, StringComparison.OrdinalIgnoreCase))
                    ?? responses.FirstOrDefault(response => response.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture) == wanted)
                    ?? responses[0];
            default:
                return responses[0];
        }
    }

    // Path parameters are put in as they are, never read again for placeholders: a request cannot reach the environment through them.
    private string Fill(string text, IReadOnlyDictionary<string, string> parameters)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("{{", StringComparison.Ordinal)) return text ?? "";
        return Placeholder().Replace(text, match =>
        {
            var name = match.Groups["name"].Value.Trim();
            return parameters.TryGetValue(name, out var value) ? value : _environment.Resolve(match.Value);
        });
    }

    private static string OneLine(string value) => value.Replace("\r", "", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);

    private static bool MethodMatches(string routeMethod, string method)
    {
        var wanted = routeMethod.Trim().ToUpperInvariant();
        return wanted.Length == 0 || wanted == AnyMethod || wanted == method || method == "HEAD" && wanted == "GET";
    }

    private static bool Conditions(MockRoute route, MockRequestInfo request)
    {
        foreach (var condition in route.Query.Where(condition => condition.Enabled && condition.Key.Trim().Length > 0))
        {
            var name = condition.Key.Trim();
            var values = request.Query.Where(pair => pair.Key == name).Select(pair => pair.Value).ToList();
            if (values.Count == 0 || condition.Value.Length > 0 && !values.Contains(condition.Value)) return false;
        }
        foreach (var condition in route.Headers.Where(condition => condition.Enabled && condition.Key.Trim().Length > 0))
        {
            var value = request.Header(condition.Key.Trim());
            if (value is null || condition.Value.Length > 0 && !string.Equals(value, condition.Value.Trim(), StringComparison.Ordinal)) return false;
        }
        return true;
    }

    private static int ConditionCount(MockRoute route) =>
        route.Query.Count(condition => condition.Enabled && condition.Key.Trim().Length > 0) + route.Headers.Count(condition => condition.Enabled && condition.Key.Trim().Length > 0);

    // Negative when a is more specific than b.
    private static int Compare(Compiled a, Compiled b, string method)
    {
        for (var i = 0; i < Math.Min(a.Template.Count, b.Template.Count); i++)
            if (a.Template[i].Kind != b.Template[i].Kind) return b.Template[i].Kind.CompareTo(a.Template[i].Kind);
        if (a.Template.Count != b.Template.Count) return b.Template.Count.CompareTo(a.Template.Count);
        var conditions = ConditionCount(b.Route).CompareTo(ConditionCount(a.Route));
        if (conditions != 0) return conditions;
        var exact = Exactness(b.Route.Method, method).CompareTo(Exactness(a.Route.Method, method));
        return exact != 0 ? exact : a.Index.CompareTo(b.Index);
        static int Exactness(string routeMethod, string method) => routeMethod.Trim().Equals(method, StringComparison.OrdinalIgnoreCase) ? 2 : routeMethod.Trim().Equals("GET", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static Dictionary<string, string>? TryCapture(IReadOnlyList<Segment> template, string[] segments)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < template.Count; i++)
        {
            var part = template[i];
            if (part.Kind == SegmentKind.Rest)
            {
                if (i >= segments.Length) return null;
                parameters["*"] = string.Join('/', segments[i..]);
                return parameters;
            }
            if (i >= segments.Length) return null;
            if (part.Kind == SegmentKind.Literal)
            {
                if (!string.Equals(part.Text, segments[i], StringComparison.Ordinal)) return null;
            }
            else parameters[part.Text] = segments[i];
        }
        return template.Count == segments.Length ? parameters : null;
    }

    /// <summary>The path with one leading slash, no query and no trailing slash.</summary>
    public static string NormalizePath(string? path)
    {
        var text = (path ?? "").Trim();
        var mark = text.IndexOfAny(['?', '#']);
        if (mark >= 0) text = text[..mark];
        return "/" + string.Join('/', Segments(text));
    }

    private static string[] Segments(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static List<Segment> Parse(string path)
    {
        var segments = Segments(NormalizePath(path));
        var result = new List<Segment>(segments.Length);
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (segment == "*" && i == segments.Length - 1) result.Add(new Segment(SegmentKind.Rest, "*"));
            else if (segment.Length > 2 && segment[0] == '{' && segment[^1] == '}' && !segment.StartsWith("{{", StringComparison.Ordinal)) result.Add(new Segment(SegmentKind.Parameter, segment[1..^1].Trim()));
            else if (segment.Length > 1 && segment[0] == ':') result.Add(new Segment(SegmentKind.Parameter, segment[1..]));
            else result.Add(new Segment(SegmentKind.Literal, MockRequestInfo.DecodePath(segment)));
        }
        return result;
    }

    internal static bool IsToken(string name) => name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c, StringComparison.Ordinal));

    [GeneratedRegex(@"\{\{(?<name>[^{}]+)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    private enum SegmentKind { Rest, Parameter, Literal }
    private sealed record Segment(SegmentKind Kind, string Text);
    private sealed record Compiled(MockRoute Route, int Index, List<Segment> Template);
}
