using System.Text;
using System.Text.Json;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Testing;

/// <summary>
/// What a test or capture can point at in the last response: its header names and the JSON paths of its values. They are
/// suggestions beside free text, so they are bounded: a huge body gives its first values, not all of them.
/// </summary>
public sealed record ResponseTargets(IReadOnlyList<string> HeaderNames, IReadOnlyList<string> JsonPaths)
{
    /// <summary>The most JSON paths suggested.</summary>
    public const int MaxPaths = 200;
    /// <summary>How deep paths go: <c>$.a.b.c.d.e.f</c> is six levels.</summary>
    public const int MaxDepth = 6;
    /// <summary>How much of the body is read for paths.</summary>
    public const int MaxCharacters = 1024 * 1024;

    public static ResponseTargets Empty { get; } = new([], []);

    /// <summary>Response headers worth testing, offered before any response has arrived.</summary>
    public static IReadOnlyList<string> CommonHeaders { get; } =
        ["Cache-Control", "Content-Encoding", "Content-Length", "Content-Type", "ETag", "Location", "Retry-After", "Set-Cookie", "WWW-Authenticate"];

    /// <summary>The header names of <paramref name="response"/>, once each, and the paths of its JSON body when it has one.</summary>
    public static ResponseTargets From(ApiResponse response)
    {
        var headers = response.Headers.Select(header => header.Key.Trim()).Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return new(headers, response.IsJson ? JsonPathsOf(response.Text) : []);
    }

    /// <summary>
    /// Every value's path in document order, as tests write them (<c>$.items[0].id</c>). Arrays contribute their first item
    /// only, which stands for the others. JSON that is cut off or broken gives the paths read before the fault.
    /// </summary>
    public static IReadOnlyList<string> JsonPathsOf(string json)
    {
        var paths = new List<string>();
        if (string.IsNullOrWhiteSpace(json)) return paths;
        var bytes = Encoding.UTF8.GetBytes(json.Length > MaxCharacters ? json[..MaxCharacters] : json);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var open = new Stack<(string Path, bool IsArray, int Items)>();
        var property = "";
        try
        {
            while (paths.Count < MaxPaths && reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        property = reader.GetString() ?? "";
                        continue;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        if (open.Count > 0) open.Pop();
                        continue;
                }
                string path;
                if (open.Count == 0) path = "$";
                else if (open.Peek() is { IsArray: true } array)
                {
                    open.Pop();
                    open.Push(array with { Items = array.Items + 1 });
                    if (array.Items > 0)
                    {
                        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) reader.Skip();
                        continue;
                    }
                    path = JsonPath.Item(array.Path, 0);
                }
                else path = JsonPath.Child(open.Peek().Path, property);
                if (open.Count > 0) paths.Add(path);
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    if (open.Count >= MaxDepth) reader.Skip();
                    else open.Push((path, reader.TokenType == JsonTokenType.StartArray, 0));
                }
            }
        }
        catch (JsonException) { /* Cut off or not JSON after all: what was read so far still helps. */ }
        catch (InvalidOperationException) { /* Skip past the end of a cut-off body. */ }
        return paths;
    }
}
