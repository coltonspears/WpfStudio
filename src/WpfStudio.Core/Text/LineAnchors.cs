namespace WpfStudio.Core.Text;

/// <summary>A bookmark as kept per workspace: the file, its line (one-based) and an optional label.</summary>
public sealed record BookmarkItem(string Path, int Line, string Label = "");

/// <summary>
/// Keeps line numbers on their lines through an edit, as bookmarks need: text inserted or removed above a line moves it,
/// an edit within or below it does not, and a line whose text was removed goes to the line that took its place.
/// </summary>
public static class LineAnchors
{
    /// <summary>
    /// Where each of <paramref name="lines"/> of <paramref name="before"/> is in <paramref name="after"/>. The texts' common
    /// start and common end, in whole lines, are taken as unchanged; the lines between them are matched line by line, so an
    /// update that makes several separate edits at once (a replace across a file) leaves the unchanged lines between the
    /// edits where they are. A line whose text changed or went stays after the last unchanged line above it. Lines are
    /// one-based; the result is in the same order as the input.
    /// </summary>
    public static int[] Follow(string before, string after, IReadOnlyList<int> lines)
    {
        var result = lines.ToArray();
        if (lines.Count == 0 || ReferenceEquals(before, after) || before == after) return result;
        int prefix = before.AsSpan().CommonPrefixLength(after);
        int most = Math.Min(before.Length, after.Length) - prefix;
        int suffix = Math.Min(most, TextComparison.CommonSuffixLength(before.AsSpan(prefix), after.AsSpan(prefix)));
        int removedEnd = before.Length - suffix;
        int shift = after.AsSpan(prefix, after.Length - suffix - prefix).Count('\n') - before.AsSpan(prefix, removedEnd - prefix).Count('\n');
        if (shift == 0 && !before.AsSpan(prefix, removedEnd - prefix).Contains('\n')) return result;
        // Widen the unchanged start and end to whole lines, so that what lies between is whole lines in both texts.
        while (prefix > 0 && before[prefix - 1] != '\n') prefix--;
        while (suffix > 0 && !(IsLineStart(before, before.Length - suffix) && IsLineStart(after, after.Length - suffix))) suffix--;
        int beforeEnd = before.Length - suffix, afterEnd = after.Length - suffix;
        var removed = MiddleLines(before, prefix, beforeEnd);
        var added = MiddleLines(after, prefix, afterEnd);
        int firstLine = before.AsSpan(0, prefix).Count('\n') + 1;
        var placed = Match(removed, added);
        shift = added.Length - removed.Length;
        int lastLine = after.AsSpan().Count('\n') + 1;
        var starts = LineStarts(before, lines.Max());
        for (int index = 0; index < result.Length; index++)
        {
            int line = result[index];
            if (line < 1 || line > starts.Count) continue;
            int start = starts[line - 1];
            // A line above the edits keeps its number and one below them moves with the text; one between them goes
            // where it was matched to.
            if (start < prefix) continue;
            result[index] = start >= beforeEnd ? line + shift : Math.Min(firstLine + placed[line - firstLine], lastLine);
        }
        return result;
    }

    private static bool IsLineStart(string text, int offset) => offset == 0 || text[offset - 1] == '\n';

    // The lines that start within [start, end), which begins at a line start.
    private static string[] MiddleLines(string text, int start, int end)
    {
        if (end <= start) return [];
        var lines = text[start..end].Split('\n');
        return text[end - 1] == '\n' ? lines[..^1] : lines;
    }

    /// <summary>
    /// For each line of <paramref name="removed"/>, its index in <paramref name="added"/>: the line it equals in a longest
    /// common run of lines, or else the line after the last matched one above it (the first, with none above), which is
    /// <c>added.Length</c>, the line after the changed ones, when nothing follows.
    /// </summary>
    private static int[] Match(string[] removed, string[] added)
    {
        var placed = new int[removed.Length];
        // Too many lines to match cheaply: every changed line goes to where the change begins, as for one removal.
        if ((long)removed.Length * added.Length > 1 << 20) return placed;
        var common = new int[removed.Length + 1, added.Length + 1];
        for (int i = removed.Length - 1; i >= 0; i--)
        for (int j = added.Length - 1; j >= 0; j--)
            common[i, j] = removed[i] == added[j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
        int next = 0;
        for (int i = 0, j = 0; i < removed.Length;)
        {
            if (j < added.Length && removed[i] == added[j] && common[i, j] == common[i + 1, j + 1] + 1)
            {
                placed[i++] = j;
                next = ++j;
            }
            else if (j < added.Length && common[i, j + 1] >= common[i + 1, j]) j++;
            else placed[i++] = next;
        }
        return placed;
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
        // Bookmarks ask for their line's text after every keystroke in their file, so the lines before it are counted, not
        // listed, and a block of text with fewer line breaks than are still to pass is counted at once and skipped.
        if (line < 1) return "";
        int start = 0, remaining = line - 1;
        while (remaining > 0)
        {
            var block = text.AsSpan(start, Math.Min(4096, text.Length - start));
            if (block.IsEmpty) return "";
            int breaks = block.Count('\n');
            if (breaks < remaining)
            {
                remaining -= breaks;
                start += block.Length;
                continue;
            }
            // The line starts in this block: step to it one break at a time.
            int within = 0;
            for (; remaining > 0; remaining--) within += block[within..].IndexOf('\n') + 1;
            start += within;
        }
        int lineEnd = text.IndexOf('\n', start);
        return text.AsSpan(start, (lineEnd < 0 ? text.Length : lineEnd) - start).Trim().ToString();
    }
}
