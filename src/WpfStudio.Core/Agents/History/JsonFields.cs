using System.Globalization;
using System.Text.Json;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// Reads fields of JSON whose shape isn't promised: a field that is missing or of another kind counts as absent.
/// </summary>
internal static class JsonFields
{
    /// <summary>
    /// The field at <paramref name="path"/>; null when there is none.
    /// </summary>
    public static JsonElement? Field(this JsonElement element, params ReadOnlySpan<string> path)
    {
        foreach (var name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var field))
            {
                return null;
            }

            element = field;
        }

        return element;
    }

    /// <summary>
    /// The text at <paramref name="path"/>; null when there is none or it is empty.
    /// </summary>
    public static string? Text(this JsonElement element, params ReadOnlySpan<string> path) =>
        element.Field(path) is { ValueKind: JsonValueKind.String } field && field.GetString() is { Length: > 0 } text ? text : null;

    /// <summary>
    /// Whether the field called <paramref name="name"/> is true.
    /// </summary>
    public static bool IsSet(this JsonElement element, string name) => element.Field(name) is { ValueKind: JsonValueKind.True };

    /// <summary>
    /// The time at <paramref name="path"/>, written as text or as milliseconds since 1970.
    /// </summary>
    public static DateTimeOffset? Time(this JsonElement element, params ReadOnlySpan<string> path) => element.Field(path) switch
    {
        { ValueKind: JsonValueKind.Number } number when number.TryGetInt64(out var milliseconds)                                                                            => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds),
        { ValueKind: JsonValueKind.String } text when DateTimeOffset.TryParse(text.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) => time,
        _                                                                                                                                                                   => null
    };

    /// <summary>
    /// The texts of a message's content, which is a text or a list of blocks. Blocks that hold tool calls or pictures have none.
    /// </summary>
    public static IEnumerable<string> ContentTexts(this JsonElement? content)
    {
        if (content is { ValueKind: JsonValueKind.String } text)
        {
            return [text.GetString() ?? ""];
        }

        if (content is not { ValueKind: JsonValueKind.Array } blocks)
        {
            return [];
        }

        return blocks
            .EnumerateArray()
            .Where(block => block.Text("type") is "text" or "input_text" or "output_text")
            .Select(block => block.Text("text") ?? "");
    }
}
