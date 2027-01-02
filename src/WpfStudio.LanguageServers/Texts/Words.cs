namespace WpfStudio.LanguageServers.Texts;

/// <summary>
/// Finds words in code.
/// </summary>
internal static class Words
{
    /// <summary>
    /// Where the word begins that ends at a place.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="end">The place.</param>
    /// <returns>The beginning. The place itself when no word ends there.</returns>
    public static int StartOf(string text, int end)
    {
        var start = end;
        while (start > 0 && IsPart(text[start - 1]))
        {
            start--;
        }

        return start;
    }

    /// <summary>
    /// Whether a word can begin with a character.
    /// </summary>
    /// <param name="character">The character.</param>
    public static bool IsStart(char character) => char.IsLetter(character) || character == '_';

    private static bool IsPart(char character) => char.IsLetterOrDigit(character) || character == '_';
}
