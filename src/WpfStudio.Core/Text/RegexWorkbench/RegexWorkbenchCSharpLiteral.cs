using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text.RegexWorkbench;

/// <summary>A C# string literal found at the caret: the pattern it holds, the options written beside it, and where it is.</summary>
public sealed record RegexWorkbenchLiteral(string Pattern, RegexOptions Options, int Start, int Length);

/// <summary>
/// Reads C# string literals: finds the one the caret is in (regular, verbatim or raw, single- or multi-line), turns it into
/// the string it stands for, and reads <c>RegexOptions.X | RegexOptions.Y</c> written after it in the same call or attribute.
/// It is a lexer, not a compiler: comments, character literals and every kind of string are skipped correctly, so a quote in a
/// comment does not confuse it, but it does not know what the call means.
/// </summary>
public static partial class RegexWorkbenchCSharpLiteral
{
    /// <summary>How far after the literal the options are looked for; a call longer than this is cut short.</summary>
    private const int OptionsReach = 4000;

    /// <summary>The literal around <paramref name="offset"/>, or null with a sentence for the user saying why not.</summary>
    public static RegexWorkbenchLiteral? ReadAt(string text, int offset, out string? problem)
    {
        problem = null;
        offset = Math.Clamp(offset, 0, text.Length);
        var lineStart = true;
        for (var i = 0; i < text.Length && i <= offset;)
        {
            var c = text[i];
            if (c == '\n')
            {
                lineStart = true;
                i++;
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            if (lineStart && c == '#')
            {
                i = LineEnd(text, i);
                continue;
            }
            lineStart = false;
            if (c == '/' && Next(text, i) == '/')
            {
                i = LineEnd(text, i);
                continue;
            }
            if (c == '/' && Next(text, i) == '*')
            {
                var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? text.Length : close + 2;
                continue;
            }
            if (c == '\'')
            {
                i = SkipCharacter(text, i);
                continue;
            }
            if (StringAt(text, i) is { } kind)
            {
                var end = ScanString(text, i, kind, out var closed);
                if (offset > i && offset <= end)
                {
                    if (kind.Interpolated)
                    {
                        problem = "The caret is in an interpolated string. The workbench reads plain, verbatim and raw string literals.";
                        return null;
                    }
                    if (!closed)
                    {
                        problem = "The string literal at the caret is not closed.";
                        return null;
                    }
                    var value = Value(text, i, end, kind);
                    if (value is null)
                    {
                        problem = "The string literal at the caret could not be read; check its escapes.";
                        return null;
                    }
                    return new(value, OptionsAfter(text, end), i, end - i);
                }
                i = Math.Max(end, i + 1);
                continue;
            }
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                continue;
            }
            i++;
        }
        problem = "The caret is not in a string literal. Put it inside the pattern's quotes and try again.";
        return null;
    }

    /// <summary>The string a whole literal stands for (delimiters included), or null when it is not one literal.</summary>
    public static string? Read(string literal)
    {
        if (StringAt(literal, 0) is not { Interpolated: false } kind) return null;
        var end = ScanString(literal, 0, kind, out var closed);
        return closed && end == literal.Length ? Value(literal, 0, end, kind) : null;
    }

    private static char Next(string text, int i) => i + 1 < text.Length ? text[i + 1] : '\0';

    private static int LineEnd(string text, int i)
    {
        var end = text.IndexOf('\n', i);
        return end < 0 ? text.Length : end;
    }

    private static int SkipCharacter(string text, int i)
    {
        for (var j = i + 1; j < text.Length; j++)
        {
            if (text[j] == '\\')
            {
                j++;
                continue;
            }
            if (text[j] == '\'' || text[j] == '\n') return j + 1;
        }
        return text.Length;
    }

    /// <summary>What kind of string a literal is: how long its prefix is, how many $, whether verbatim, how many opening quotes.</summary>
    private readonly record struct StringKind(int Prefix, int Dollars, bool Verbatim, int Quotes)
    {
        public bool Interpolated => Dollars > 0;
        public bool Raw => Quotes >= 3;
    }

    private static StringKind? StringAt(string text, int i)
    {
        var j = i;
        var dollars = 0;
        var verbatim = false;
        while (j < text.Length && (text[j] == '$' || text[j] == '@'))
        {
            if (text[j] == '$') dollars++; else if (verbatim) return null; else verbatim = true;
            j++;
        }
        if (j >= text.Length || text[j] != '"') return null;
        var quotes = 0;
        while (j + quotes < text.Length && text[j + quotes] == '"') quotes++;
        // "" is an empty string, and a verbatim string doubles its quotes, so neither is raw.
        if (quotes == 2 || verbatim) quotes = 1;
        if (dollars > 1 && quotes < 3) return null;
        return new(j - i, dollars, verbatim, quotes >= 3 ? quotes : 1);
    }

    /// <summary>
    /// The offset just after the literal starting at <paramref name="i"/> (past a u8 suffix); when it never closes, the end of
    /// its line (a regular string) or of the text, with <paramref name="closed"/> false.
    /// </summary>
    private static int ScanString(string text, int i, StringKind kind, out bool closed)
    {
        closed = true;
        var j = i + kind.Prefix + kind.Quotes;
        if (kind.Raw)
        {
            var closing = new string('"', kind.Quotes);
            var at = text.IndexOf(closing, j, StringComparison.Ordinal);
            if (at < 0)
            {
                closed = false;
                return text.Length;
            }
            return Suffix(text, at + kind.Quotes);
        }
        while (j < text.Length)
        {
            var c = text[j];
            if (kind.Interpolated && c == '{')
            {
                if (Next(text, j) == '{')
                {
                    j += 2;
                    continue;
                }
                j = SkipHole(text, j + 1);
                continue;
            }
            if (kind.Verbatim)
            {
                if (c == '"')
                {
                    if (Next(text, j) == '"')
                    {
                        j += 2;
                        continue;
                    }
                    return Suffix(text, j + 1);
                }
                j++;
                continue;
            }
            if (c == '\\')
            {
                j += 2;
                continue;
            }
            if (c == '"') return Suffix(text, j + 1);
            if (c == '\n')
            {
                closed = false;
                return j;
            } // unterminated: stops at the line's end
            j++;
        }
        closed = false;
        return text.Length;
    }

    private static int Suffix(string text, int end) =>
        end + 1 < text.Length && (text[end] is 'u' or 'U') && (text[end + 1] is '8') ? end + 2 : end;

    /// <summary>Skips an interpolation hole up to its closing brace, stepping over strings and nested braces inside it.</summary>
    private static int SkipHole(string text, int j)
    {
        var depth = 0;
        while (j < text.Length)
        {
            var c = text[j];
            if (StringAt(text, j) is { } inner)
            {
                j = Math.Max(ScanString(text, j, inner, out _), j + 1);
                continue;
            }
            if (c == '\'')
            {
                j = SkipCharacter(text, j);
                continue;
            }
            if (c is '{' or '(' or '[') depth++;
            else if (c is ')' or ']') depth--;
            else if (c == '}')
            {
                if (depth == 0) return j + 1;
                depth--;
            }
            j++;
        }
        return text.Length;
    }

    private static string? Value(string text, int start, int end, StringKind kind)
    {
        if (end - start >= 3 && text[end - 1] == '8' && (text[end - 2] is 'u' or 'U') && text[end - 3] == '"') end -= 2;
        var contentStart = start + kind.Prefix + kind.Quotes;
        var contentEnd = end - kind.Quotes;
        if (contentEnd < contentStart) return null;
        var content = text[contentStart..contentEnd];
        if (kind.Raw) return RawValue(content);
        if (kind.Verbatim) return content.Replace("\"\"", "\"", StringComparison.Ordinal);
        return Unescape(content);
    }

    /// <summary>A raw literal's content: on one line as it is; on several, without the first and last line breaks and the closing line's indentation.</summary>
    private static string? RawValue(string content)
    {
        var firstBreak = content.IndexOf('\n', StringComparison.Ordinal);
        if (firstBreak < 0) return content;
        if (content[..firstBreak].TrimEnd('\r').Trim().Length != 0) return null;
        var lastBreak = content.LastIndexOf('\n');
        var indentation = content[(lastBreak + 1)..];
        if (indentation.Trim().Length != 0) return null;
        if (lastBreak == firstBreak) return "";
        var newline = firstBreak > 0 && content[firstBreak - 1] == '\r' ? "\r\n" : "\n";
        var inner = content[(firstBreak + 1)..lastBreak];
        if (inner.EndsWith('\r')) inner = inner[..^1];
        var lines = inner.Split('\n').Select(line => line.EndsWith('\r') ? line[..^1] : line).ToArray();
        var result = new StringBuilder();
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (index > 0) result.Append(newline);
            if (line.StartsWith(indentation, StringComparison.Ordinal)) result.Append(line, indentation.Length, line.Length - indentation.Length);
            else if (line.Trim().Length == 0) { /* a blank line may be shorter than the indentation */ }
            else return null;
        }
        return result.ToString();
    }

    private static string? Unescape(string content)
    {
        var result = new StringBuilder(content.Length);
        for (var i = 0; i < content.Length; i++)
        {
            var c = content[i];
            if (c != '\\')
            {
                result.Append(c);
                continue;
            }
            if (++i >= content.Length) return null;
            switch (content[i])
            {
                case '\'':
                    result.Append('\'');
                    break;
                case '"':
                    result.Append('"');
                    break;
                case '\\':
                    result.Append('\\');
                    break;
                case '0':
                    result.Append('\0');
                    break;
                case 'a':
                    result.Append('\a');
                    break;
                case 'b':
                    result.Append('\b');
                    break;
                case 'e':
                    result.Append('\u001B');
                    break;
                case 'f':
                    result.Append('\f');
                    break;
                case 'n':
                    result.Append('\n');
                    break;
                case 'r':
                    result.Append('\r');
                    break;
                case 't':
                    result.Append('\t');
                    break;
                case 'v':
                    result.Append('\v');
                    break;
                case 'x':
                    {
                        var digits = 0;
                        while (digits < 4 && i + 1 + digits < content.Length && char.IsAsciiHexDigit(content[i + 1 + digits])) digits++;
                        if (digits == 0) return null;
                        result.Append((char)int.Parse(content.AsSpan(i + 1, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += digits;
                        break;
                    }
                case 'u' or 'U':
                    {
                        var digits = content[i] == 'u' ? 4 : 8;
                        if (i + 1 + digits > content.Length || !content.AsSpan(i + 1, digits).ToString().All(char.IsAsciiHexDigit)) return null;
                        var value = int.Parse(content.AsSpan(i + 1, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        if (value > 0x10FFFF) return null;
                        result.Append(char.ConvertFromUtf32(value));
                        i += digits;
                        break;
                    }
                default:
                    return null;
            }
        }
        return result.ToString();
    }

    /// <summary>
    /// The RegexOptions written after the literal in the same argument list, up to the parenthesis or bracket that closes it,
    /// or a ';' — so <c>new Regex(@"\d+", RegexOptions.IgnoreCase | RegexOptions.Multiline)</c> gives both. Strings and
    /// comments in between are skipped. Names that are not options the workbench offers (Compiled, say) are left out.
    /// </summary>
    public static RegexOptions OptionsAfter(string text, int end)
    {
        var code = new StringBuilder();
        var depth = 0;
        var limit = Math.Min(text.Length, end + OptionsReach);
        for (var i = end; i < limit;)
        {
            var c = text[i];
            if (c == '/' && Next(text, i) == '/')
            {
                i = LineEnd(text, i);
                continue;
            }
            if (c == '/' && Next(text, i) == '*')
            {
                var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? text.Length : close + 2;
                continue;
            }
            if (c == '\'')
            {
                i = SkipCharacter(text, i);
                code.Append(' ');
                continue;
            }
            if (StringAt(text, i) is { } kind)
            {
                i = Math.Max(ScanString(text, i, kind, out _), i + 1);
                code.Append(' ');
                continue;
            }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}')
            {
                if (depth == 0) break;
                depth--;
            }
            else if (c == ';' && depth == 0) break;
            code.Append(c);
            i++;
        }
        var options = RegexOptions.None;
        foreach (Match match in OptionName().Matches(code.ToString()))
            if (Enum.TryParse<RegexOptions>(match.Groups[1].Value, ignoreCase: false, out var flag) && Enum.IsDefined(flag)) options |= flag;
        return options & RegexWorkbenchOptionRules.Offered;
    }

    [GeneratedRegex(@"\bRegexOptions\s*\.\s*([A-Za-z]+)\b")]
    private static partial Regex OptionName();
}
