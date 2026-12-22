using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.AppLogs;

/// <summary>Message templates (<c>Order {OrderId} took {Elapsed:0.0} ms</c>): rendering them with their properties, and the key that groups repeated messages.</summary>
public static partial class AppLogTemplate
{
    /// <summary>The longest text a group key is made from: the start of a message tells repeated messages apart well enough.</summary>
    public const int MaxKeyLength = 300;

    /// <summary>
    /// The template with each <c>{Name}</c> replaced by its property, as Serilog renders a message: strings in quotes unless the hole says
    /// <c>:l</c>, numbers in the hole's format, structures as their JSON. A hole without a property stays as written; <c>{{</c> and <c>}}</c> are braces.
    /// </summary>
    public static string Render(string template, Func<string, JsonElement?> property)
    {
        var text = new StringBuilder(template.Length + 32);
        for (int at = 0; at < template.Length; at++)
        {
            char c = template[at];
            if (c == '{' && at + 1 < template.Length && template[at + 1] == '{')
            {
                text.Append('{');
                at++;
                continue;
            }
            if (c == '}' && at + 1 < template.Length && template[at + 1] == '}')
            {
                text.Append('}');
                at++;
                continue;
            }
            if (c != '{')
            {
                text.Append(c);
                continue;
            }
            int close = template.IndexOf('}', at + 1);
            if (close < 0)
            {
                text.Append(template, at, template.Length - at);
                break;
            }
            var hole = template.AsSpan(at + 1, close - at - 1);
            if (!TryHole(hole, out string name, out int alignment, out string? format) || property(name) is not { } value)
            {
                text.Append(template, at, close - at + 1);
                at = close;
                continue;
            }
            string rendered = RenderValue(value, format);
            if (alignment > 0) rendered = rendered.PadLeft(alignment);
            else if (alignment < 0) rendered = rendered.PadRight(-alignment);
            text.Append(rendered);
            at = close;
        }
        return text.ToString();
    }

    /// <summary>The names of a template's holes, in order, without <c>@</c>, <c>$</c>, alignment or format.</summary>
    public static IReadOnlyList<string> Names(string template)
    {
        var names = new List<string>();
        for (int at = 0; at < template.Length; at++)
        {
            if (template[at] != '{') continue;
            if (at + 1 < template.Length && template[at + 1] == '{')
            {
                at++;
                continue;
            }
            int close = template.IndexOf('}', at + 1);
            if (close < 0) break;
            if (TryHole(template.AsSpan(at + 1, close - at - 1), out string name, out _, out _)) names.Add(name);
            at = close;
        }
        return names;
    }

    private static bool TryHole(ReadOnlySpan<char> hole, out string name, out int alignment, out string? format)
    {
        name = "";
        alignment = 0;
        format = null;
        if (hole.Length > 0 && hole[0] is '@' or '$') hole = hole[1..];
        int colon = hole.IndexOf(':');
        if (colon >= 0)
        {
            format = hole[(colon + 1)..].ToString();
            hole = hole[..colon];
        }
        int comma = hole.IndexOf(',');
        if (comma >= 0)
        {
            if (!int.TryParse(hole[(comma + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out alignment)) return false;
            hole = hole[..comma];
        }
        if (hole.IsEmpty) return false;
        foreach (char c in hole) if (!char.IsLetterOrDigit(c) && c != '_') return false;
        name = hole.ToString();
        return true;
    }

    private static string RenderValue(JsonElement value, string? format)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                string text = value.GetString() ?? "";
                if (format is "l" or "lj") return text;
                if (format is not null && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time) && text.Length >= 10 && text[4] == '-')
                {
                    try
                    {
                        return time.ToString(format, CultureInfo.InvariantCulture);
                    }
                    catch (FormatException)
                    {
                        return text;
                    }
                }
                return "\"" + text + "\"";
            case JsonValueKind.Number:
                if (format is not null && value.TryGetDouble(out double number))
                {
                    try
                    {
                        return value.TryGetInt64(out long whole) ? whole.ToString(format, CultureInfo.InvariantCulture) : number.ToString(format, CultureInfo.InvariantCulture);
                    }
                    catch (FormatException)
                    {
                        return value.GetRawText();
                    }
                }
                return value.GetRawText();
            case JsonValueKind.True:
                return "True";
            case JsonValueKind.False:
                return "False";
            case JsonValueKind.Null:
                return "null";
            default:
                return value.GetRawText();
        }
    }

    /// <summary>
    /// What repeated messages share: the template when the file has one, otherwise the message's first line with numbers, GUIDs, hex
    /// values and quoted values masked, so "Order 17 failed" and "Order 42 failed" are one group.
    /// </summary>
    public static string GroupKey(AppLogEntry entry) => entry.Template is { Length: > 0 } template ? Shorten(template) : Mask(entry.FirstLine);

    /// <summary>The text with numbers, GUIDs, hex values and quoted values replaced by placeholders.</summary>
    public static string Mask(string text) => Variable().Replace(Shorten(text), match =>
        match.Groups["guid"].Success ? "{guid}" : match.Groups["quoted"].Success ? "\"…\"" : match.Groups["hex"].Success ? "{hex}" : "{n}");

    private static string Shorten(string text) => text.Length <= MaxKeyLength ? text : text[..MaxKeyLength];

    [GeneratedRegex("""(?<guid>\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b)|(?<quoted>"[^"]*"|'[^']*')|(?<hex>\b0x[0-9a-fA-F]+\b|\b[0-9a-fA-F]{16,}\b)|(?<number>\d+(?:[.,:]\d+)*)""", RegexOptions.CultureInvariant)]
    private static partial Regex Variable();
}
