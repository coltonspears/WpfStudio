using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Debugging.DebugVisualiser;

/// <summary>
/// A string value read back from the way a debugger prints it. <paramref name="IsCut"/> is true when the debugger
/// printed only the start of it: the literal never closes, or ends in an ellipsis after its closing quote.
/// </summary>
public sealed record DebugVisualiserString(string Text, bool IsCut);

/// <summary>
/// Reads the C# string literals debuggers print back into the text they stand for, and writes text as a literal again.
/// netcoredbg prints <c>"…"</c> with <c>\"</c>, <c>\\</c>, <c>\0</c>, <c>\a</c>, <c>\b</c>, <c>\f</c>, <c>\n</c>,
/// <c>\r</c>, <c>\t</c> and <c>\v</c> escaped and every other character as it is; other debuggers also use
/// <c>\uXXXX</c>, <c>\x</c>, verbatim <c>@"…"</c> and raw <c>"""…"""</c> literals, which are read as well.
/// </summary>
public static class DebugVisualiserLiteral
{
    /// <summary>The text a printed value stands for, or null when it is not a string literal (<c>null</c>, a number, an object).</summary>
    public static DebugVisualiserString? Parse(string? shown)
    {
        if (string.IsNullOrEmpty(shown)) return null;
        var value = shown.Trim();
        if (value.StartsWith("@\"", StringComparison.Ordinal) || value.StartsWith("$@\"", StringComparison.Ordinal) || value.StartsWith("@$\"", StringComparison.Ordinal))
            return Verbatim(value, value.IndexOf('"', StringComparison.Ordinal) + 1);
        if (value.StartsWith("\"\"\"", StringComparison.Ordinal)) return Raw(value);
        if (value.StartsWith('"')) return Regular(value, 1);
        if (value.StartsWith("$\"", StringComparison.Ordinal)) return Regular(value, 2);
        return null;
    }

    /// <summary>The text as a regular C# literal that compiles back to the same string.</summary>
    public static string ToCSharpLiteral(string text)
    {
        var builder = new StringBuilder(text.Length + 2).Append('"');
        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\0':
                    builder.Append("\\0");
                    break;
                case '\a':
                    builder.Append("\\a");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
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
                case '\v':
                    builder.Append("\\v");
                    break;
                default:
                    if (char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
                    {
                        builder.Append(c).Append(text[index + 1]);
                        index++;
                    }
                    // Other control characters, lone surrogates and the line and paragraph separators would not survive a source file.
                    else if (char.IsControl(c) || char.IsSurrogate(c) || c is '\u2028' or '\u2029')
                        builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else builder.Append(c);
                    break;
            }
        }
        return builder.Append('"').ToString();
    }

    private static DebugVisualiserString Regular(string value, int start)
    {
        var builder = new StringBuilder(value.Length);
        var index = start;
        while (index < value.Length)
        {
            var c = value[index];
            if (c == '"') return new(builder.ToString(), IsCutAfter(value, index + 1));
            if (c != '\\' || index + 1 >= value.Length)
            {
                builder.Append(c);
                index++;
                continue;
            }
            var escape = value[index + 1];
            index += 2;
            switch (escape)
            {
                case '\'':
                    builder.Append('\'');
                    break;
                case '"':
                    builder.Append('"');
                    break;
                case '\\':
                    builder.Append('\\');
                    break;
                case '0':
                    builder.Append('\0');
                    break;
                case 'a':
                    builder.Append('\a');
                    break;
                case 'b':
                    builder.Append('\b');
                    break;
                case 'e':
                    builder.Append('\u001b');
                    break;
                case 'f':
                    builder.Append('\f');
                    break;
                case 'n':
                    builder.Append('\n');
                    break;
                case 'r':
                    builder.Append('\r');
                    break;
                case 't':
                    builder.Append('\t');
                    break;
                case 'v':
                    builder.Append('\v');
                    break;
                case 'u':
                    index = AppendHex(value, index, 4, 4, builder, escape);
                    break;
                case 'U':
                    index = AppendHex(value, index, 8, 8, builder, escape);
                    break;
                case 'x':
                    index = AppendHex(value, index, 1, 4, builder, escape);
                    break;
                // An escape C# does not have is shown as printed: the debugger meant something by it.
                default:
                    builder.Append('\\').Append(escape);
                    break;
            }
        }
        // No closing quote: the debugger stopped printing part way. A trailing ellipsis is its marker, not the text's.
        return new(TrimEllipsis(builder.ToString()), true);
    }

    private static int AppendHex(string value, int index, int min, int max, StringBuilder builder, char escape)
    {
        var length = 0;
        while (length < max && index + length < value.Length && Uri.IsHexDigit(value[index + length])) length++;
        if (length < min)
        {
            builder.Append('\\').Append(escape);
            return index;
        }
        var code = int.Parse(value.AsSpan(index, length), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if (code <= 0xFFFF) builder.Append((char)code);
        else if (code <= 0x10FFFF) builder.Append(char.ConvertFromUtf32(code));
        else builder.Append('\\').Append(escape).Append(value, index, length);
        return index + length;
    }

    private static DebugVisualiserString Verbatim(string value, int start)
    {
        var builder = new StringBuilder(value.Length);
        var index = start;
        while (index < value.Length)
        {
            var c = value[index];
            if (c == '"')
            {
                if (index + 1 < value.Length && value[index + 1] == '"')
                {
                    builder.Append('"');
                    index += 2;
                    continue;
                }
                return new(builder.ToString(), IsCutAfter(value, index + 1));
            }
            builder.Append(c);
            index++;
        }
        return new(TrimEllipsis(builder.ToString()), true);
    }

    /// <summary>
    /// A raw literal opens and closes with the same run of three or more quotes. Written over several lines, its first
    /// and last lines are the delimiters' and the closing line's indentation is taken off every line, as the compiler does.
    /// </summary>
    private static DebugVisualiserString Raw(string value)
    {
        var quotes = 0;
        while (quotes < value.Length && value[quotes] == '"') quotes++;
        var fence = new string('"', quotes);
        var close = value.IndexOf(fence, quotes, StringComparison.Ordinal);
        if (close < 0) return new(TrimEllipsis(value[quotes..]), true);
        var cut = IsCutAfter(value, close + quotes);
        var body = value[quotes..close];
        var lines = body.Split('\n');
        if (lines.Length < 3 || lines[0].Trim().Length != 0) return new(body, cut);
        var last = lines[^1].TrimEnd('\r');
        if (last.Trim().Length != 0) return new(body, cut);
        var indent = last.Length;
        var kept = lines[1..^1].Select(line => line.TrimEnd('\r')).Select(line => line.Length >= indent && line[..indent].Trim().Length == 0 ? line[indent..] : line.TrimStart());
        var newline = body.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return new(string.Join(newline, kept), cut);
    }

    private static bool IsCutAfter(string value, int index)
    {
        var rest = value.AsSpan(index).Trim();
        return rest.StartsWith("...", StringComparison.Ordinal) || rest.StartsWith("…", StringComparison.Ordinal);
    }

    private static string TrimEllipsis(string text) =>
        text.EndsWith("...", StringComparison.Ordinal) ? text[..^3] : text.EndsWith('…') ? text[..^1] : text;
}
