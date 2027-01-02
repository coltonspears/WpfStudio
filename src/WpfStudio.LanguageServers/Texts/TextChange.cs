namespace WpfStudio.LanguageServers.Texts;

/// <summary>
/// What changed between two texts.
/// </summary>
/// <param name="Start">Where the change begins.</param>
/// <param name="Length">How much of the earlier text went.</param>
/// <param name="Text">What came in its place.</param>
internal sealed record TextChange(int Start, int Length, string Text)
{
    /// <summary>
    /// Finds the shortest single change that turns one text into another.
    /// </summary>
    /// <param name="before">The earlier text.</param>
    /// <param name="after">The later text.</param>
    public static TextChange Between(string before, string after)
    {
        var start = before.AsSpan().CommonPrefixLength(after);
        while (start > 0 && (IsInside(before, start) || IsInside(after, start)))
        {
            start--;
        }

        var most = Math.Min(before.Length, after.Length) - start;
        var same = 0;
        while (same < most && before[^(same + 1)] == after[^(same + 1)])
        {
            same++;
        }

        while (same > 0 && (IsInside(before, before.Length - same) || IsInside(after, after.Length - same)))
        {
            same--;
        }

        return new TextChange(start, before.Length - same - start, after[start..^same]);
    }

    // A line break of two characters has no place in its middle, and neither has a character that takes two.
    private static bool IsInside(string text, int offset) =>
        offset > 0 && offset < text.Length && (text[offset - 1] == '\r' && text[offset] == '\n' || char.IsSurrogatePair(text[offset - 1], text[offset]));
}
