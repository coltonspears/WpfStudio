using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Resx;

/// <summary>A string literal in source: where it is, what it says, and whether it can be replaced by a resource.</summary>
public sealed record SourceString(TextSpan Span, string Value, string? NotOffered = null)
{
    public bool CanMove => NotOffered is null;
}

/// <summary>
/// Finds the string literal under the caret by reading the text from its start, so comments, character literals and
/// strings that contain quotes are never mistaken for one. No compiler is needed, which keeps the check cheap enough to run
/// whenever a menu opens.
/// </summary>
public static class StringLiteralLocator
{
    /// <summary>The C# string literal that contains <paramref name="offset"/> (its quotes included), or null.</summary>
    public static SourceString? FindCSharp(string text, int offset)
    {
        int i = 0;
        while (i < text.Length && i <= offset)
        {
            char c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                i = SkipToLineEnd(text, i);
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 2;
                continue;
            }
            if (c == '\'')
            {
                i = SkipCharLiteral(text, i);
                continue;
            }
            if (c is '"' or '@' or '$' && StringStart(text, i) is { } start)
            {
                int end = SkipString(text, i, start);
                if (offset >= i && offset <= end - 1 || offset == end && end > i)
                {
                    var span = new TextSpan(i, end - i);
                    if (start.Raw) return new(span, "", "Raw string literals are not moved to resources.");
                    if (start.Interpolated) return new(span, "", "Interpolated strings are not moved to resources: move the text around the holes by hand, or use string.Format with a resource.");
                    if (end + 1 < text.Length && text[end] is 'u' or 'U' && text[end + 1] == '8') return new(span, "", "A UTF-8 literal is bytes, not a string resource.");
                    var value = start.Verbatim ? text.Substring(i + start.Length, end - i - start.Length - 1).Replace("\"\"", "\"") : Unescape(text, i + 1, end - 1);
                    return new(span, value, ResxEdits.InvalidCharacter(value));
                }
                i = end;
                continue;
            }
            i++;
        }
        return null;
    }

    private readonly record struct Start(int Length, bool Verbatim, bool Interpolated, bool Raw, int Dollars, int Quotes);

    private static Start? StringStart(string text, int i)
    {
        int j = i, dollars = 0;
        bool at = false;
        while (j < text.Length && (text[j] == '$' || text[j] == '@') && j - i < 4)
        {
            if (text[j] == '$') dollars++; else
            {
                if (at) return null;
                at = true;
            }
            j++;
        }
        if (j >= text.Length || text[j] != '"') return null;
        // A $ or @ that is part of an identifier (@class) or not followed by a quote is not a string start; checked above.
        int quotes = 0;
        while (j + quotes < text.Length && text[j + quotes] == '"') quotes++;
        if (!at && quotes >= 3) return new(j - i + quotes, false, dollars > 0, true, dollars, quotes);
        return new(j - i + 1, at, dollars > 0, false, dollars, 1);
    }

    /// <summary>The offset just after the literal that starts at <paramref name="i"/>.</summary>
    private static int SkipString(string text, int i, Start start)
    {
        int j = i + start.Length;
        if (start.Raw)
        {
            var close = new string('"', start.Quotes);
            int end = text.IndexOf(close, j, StringComparison.Ordinal);
            if (end < 0) return text.Length;
            end += start.Quotes;
            while (end < text.Length && text[end] == '"') end++;
            return end;
        }
        while (j < text.Length)
        {
            char c = text[j];
            if (start.Verbatim)
            {
                if (c == '"')
                {
                    if (j + 1 < text.Length && text[j + 1] == '"')
                    {
                        j += 2;
                        continue;
                    }
                    return j + 1;
                }
            }
            else
            {
                if (c == '\\')
                {
                    j += 2;
                    continue;
                }
                if (c == '"') return j + 1;
                if (c is '\n' or '\r') return j;
            }
            if (start.Interpolated && c == '{')
            {
                if (j + 1 < text.Length && text[j + 1] == '{')
                {
                    j += 2;
                    continue;
                }
                j = SkipHole(text, j + 1);
                continue;
            }
            j++;
        }
        return text.Length;
    }

    // Code inside an interpolation hole, which can hold strings, character literals and braces of its own.
    private static int SkipHole(string text, int j)
    {
        int depth = 1;
        while (j < text.Length && depth > 0)
        {
            char c = text[j];
            if (c == '{') depth++;
            else if (c == '}')
            {
                depth--;
                j++;
                continue;
            }
            else if (c == '\'')
            {
                j = SkipCharLiteral(text, j);
                continue;
            }
            else if (c is '"' or '@' or '$' && StringStart(text, j) is { } nested)
            {
                j = SkipString(text, j, nested);
                continue;
            }
            j++;
        }
        return j;
    }

    private static int SkipToLineEnd(string text, int i)
    {
        int end = text.IndexOf('\n', i);
        return end < 0 ? text.Length : end + 1;
    }

    private static int SkipCharLiteral(string text, int i)
    {
        int j = i + 1;
        while (j < text.Length && j < i + 12)
        {
            if (text[j] == '\\')
            {
                j += 2;
                continue;
            }
            if (text[j] == '\'') return j + 1;
            if (text[j] is '\n' or '\r') return j;
            j++;
        }
        return i + 1;
    }

    private static string Unescape(string text, int start, int end)
    {
        var builder = new StringBuilder(end - start);
        for (int i = start; i < end; i++)
        {
            char c = text[i];
            if (c != '\\' || i + 1 >= end)
            {
                builder.Append(c);
                continue;
            }
            char e = text[++i];
            switch (e)
            {
                case 'n':
                    builder.Append('\n');
                    break;
                case 'r':
                    builder.Append('\r');
                    break;
                case 't':
                    builder.Append('\t');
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
                case 'f':
                    builder.Append('\f');
                    break;
                case 'v':
                    builder.Append('\v');
                    break;
                case 'e':
                    builder.Append('\u001b');
                    break;
                case 'u' when i + 4 < end && int.TryParse(text.AsSpan(i + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var u):
                    builder.Append((char)u);
                    i += 4;
                    break;
                case 'U' when i + 8 < end && int.TryParse(text.AsSpan(i + 1, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var big) && big <= 0x10FFFF:
                    builder.Append(char.ConvertFromUtf32(big));
                    i += 8;
                    break;
                case 'x':
                    int digits = 0;
                    while (digits < 4 && i + 1 + digits < end && Uri.IsHexDigit(text[i + 1 + digits])) digits++;
                    if (digits == 0)
                    {
                        builder.Append('x');
                        break;
                    }
                    builder.Append((char)int.Parse(text.AsSpan(i + 1, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
                    i += digits;
                    break;
                default:
                    builder.Append(e);
                    break;
            }
        }
        return builder.ToString();
    }

    /// <summary>
    /// An attribute's value as an XML parser reads it: references resolved, and each tab, line break or CRLF written in the
    /// file a space. A character written as a reference, such as <c>&amp;#10;</c>, stays what it is.
    /// </summary>
    private static string DecodeAttribute(string text, TextSpan span)
    {
        var builder = new StringBuilder(span.Length);
        for (int i = span.Start; i < span.End; i++)
        {
            char c = text[i];
            if (c == '&' && text.IndexOf(';', i, Math.Min(span.End - i, 12)) is var semi && semi > i && ResxFile.ResolveEntity(text.AsSpan(i + 1, semi - i - 1)) is { } resolved)
            {
                builder.Append(resolved);
                i = semi;
                continue;
            }
            if (c == '\r' && i + 1 < span.End && text[i + 1] == '\n') i++;
            builder.Append(c is '\t' or '\r' or '\n' ? ' ' : c);
        }
        return builder.ToString();
    }

    /// <summary>
    /// The XAML attribute value that contains <paramref name="offset"/>, as long as it is plain text: markup extensions,
    /// namespace declarations and the x: directives that are names rather than text are not offered.
    /// </summary>
    public static SourceString? FindXamlAttribute(string text, int offset)
    {
        int i = 0;
        while (i < text.Length && i <= offset)
        {
            int lt = text.IndexOf('<', i);
            if (lt < 0 || lt > offset) return null;
            if (string.CompareOrdinal(text, lt, "<!--", 0, 4) == 0)
            {
                int end = text.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 3;
                continue;
            }
            if (string.CompareOrdinal(text, lt, "<![CDATA[", 0, 9) == 0)
            {
                int end = text.IndexOf("]]>", lt, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 3;
                continue;
            }
            if (lt + 1 < text.Length && text[lt + 1] is '?' or '!' or '/')
            {
                int end = text.IndexOf('>', lt);
                i = end < 0 ? text.Length : end + 1;
                continue;
            }
            int j = lt + 1;
            while (j < text.Length && !char.IsWhiteSpace(text[j]) && text[j] is not '>' and not '/') j++;
            while (j < text.Length)
            {
                while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
                if (j >= text.Length || text[j] == '>' || text[j] == '/') break;
                int nameStart = j;
                while (j < text.Length && !char.IsWhiteSpace(text[j]) && text[j] is not '=' and not '>' and not '/') j++;
                var name = text[nameStart..j];
                while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
                if (j >= text.Length || text[j] != '=') break;
                j++;
                while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
                if (j >= text.Length || text[j] is not ('"' or '\'')) break;
                int valueStart = j + 1, valueEnd = text.IndexOf(text[j], valueStart);
                if (valueEnd < 0) return null;
                if (offset >= valueStart - 1 && offset <= valueEnd)
                {
                    var span = new TextSpan(valueStart, valueEnd - valueStart);
                    var raw = text.Substring(valueStart, valueEnd - valueStart);
                    if (name.StartsWith("xmlns", StringComparison.Ordinal) || name.StartsWith("x:", StringComparison.Ordinal) && name is not "x:Uid")
                        return new(span, raw, $"{name} is not display text.");
                    if (name is "x:Uid") return new(span, raw, "x:Uid is not display text.");
                    if (raw.StartsWith('{') && !raw.StartsWith("{}", StringComparison.Ordinal)) return new(span, raw, "The value is already a markup extension.");
                    if (raw.Length == 0) return new(span, raw, "The value is empty.");
                    var value = DecodeAttribute(text, span);
                    if (value.StartsWith("{}", StringComparison.Ordinal)) value = value[2..];
                    return new(span, value, ResxEdits.InvalidCharacter(value));
                }
                j = valueEnd + 1;
            }
            int close = text.IndexOf('>', j);
            i = close < 0 ? text.Length : close + 1;
        }
        return null;
    }
}
