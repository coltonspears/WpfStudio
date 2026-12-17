namespace WpfStudio.Core.Text;

/// <summary>
/// What saving does to a file's whitespace. <paramref name="TrimTrailingWhitespace"/> removes spaces and tabs at line ends;
/// <paramref name="FinalNewline"/> true adds a final line break, false removes the trailing ones, null leaves the end
/// alone; <paramref name="LineEnding"/> ("\n", "\r\n" or "\r") rewrites every line break, null keeps them.
/// </summary>
public sealed record SaveWhitespaceRules(bool TrimTrailingWhitespace, bool? FinalNewline, string? LineEnding)
{
    public static SaveWhitespaceRules None { get; } = new(false, null, null);
    public bool IsNone => !TrimTrailingWhitespace && FinalNewline is null && LineEnding is null;
}

/// <summary>
/// Save-time whitespace edits that follow an <c>.editorconfig</c> as well as the editor settings. Each line gives at most
/// one edit, so the caret stays where it was on every line the edits do not touch, and the edits are one undo step.
/// </summary>
public static class SaveWhitespace
{
    public static IReadOnlyList<TextReplacement> Edits(string text, SaveWhitespaceRules rules)
    {
        var edits = new List<TextReplacement>();
        if (rules.IsNone || text.Length == 0) return edits;
        var lines = Lines(text);
        var eol = rules.LineEnding ?? (text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : text.Contains('\n', StringComparison.Ordinal) ? "\n" : text.Contains('\r', StringComparison.Ordinal) ? "\r" : "\n");
        int Trimmed(Line line)
        {
            var end = line.ContentEnd;
            if (rules.TrimTrailingWhitespace) while (end > line.Start && text[end - 1] is ' ' or '\t') end--;
            return end;
        }
        var last = lines.Count - 1;
        if (rules.FinalNewline == false)
        {
            // The text ends after the last line with something on it; everything after that goes.
            var kept = last;
            while (kept >= 0 && Trimmed(lines[kept]) == lines[kept].Start) kept--;
            if (kept < 0) return edits;
            for (var i = 0; i < kept; i++) Add(edits, text, lines[i], Trimmed(lines[i]), rules.LineEnding);
            var end = Trimmed(lines[kept]);
            if (end < text.Length) edits.Add(new(end, text.Length - end, ""));
            return edits;
        }
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var end = Trimmed(line);
            if (i == last && !line.HasBreak)
            {
                // The last line has no break after it: add one when asked and the line has something on it.
                var addBreak = rules.FinalNewline == true && end > line.Start;
                // A last line of nothing but spaces that trimming empties leaves the text ending in the previous break.
                if (end < line.ContentEnd || addBreak) edits.Add(new(end, line.ContentEnd - end, addBreak ? eol : ""));
                continue;
            }
            Add(edits, text, line, end, rules.LineEnding);
        }
        return edits;
    }

    private static void Add(List<TextReplacement> edits, string text, Line line, int trimmedEnd, string? lineEnding)
    {
        var breakText = text.AsSpan(line.ContentEnd, line.End - line.ContentEnd);
        var rewrite = lineEnding is not null && line.HasBreak && !breakText.SequenceEqual(lineEnding);
        if (rewrite) edits.Add(new(trimmedEnd, line.End - trimmedEnd, lineEnding!));
        else if (trimmedEnd < line.ContentEnd) edits.Add(new(trimmedEnd, line.ContentEnd - trimmedEnd, ""));
    }

    private readonly record struct Line(int Start, int ContentEnd, int End)
    {
        public bool HasBreak => End > ContentEnd;
    }

    // Lines with their breaks: "\r\n", "\n" or a lone "\r". The last line may be empty.
    private static List<Line> Lines(string text)
    {
        var lines = new List<Line>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') { lines.Add(new(start, i, i + 1)); start = i + 1; }
            else if (text[i] == '\r')
            {
                var end = i + 1 < text.Length && text[i + 1] == '\n' ? i + 2 : i + 1;
                lines.Add(new(start, i, end));
                start = end; i = end - 1;
            }
        }
        lines.Add(new(start, text.Length, text.Length));
        return lines;
    }

    /// <summary>The line ending a file mostly uses: "\r\n", "\n" or "\r"; null when it has no line breaks.</summary>
    public static string? DominantLineEnding(string text)
    {
        int crlf = 0, lf = 0, cr = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') lf++;
            else if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') { crlf++; i++; }
                else cr++;
            }
        }
        if (crlf + lf + cr == 0) return null;
        return crlf >= lf && crlf >= cr ? "\r\n" : lf >= cr ? "\n" : "\r";
    }
}
