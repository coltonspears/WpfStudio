using System.Globalization;
using System.Text.Json;

namespace WpfStudio.Api.Testing;

/// <summary>
/// A value in a JSON response as a tree shows it: its name, the path that tests and captures use to point at it, a
/// one-line preview and its children.
/// </summary>
public sealed class JsonTreeNode
{
    /// <summary>The property name, or <c>[3]</c> for an item of an array; <c>$</c> for the root.</summary>
    public string Name { get; init; } = "";
    public string Path { get; init; } = "$";
    /// <summary>string, number, integer, boolean, object, array or null; empty for the "more" row.</summary>
    public string Type { get; init; } = "";
    /// <summary>The value on one line: text and numbers as they are, "{ 4 properties }" and "[ 12 items ]" for the rest.</summary>
    public string Preview { get; init; } = "";
    /// <summary>
    /// A text, number, boolean or null as a test would compare it; null for objects and arrays, and for text too long
    /// to be worth comparing whole. <see cref="JsonTree.ValueAt"/> reads any value in full.
    /// </summary>
    public string? Value { get; init; }
    public IReadOnlyList<JsonTreeNode> Children { get; init; } = [];
    /// <summary>A row that stands for the items left out; it has no value of its own.</summary>
    public bool IsMore { get; init; }
    public bool IsContainer => Type is "object" or "array";
    public bool CanTest => !IsMore;
}

/// <summary>Builds the tree of a JSON response, bounded so that a body of a million items still opens at once.</summary>
public static class JsonTree
{
    /// <summary>The most rows a tree holds in all.</summary>
    public const int MaxNodes = 5000;
    /// <summary>The most children shown under one object or array; the rest are summed up in one row.</summary>
    public const int MaxChildren = 200;
    private const int MaxPreview = 120;
    private const int MaxComparedCharacters = 2000;

    /// <summary>The tree of <paramref name="json"/>, or null with the reason when it is not JSON.</summary>
    public static JsonTreeNode? Build(string json, out string error)
    {
        error = "";
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var budget = MaxNodes;
            return Node("$", "$", document.RootElement, ref budget);
        }
        catch (JsonException exception)
        {
            error = "The body is not JSON: " + exception.Message;
            return null;
        }
    }

    private static JsonTreeNode Node(string name, string path, JsonElement value, ref int budget)
    {
        budget--;
        var type = ResponseChecks.TypeOf(value);
        if (value.ValueKind == JsonValueKind.Object)
        {
            var children = new List<JsonTreeNode>();
            var count = 0;
            foreach (var property in value.EnumerateObject())
            {
                if (count++ < MaxChildren && budget > 0) children.Add(Node(property.Name, JsonPath.Child(path, property.Name), property.Value, ref budget));
            }
            if (count > children.Count) children.Add(More(count - children.Count, "properties"));
            return new JsonTreeNode { Name = name, Path = path, Type = type, Preview = count == 1 ? "{ 1 property }" : "{ " + count.ToString("N0", CultureInfo.CurrentCulture) + " properties }", Children = children };
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            var children = new List<JsonTreeNode>();
            var count = 0;
            foreach (var item in value.EnumerateArray())
            {
                if (count < MaxChildren && budget > 0) children.Add(Node("[" + count.ToString(CultureInfo.InvariantCulture) + "]", JsonPath.Item(path, count), item, ref budget));
                count++;
            }
            if (count > children.Count) children.Add(More(count - children.Count, "items"));
            return new JsonTreeNode { Name = name, Path = path, Type = type, Preview = count == 1 ? "[ 1 item ]" : "[ " + count.ToString("N0", CultureInfo.CurrentCulture) + " items ]", Children = children };
        }
        var text = ResponseChecks.TextOf(value);
        var shown = text.Length > MaxPreview ? text[..MaxPreview] + "…" : text;
        return new JsonTreeNode
        {
            Name = name, Path = path, Type = type, Value = text.Length <= MaxComparedCharacters ? text : null,
            Preview = value.ValueKind == JsonValueKind.String ? "\"" + shown.Replace("\r", "", StringComparison.Ordinal).Replace('\n', ' ') + "\"" : shown,
        };
    }

    private static JsonTreeNode More(int left, string what) => new() { Name = "…", Preview = left.ToString("N0", CultureInfo.CurrentCulture) + " more " + what + " not shown. The Body view has them all.", IsMore = true };

    /// <summary>
    /// The value at <paramref name="path"/> for copying: text without its quotes, anything else as the JSON the server
    /// sent. Read from the body when asked for, so the tree does not hold a second copy of every value.
    /// </summary>
    public static string? ValueAt(string json, string path)
    {
        if (!JsonPath.TryParse(path, out var parsed, out _)) return null;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var matches = parsed!.Select(document.RootElement);
            return matches.Count == 0 ? null : matches[0].ValueKind == JsonValueKind.String ? matches[0].GetString() : matches[0].GetRawText();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
