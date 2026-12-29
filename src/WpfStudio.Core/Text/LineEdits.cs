namespace WpfStudio.Core.Text;

/// <summary>What the editor's line commands make of the lines they are used on. Lines come and go without their breaks.</summary>
public static class LineEdits
{
    /// <summary>The lines in alphabetical order, without regard to case or indentation. Lines that compare equal keep their order.</summary>
    public static IReadOnlyList<string> Sort(IReadOnlyList<string> lines, bool descending = false)
    {
        var order = Comparer<string>.Create((left, right) =>
        {
            var compared = left.AsSpan().Trim().CompareTo(right.AsSpan().Trim(), StringComparison.OrdinalIgnoreCase);
            return compared != 0 ? compared : left.AsSpan().Trim().CompareTo(right.AsSpan().Trim(), StringComparison.Ordinal);
        });
        return descending ? [.. lines.OrderByDescending(line => line, order)] : [.. lines.OrderBy(line => line, order)];
    }

    /// <summary>The lines without those that repeat an earlier one. Blank lines stay.</summary>
    public static IReadOnlyList<string> RemoveDuplicates(IReadOnlyList<string> lines)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return [.. lines.Where(line => string.IsNullOrWhiteSpace(line) || seen.Add(line.Trim()))];
    }

    /// <summary>
    /// The lines as one, with a space where each break was. There is none beside brackets and before what follows a value, such as a
    /// comma or, in code, a member's dot. A line comment that goes on over the lines keeps its first marker only.
    /// </summary>
    /// <param name="commentMarker">What starts a line comment in this language, or null for text that is not code.</param>
    /// <returns>The line, and where in it the last break was.</returns>
    public static (string Text, int LastJoin) Join(IReadOnlyList<string> lines, string? commentMarker = null)
    {
        if (lines.Count == 0) return ("", 0);
        var text = lines[0].TrimEnd();
        var join = text.Length;
        var comment = commentMarker is not null && text.TrimStart().StartsWith(commentMarker, StringComparison.Ordinal);
        foreach (var line in lines.Skip(1))
        {
            var next = line.Trim();
            // A third slash is part of the marker; one after a space starts a path.
            if (comment && next.StartsWith(commentMarker!, StringComparison.Ordinal)) next = next[commentMarker!.Length..].TrimStart('/').TrimStart(' ', '\t');
            join = text.Length;
            if (next.Length == 0) continue;
            text += string.IsNullOrWhiteSpace(text) || !comment && Touch(text[^1], next[0], isCode: commentMarker is not null) ? next : " " + next;
        }
        return (text, join);
    }

    // Only in code is a dot between a value and its member. Elsewhere it ends a sentence.
    private static bool Touch(char before, char after, bool isCode) => before is '(' or '[' || after is ')' or ']' or ',' or ';' || isCode && (before == '.' || after == '.');
}
