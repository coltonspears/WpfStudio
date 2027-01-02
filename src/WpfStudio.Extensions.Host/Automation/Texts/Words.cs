namespace WpfStudio.Extensions.Host.Automation.Texts;

/// <summary>
/// Moves through a text by words.
/// </summary>
internal static class Words
{
    /// <summary>
    /// The place some words further on.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="from">The place to start from.</param>
    /// <param name="count">How many words.</param>
    /// <returns>The place.</returns>
    public static int Right(string text, int from, int count)
    {
        for (; count > 0 && from < text.Length; count--)
        {
            var kind = KindOf(text[from]);
            while (from < text.Length && KindOf(text[from]) == kind)
            {
                from++;
            }

            while (from < text.Length && text[from] is ' ' or '\t')
            {
                from++;
            }
        }

        return from;
    }

    /// <summary>
    /// The place some words back.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="from">The place to start from.</param>
    /// <param name="count">How many words.</param>
    /// <returns>The place.</returns>
    public static int Left(string text, int from, int count)
    {
        for (; count > 0 && from > 0; count--)
        {
            while (from > 0 && char.IsWhiteSpace(text[from - 1]))
            {
                from--;
            }

            var kind = from > 0 ? KindOf(text[from - 1]) : 0;
            while (from > 0 && KindOf(text[from - 1]) == kind)
            {
                from--;
            }
        }

        return from;
    }

    private static int KindOf(char character)
    {
        if (char.IsLetterOrDigit(character) || character == '_')
        {
            return 1;
        }

        return char.IsWhiteSpace(character) ? 0 : 2;
    }
}
