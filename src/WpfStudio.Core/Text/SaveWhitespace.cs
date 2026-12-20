namespace WpfStudio.Core.Text;

/// <summary>
/// What saving does to a file's whitespace. <paramref name="TrimTrailingWhitespace"/> removes spaces and tabs at line ends;
/// <paramref name="FinalNewline"/> true adds a final line break, false removes the trailing ones, null leaves the end
/// alone; <paramref name="LineEnding"/> ("\n", "\r\n" or "\r") rewrites every line break, null keeps them.
/// <paramref name="NewLine"/> is the break a final line break uses in a text that has none yet.
/// </summary>
public sealed record SaveWhitespaceRules(bool TrimTrailingWhitespace, bool? FinalNewline, string? LineEnding, string? NewLine = null)
{
    public static SaveWhitespaceRules None { get; } = new(false, null, null);
    public bool IsNone => !TrimTrailingWhitespace && FinalNewline is null && LineEnding is null;

    /// <summary>What remains of these rules when the text's literals are unknown: at most a missing final line break.</summary>
    public SaveWhitespaceRules Without(TextProtection protection) => protection.Spans is not null ? this
        : new(false, protection.EndIsSafe && FinalNewline == true ? true : null, null, NewLine);

    /// <summary>True when unknown literals stop these rules from doing something they ask for.</summary>
    public bool IsLimitedBy(TextProtection protection) => protection.Spans is null && !Equals(Without(protection));
}

/// <summary>
/// Save-time whitespace edits that follow an <c>.editorconfig</c> as well as the editor settings. Each line gives at most
/// one edit, so the caret stays where it was on every line the edits do not touch, and the edits are one undo step.
/// <para>
/// The guarantee: nothing inside <see cref="ProtectedText.Verbatim"/> changes, no line break inside
/// <see cref="ProtectedText.LineBreaks"/> changes, and trailing whitespace is removed only from lines whose end lies
/// outside both. When the protected parts are unknown (<see cref="TextProtection.Spans"/> is null) no whitespace is
/// trimmed and no line break rewritten; the file is left wrong by omission, never altered.
/// </para>
/// </summary>
public static class SaveWhitespace
{
    public static IReadOnlyList<TextReplacement> Edits(string text, SaveWhitespaceRules rules, TextProtection protection)
    {
        var edits = new List<TextReplacement>();
        rules = rules.Without(protection);
        var spans = protection.Spans ?? ProtectedText.None;
        if (rules.IsNone || text.Length == 0) return edits;
        var lines = Lines(text);
        var eol = rules.LineEnding ?? DominantLineEnding(text) ?? rules.NewLine ?? "\n";
        int Trimmed(Line line)
        {
            var end = line.ContentEnd;
            if (rules.TrimTrailingWhitespace) while (end > line.Start && text[end - 1] is ' ' or '\t') end--;
            return end < line.ContentEnd && spans.IsVerbatim(end, line.ContentEnd) ? line.ContentEnd : end;
        }
        var last = lines.Count - 1;
        if (rules.FinalNewline == false)
        {
            // The text ends after the last line with something on it; everything after that goes.
            var kept = last;
            while (kept >= 0 && Trimmed(lines[kept]) == lines[kept].Start) kept--;
            if (kept < 0) return edits;
            var end = Trimmed(lines[kept]);
            if (!spans.IsVerbatim(end, text.Length))
            {
                for (var i = 0; i < kept; i++) Add(edits, text, lines[i], Trimmed(lines[i]), rules.LineEnding, spans);
                if (end < text.Length) edits.Add(new(end, text.Length - end, ""));
                return edits;
            }
            // The end lies inside protected text, so it stays; the lines are tidied as usual.
            rules = rules with { FinalNewline = null };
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
            Add(edits, text, line, end, rules.LineEnding, spans);
        }
        return edits;
    }

    private static void Add(List<TextReplacement> edits, string text, Line line, int trimmedEnd, string? lineEnding, ProtectedText spans)
    {
        var breakText = text.AsSpan(line.ContentEnd, line.End - line.ContentEnd);
        var rewrite = lineEnding is not null && line.HasBreak && !breakText.SequenceEqual(lineEnding) && !spans.KeepsBreak(line.ContentEnd, line.End);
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
            if (text[i] == '\n')
            {
                lines.Add(new(start, i, i + 1));
                start = i + 1;
            }
            else if (text[i] == '\r')
            {
                var end = i + 1 < text.Length && text[i + 1] == '\n' ? i + 2 : i + 1;
                lines.Add(new(start, i, end));
                start = end;
                i = end - 1;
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
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    crlf++;
                    i++;
                }
                else cr++;
            }
        }
        if (crlf + lf + cr == 0) return null;
        return crlf >= lf && crlf >= cr ? "\r\n" : lf >= cr ? "\n" : "\r";
    }
}
