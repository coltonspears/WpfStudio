using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Text.PasteAs;

/// <summary>
/// Text written as a C# string literal whose value is exactly that text. None of the forms is interpolated, so braces
/// stay braces.
/// </summary>
public static class PasteAsCSharpString
{
    /// <summary>A regular literal: quotes, backslashes, line breaks and control characters escaped.</summary>
    public static string Regular(string text)
    {
        var builder = new StringBuilder(text.Length + 2).Append('"');
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '\\':
                    builder.Append(@"\\");
                    break;
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\0':
                    builder.Append(@"\0");
                    break;
                case '\a':
                    builder.Append(@"\a");
                    break;
                case '\b':
                    builder.Append(@"\b");
                    break;
                case '\f':
                    builder.Append(@"\f");
                    break;
                case '\n':
                    builder.Append(@"\n");
                    break;
                case '\r':
                    builder.Append(@"\r");
                    break;
                case '\t':
                    builder.Append(@"\t");
                    break;
                case '\v':
                    builder.Append(@"\v");
                    break;
                default:
                    if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        builder.Append(c).Append(text[++i]);
                        break;
                    }
                    // Other control characters, the line separators C# treats as line breaks, and halves of a broken surrogate
                    // pair cannot stand in a literal as they are.
                    if (char.IsControl(c) || char.IsSurrogate(c) || c is '\u0085' or '\u2028' or '\u2029')
                        builder.Append(@"\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else builder.Append(c);
                    break;
            }
        }
        return builder.Append('"').ToString();
    }

    /// <summary>A verbatim literal: only quotes are doubled, and line breaks stay line breaks.</summary>
    public static string Verbatim(string text) => "@\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    /// <summary>
    /// A raw string literal, delimited by one more quote than the longest run of quotes in the text and never fewer than
    /// three. Text of one line that neither starts nor ends with a quote stays on one line; anything else is written as a
    /// multi-line literal whose lines, and the closing quotes, are indented by <paramref name="indentation"/>, which the
    /// compiler then removes again from the value. Text holding one of the Unicode line separators, which a raw literal
    /// cannot hold, is written as a regular literal instead.
    /// </summary>
    public static string Raw(string text, string indentation, string newline)
    {
        // C# reads these as line breaks inside a raw literal but cannot keep them there; a regular literal escapes them.
        if (text.AsSpan().IndexOfAny('\u0085', '\u2028', '\u2029') >= 0) return Regular(text);
        var delimiter = new string('"', Math.Max(3, LongestRun(text, '"') + 1));
        var lines = PasteAsInsertion.SplitLines(text);
        if (lines.Count == 1 && text.Length > 0 && text[0] != '"' && text[^1] != '"') return delimiter + text + delimiter;
        var builder = new StringBuilder(text.Length + (lines.Count + 2) * (indentation.Length + newline.Length) + 2 * delimiter.Length).Append(delimiter);
        foreach (var line in lines) builder.Append(newline).Append(line.Length == 0 ? "" : indentation).Append(line);
        return builder.Append(newline).Append(indentation).Append(delimiter).ToString();
    }

    /// <summary>The length of the longest run of <paramref name="c"/> in <paramref name="text"/>.</summary>
    public static int LongestRun(string text, char c)
    {
        int longest = 0, run = 0;
        foreach (var current in text)
        {
            run = current == c ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        return longest;
    }
}
