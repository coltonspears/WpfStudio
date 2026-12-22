using System.Text;

namespace WpfStudio.Core.Text.PasteAs;

/// <summary>XML escaping and comments, for pasting sample text into XAML, XML and C#.</summary>
public static class PasteAsMarkup
{
    /// <summary>
    /// The text with <c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c> and both quotes escaped, so it can stand in an attribute value or
    /// in element content. Characters XML 1.0 does not allow anywhere (control characters other than tab and line breaks,
    /// U+FFFE, U+FFFF and halves of a broken surrogate pair) are left out, since no escape makes them valid.
    /// </summary>
    public static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length + 16);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '&':
                    builder.Append("&amp;");
                    break;
                case '<':
                    builder.Append("&lt;");
                    break;
                case '>':
                    builder.Append("&gt;");
                    break;
                case '"':
                    builder.Append("&quot;");
                    break;
                case '\'':
                    builder.Append("&apos;");
                    break;
                case '\t' or '\n' or '\r':
                    builder.Append(c);
                    break;
                default:
                    if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        builder.Append(c).Append(text[++i]);
                        break;
                    }
                    if (c < ' ' || c is '\uFFFE' or '\uFFFF' || char.IsSurrogate(c)) break;
                    builder.Append(c);
                    break;
            }
        }
        return builder.ToString();
    }

    /// <summary>
    /// Each line as a <c>//</c> comment. A final line break does not add an empty comment line. The first line goes where
    /// the caret is; the others start with <paramref name="indentation"/>.
    /// </summary>
    public static string CSharpComment(string text, string indentation, string newline)
    {
        var lines = ContentLines(text);
        return string.Join(newline + indentation, lines.Select(line => line.Length == 0 ? "//" : "// " + line));
    }

    /// <summary>
    /// The text in one <c>&lt;!-- --&gt;</c> comment. A comment may not contain <c>--</c>, so every such pair is split by a
    /// space; and the text never touches the closing <c>--&gt;</c>. Several lines put the comment's ends on lines of their own.
    /// </summary>
    public static string XmlComment(string text, string indentation, string newline)
    {
        var lines = ContentLines(text).Select(SafeInComment).ToList();
        if (lines.Count == 1) return "<!-- " + lines[0] + " -->";
        var builder = new StringBuilder("<!--");
        foreach (var line in lines) builder.Append(newline).Append(line.Length == 0 ? "" : indentation).Append(line);
        return builder.Append(newline).Append(indentation).Append("-->").ToString();
    }

    private static string SafeInComment(string line)
    {
        while (line.Contains("--", StringComparison.Ordinal)) line = line.Replace("--", "- -", StringComparison.Ordinal);
        return line;
    }

    // The lines of the text without the empty line a final line break would leave.
    private static List<string> ContentLines(string text)
    {
        var lines = PasteAsInsertion.SplitLines(text);
        if (lines.Count > 1 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }
}
