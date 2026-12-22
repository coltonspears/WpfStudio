using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WpfStudio.Api.Testing;

/// <summary>
/// The part of JSONPath that tests and captures use to point at a value in a response: <c>$</c>, <c>.name</c>,
/// <c>['name']</c>, <c>[0]</c>, <c>[-1]</c> from the end, <c>[*]</c> and <c>.*</c> for every child, and <c>..name</c> for a
/// property at any depth. Filters and slices are not part of it. The leading <c>$</c> may be left out.
/// </summary>
public sealed class JsonPath
{
    /// <summary>The most values a path with <c>[*]</c> or <c>..</c> returns; a response can hold millions.</summary>
    public const int MaxMatches = 10_000;
    private const int MaxSegments = 64;
    private readonly List<Segment> _segments;

    private JsonPath(List<Segment> segments, string text)
    {
        _segments = segments;
        Text = text;
        IsDefinite = segments.TrueForAll(segment => segment.Kind is SegmentKind.Property or SegmentKind.Index);
    }

    /// <summary>The path in its normal spelling, starting with <c>$</c>.</summary>
    public string Text { get; }

    /// <summary>True when the path names one place; false when <c>[*]</c> or <c>..</c> can match several.</summary>
    public bool IsDefinite { get; }

    public static JsonPath Parse(string text) => TryParse(text, out var path, out var error) ? path! : throw new FormatException(error);

    public static bool TryParse(string? text, out JsonPath? path, out string error)
    {
        path = null;
        error = "";
        var source = (text ?? "").Trim();
        if (source.Length == 0)
        {
            error = "Enter a JSON path such as $.items[0].id.";
            return false;
        }
        var segments = new List<Segment>();
        var i = 0;
        if (source[0] == '$') i = 1;
        else if (source[0] is not ('.' or '['))
        {
            // "items[0].id" as people write it after a variable in a script: a name without the "$.".
            if (!ReadName(source, ref i, out var first))
            {
                error = Problem(source, i, "a property name was expected");
                return false;
            }
            segments.Add(new Segment(SegmentKind.Property, first, 0));
        }
        while (i < source.Length)
        {
            if (segments.Count >= MaxSegments)
            {
                error = $"The path has more than {MaxSegments} steps.";
                return false;
            }
            if (source[i] == '.')
            {
                var recursive = i + 1 < source.Length && source[i + 1] == '.';
                i += recursive ? 2 : 1;
                if (i >= source.Length)
                {
                    error = Problem(source, i, "a property name was expected after the dot");
                    return false;
                }
                if (source[i] == '*')
                {
                    segments.Add(new Segment(recursive ? SegmentKind.RecursiveWildcard : SegmentKind.Wildcard, "", 0));
                    i++;
                    continue;
                }
                if (source[i] == '[')
                {
                    if (!recursive)
                    {
                        error = Problem(source, i, "a dot is not followed by a bracket; write items[0], not items.[0]");
                        return false;
                    }
                    if (!ReadBracket(source, ref i, out var inner, out error)) return false;
                    if (inner.Kind == SegmentKind.Index)
                    {
                        error = "After '..' only a name or * can follow.";
                        return false;
                    }
                    segments.Add(inner with { Kind = inner.Kind == SegmentKind.Wildcard ? SegmentKind.RecursiveWildcard : SegmentKind.RecursiveProperty });
                    continue;
                }
                if (!ReadName(source, ref i, out var name))
                {
                    error = Problem(source, i, "a property name was expected");
                    return false;
                }
                segments.Add(new Segment(recursive ? SegmentKind.RecursiveProperty : SegmentKind.Property, name, 0));
            }
            else if (source[i] == '[')
            {
                if (!ReadBracket(source, ref i, out var segment, out error)) return false;
                segments.Add(segment);
            }
            else
            {
                error = Problem(source, i, "a dot or a bracket was expected");
                return false;
            }
        }
        path = new JsonPath(segments, Spell(segments));
        return true;
    }

    private static string Problem(string source, int index, string what) =>
        $"'{source}' is not a JSON path this understands: {what} at character {index + 1}. Use $, .name, ['name'], [0], [-1], [*] and ..name.";

    private static bool ReadName(string source, ref int i, out string name)
    {
        var start = i;
        while (i < source.Length && source[i] is not ('.' or '[' or ']') && !char.IsWhiteSpace(source[i])) i++;
        name = source[start..i];
        return name.Length > 0;
    }

    private static bool ReadBracket(string source, ref int i, out Segment segment, out string error)
    {
        segment = default;
        error = "";
        var open = i++;
        while (i < source.Length && source[i] == ' ') i++;
        if (i >= source.Length)
        {
            error = Problem(source, open, "the bracket is never closed");
            return false;
        }
        if (source[i] is '\'' or '"')
        {
            var quote = source[i++];
            var name = new StringBuilder();
            while (true)
            {
                if (i >= source.Length)
                {
                    error = Problem(source, open, "the quoted name is never closed");
                    return false;
                }
                var c = source[i++];
                if (c == quote) break;
                if (c == '\\' && i < source.Length) c = source[i++];
                name.Append(c);
            }
            segment = new Segment(SegmentKind.Property, name.ToString(), 0);
        }
        else if (source[i] == '*')
        {
            segment = new Segment(SegmentKind.Wildcard, "", 0);
            i++;
        }
        else
        {
            var start = i;
            while (i < source.Length && source[i] is not (']' or ' ')) i++;
            var digits = source[start..i];
            if (!int.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var index))
            {
                error = Problem(source, start, digits.Contains(':', StringComparison.Ordinal) || digits.Contains('?', StringComparison.Ordinal) || digits.Contains(',', StringComparison.Ordinal)
                    ? "slices, filters and lists are not supported" : "an index, a quoted name or * was expected");
                return false;
            }
            segment = new Segment(SegmentKind.Index, "", index);
        }
        while (i < source.Length && source[i] == ' ') i++;
        if (i >= source.Length || source[i] != ']')
        {
            error = Problem(source, open, "the bracket is never closed");
            return false;
        }
        i++;
        return true;
    }

    /// <summary>Every value the path points at, in document order, up to <see cref="MaxMatches"/>.</summary>
    public IReadOnlyList<JsonElement> Select(JsonElement root)
    {
        var current = new List<JsonElement> { root };
        foreach (var segment in _segments)
        {
            var next = new List<JsonElement>();
            foreach (var element in current)
            {
                switch (segment.Kind)
                {
                    case SegmentKind.Property:
                        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(segment.Name, out var child)) next.Add(child);
                        break;
                    case SegmentKind.Index:
                        if (element.ValueKind == JsonValueKind.Array)
                        {
                            var length = element.GetArrayLength();
                            var index = segment.Index < 0 ? length + segment.Index : segment.Index;
                            if (index >= 0 && index < length) next.Add(element[index]);
                        }
                        break;
                    case SegmentKind.Wildcard:
                        AddChildren(element, next);
                        break;
                    case SegmentKind.RecursiveProperty:
                        Descend(element, segment.Name, next);
                        break;
                    case SegmentKind.RecursiveWildcard:
                        Descend(element, null, next);
                        break;
                }
                if (next.Count >= MaxMatches) break;
            }
            current = next;
            if (current.Count == 0) break;
        }
        return current;
    }

    private static void AddChildren(JsonElement element, List<JsonElement> into)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (into.Count >= MaxMatches) return;
                into.Add(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (into.Count >= MaxMatches) return;
                into.Add(item);
            }
        }
    }

    // Depth is bounded by the parser that produced the document (64 levels by default), so recursion is safe.
    private static void Descend(JsonElement element, string? name, List<JsonElement> into)
    {
        if (into.Count >= MaxMatches) return;
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (into.Count >= MaxMatches) return;
                if (name is null || property.NameEquals(name)) into.Add(property.Value);
                Descend(property.Value, name, into);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (into.Count >= MaxMatches) return;
                if (name is null) into.Add(item);
                Descend(item, name, into);
            }
        }
    }

    // ------------------------------------------------------------------ spelling paths

    /// <summary>The path of a property of the value at <paramref name="parent"/>: <c>$.a.b</c>, or <c>$.a['odd name']</c> when the name needs quoting.</summary>
    public static string Child(string parent, string property) => parent + (IsPlainName(property) ? "." + property : "['" + property.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal) + "']");

    /// <summary>The path of an item of the array at <paramref name="parent"/>.</summary>
    public static string Item(string parent, int index) => parent + "[" + index.ToString(CultureInfo.InvariantCulture) + "]";

    private static bool IsPlainName(string name) => name.Length > 0 && !char.IsAsciiDigit(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '$');

    private static string Spell(List<Segment> segments)
    {
        var text = "$";
        foreach (var segment in segments)
            text = segment.Kind switch
            {
                SegmentKind.Property => Child(text, segment.Name),
                SegmentKind.Index => Item(text, segment.Index),
                SegmentKind.Wildcard => text + "[*]",
                SegmentKind.RecursiveProperty => text + (IsPlainName(segment.Name) ? "." : "..") + Child("", segment.Name),
                _ => text + "..*",
            };
        return text;
    }

    /// <summary>
    /// The path as a JavaScript member chain on <paramref name="root"/>, such as <c>json.items[0]["odd name"]</c>, for a
    /// definite path whose indexes are not counted from the end; null for any other.
    /// </summary>
    public string? ToJavaScript(string root)
    {
        if (!IsDefinite || _segments.Exists(segment => segment.Kind == SegmentKind.Index && segment.Index < 0)) return null;
        var builder = new StringBuilder(root);
        foreach (var segment in _segments)
        {
            if (segment.Kind == SegmentKind.Index) builder.Append('[').Append(segment.Index.ToString(CultureInfo.InvariantCulture)).Append(']');
            else if (IsPlainName(segment.Name) && !segment.Name.Contains('$', StringComparison.Ordinal)) builder.Append('.').Append(segment.Name);
            else builder.Append('[').Append(System.Text.Json.JsonSerializer.Serialize(segment.Name)).Append(']');
        }
        return builder.ToString();
    }

    public override string ToString() => Text;

    private enum SegmentKind { Property, Index, Wildcard, RecursiveProperty, RecursiveWildcard }

    private readonly record struct Segment(SegmentKind Kind, string Name, int Index);
}
