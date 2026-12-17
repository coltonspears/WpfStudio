using WpfStudio.Core.Text;

namespace WpfStudio.Core.EditorConfig;

/// <summary>
/// Rewrites the leading whitespace of every line from one indentation to another: each whole level becomes one level of
/// the new kind, and columns left over (alignment) stay as spaces. Text after the indentation is not touched, so a
/// verbatim string that starts a line is converted too, as other editors do.
/// </summary>
public static class IndentationConversion
{
    /// <param name="from">How the file is indented now; tabs count as <see cref="EditorIndentation.Size"/> columns.</param>
    public static IReadOnlyList<TextReplacement> Edits(string text, EditorIndentation from, EditorIndentation to)
    {
        var edits = new List<TextReplacement>();
        var fromSize = Math.Max(1, from.Size);
        var unit = to.Unit;
        var lineStart = 0;
        while (lineStart <= text.Length)
        {
            var end = lineStart;
            var columns = 0;
            while (end < text.Length && text[end] is ' ' or '\t')
            {
                columns = text[end] == '\t' ? (columns / fromSize + 1) * fromSize : columns + 1;
                end++;
            }
            var atLineEnd = end == text.Length || text[end] is '\r' or '\n';
            if (end > lineStart && !atLineEnd)
            {
                var replacement = string.Concat(Enumerable.Repeat(unit, columns / fromSize)) + new string(' ', columns % fromSize);
                if (!text.AsSpan(lineStart, end - lineStart).SequenceEqual(replacement)) edits.Add(new(lineStart, end - lineStart, replacement));
            }
            var next = text.IndexOfAny(['\r', '\n'], end);
            if (next < 0) break;
            lineStart = next + (text[next] == '\r' && next + 1 < text.Length && text[next + 1] == '\n' ? 2 : 1);
        }
        return edits;
    }

    /// <summary>How <paramref name="text"/> is indented, judged from its lines: tabs when more lines start with a tab.</summary>
    public static bool StartsWithTabsMostly(string text)
    {
        int tabs = 0, spaces = 0;
        foreach (var line in TextDiff.SplitLines(text))
        {
            if (line.Length == 0) continue;
            if (line[0] == '\t') tabs++;
            else if (line[0] == ' ') spaces++;
        }
        return tabs > spaces;
    }
}
