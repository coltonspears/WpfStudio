namespace WpfStudio.Core.Text;

/// <summary>
/// Comparisons of a text before and after an edit. They run on every keystroke over the whole document, so they compare
/// blocks of characters at a time, as <see cref="MemoryExtensions.CommonPrefixLength{T}(ReadOnlySpan{T}, ReadOnlySpan{T})"/>
/// already does from the start, rather than one character at a time.
/// </summary>
public static class TextComparison
{
    // Long enough for the block comparison to use vector instructions, short enough that the last, differing block
    // compared one character at a time costs little.
    private const int Block = 128;

    /// <summary>How many characters <paramref name="first"/> and <paramref name="second"/> end with in common.</summary>
    public static int CommonSuffixLength(ReadOnlySpan<char> first, ReadOnlySpan<char> second)
    {
        int most = Math.Min(first.Length, second.Length), length = 0;
        while (most - length >= Block && first.Slice(first.Length - length - Block, Block).SequenceEqual(second.Slice(second.Length - length - Block, Block)))
            length += Block;
        while (length < most && first[first.Length - 1 - length] == second[second.Length - 1 - length]) length++;
        return length;
    }
}
