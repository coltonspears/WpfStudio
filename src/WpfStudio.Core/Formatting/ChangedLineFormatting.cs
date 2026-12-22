using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Formatting;

/// <summary>A character range <c>[Start, End)</c> of the current text.</summary>
public readonly record struct TextSpan(int Start, int End)
{
    public int Length => End - Start;
}

/// <summary>
/// "Format only the lines I changed": the lines that differ from the text last saved or loaded, and the formatter edits
/// that stay inside them. Formatting the whole file and keeping only those edits gives the same indentation a range
/// format would, without asking each formatter for ranges, and leaves every untouched line byte for byte as it was.
/// </summary>
public static class ChangedLineFormatting
{
    /// <summary>
    /// One-based numbers of the lines of <paramref name="current"/> that were added or changed since <paramref name="saved"/>,
    /// as inclusive runs. A change of line endings alone is not a change. Lines that were only removed leave no run.
    /// </summary>
    public static IReadOnlyList<(int First, int Last)> ChangedLines(string saved, string current, CancellationToken token = default)
    {
        var runs = new List<(int, int)>();
        if (saved == current) return runs;
        var diff = TextDiff.Compute(saved, current, cancellationToken: token, wordSpans: false);
        int? first = null, last = null;
        foreach (var row in diff.Rows)
        {
            if (row.Kind is DiffRowKind.Added or DiffRowKind.Modified && row.NewLine is { } line)
            {
                if (last == line - 1) last = line;
                else
                {
                    if (first is not null) runs.Add((first.Value, last!.Value));
                    first = last = line;
                }
            }
        }
        if (first is not null) runs.Add((first.Value, last!.Value));
        return runs;
    }

    /// <summary>
    /// The character spans of the changed lines in <paramref name="current"/>. Each span starts at the line break before its
    /// first line, so an edit to that line's indentation is inside it, and ends where its last line's text ends.
    /// </summary>
    public static IReadOnlyList<TextSpan> Spans(string current, IReadOnlyList<(int First, int Last)> lines)
    {
        var spans = new List<TextSpan>();
        if (lines.Count == 0) return spans;
        var starts = LineStarts(current);
        foreach (var (first, last) in lines)
        {
            if (first < 1 || first > starts.Count) continue;
            var start = starts[first - 1];
            if (first > 1) start -= start >= 2 && current[start - 2] == '\r' && current[start - 1] == '\n' ? 2 : 1;
            var lastIndex = Math.Min(last, starts.Count) - 1;
            var end = lastIndex + 1 < starts.Count ? starts[lastIndex + 1] : current.Length;
            while (end > starts[lastIndex] && current[end - 1] is '\n' or '\r') end--;
            spans.Add(new(start, Math.Max(start, end)));
        }
        return spans;
    }

    /// <summary>The edits of <paramref name="edits"/> that lie wholly inside one of <paramref name="spans"/>.</summary>
    public static IReadOnlyList<TextEdit> Within(IReadOnlyList<TextEdit> edits, IReadOnlyList<TextSpan> spans) =>
        edits.Where(edit => spans.Any(span => edit.Start >= span.Start && edit.Start + edit.Length <= span.End)).ToArray();

    private static List<int> LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            if (text[i] is '\n' or '\r') starts.Add(i + 1);
        }
        return starts;
    }
}
