namespace WpfStudio.Core.Text;

/// <summary>A bookmark as kept per workspace: the file, its line (one-based) and an optional label.</summary>
public sealed record BookmarkItem(string Path, int Line, string Label = "");

/// <summary>
/// Keeps line numbers on their lines through an edit, as bookmarks need: text inserted or removed above a line moves it,
/// an edit within or below it does not, and a line whose text was removed goes to where the removal began.
/// </summary>
public static class LineAnchors
{
    /// <summary>
    /// Where each of <paramref name="lines"/> of <paramref name="before"/> is in <paramref name="after"/>. The edit is
    /// taken to be the one stretch between the texts' common start and common end, which is what typing, pasting and an
    /// undo produce. Lines are one-based; the result is in the same order as the input.
    /// </summary>
    public static int[] Follow(string before, string after, IReadOnlyList<int> lines)
    {
        var result = lines.ToArray();
        if (lines.Count == 0 || ReferenceEquals(before, after) || before == after) return result;
        int prefix = before.AsSpan().CommonPrefixLength(after);
        int most = Math.Min(before.Length, after.Length) - prefix;
        int suffix = Math.Min(most, CommonSuffixLength(before.AsSpan(prefix), after.AsSpan(prefix)));
        int removedEnd = before.Length - suffix;
        int startLine = before.AsSpan(0, prefix).Count('\n') + 1;
        int shift = after.AsSpan(prefix, after.Length - suffix - prefix).Count('\n') - before.AsSpan(prefix, removedEnd - prefix).Count('\n');
        if (shift == 0 && !before.AsSpan(prefix, removedEnd - prefix).Contains('\n')) return result;
        var starts = LineStarts(before, lines.Max());
        for (int index = 0; index < result.Length; index++)
        {
            int line = result[index];
            if (line < 1 || line > starts.Count) continue;
            int start = starts[line - 1];
            // A line beginning before the edit keeps its number; one beginning after it moves with the text; one whose
            // start was removed lands where the removal began.
            if (start < prefix) continue;
            result[index] = start >= removedEnd ? line + shift : startLine;
        }
        return result;
    }

    private static int CommonSuffixLength(ReadOnlySpan<char> first, ReadOnlySpan<char> second)
    {
        int length = 0, max = Math.Min(first.Length, second.Length);
        while (length < max && first[first.Length - 1 - length] == second[second.Length - 1 - length]) length++;
        return length;
    }

    /// <summary>The offsets of the first <paramref name="count"/> lines' starts, fewer when the text is shorter.</summary>
    public static List<int> LineStarts(string text, int count)
    {
        var starts = new List<int>(Math.Min(count, 4096)) { 0 };
        int at = 0;
        while (starts.Count < count && (at = text.IndexOf('\n', at)) >= 0) starts.Add(++at);
        return starts;
    }

    /// <summary>The text of a one-based line without its line break, trimmed; empty past the end.</summary>
    public static string LineText(string text, int line)
    {
        var starts = LineStarts(text, line);
        if (line < 1 || line > starts.Count) return "";
        int start = starts[line - 1], end = text.IndexOf('\n', start);
        return text.AsSpan(start, (end < 0 ? text.Length : end) - start).Trim().ToString();
    }
}
