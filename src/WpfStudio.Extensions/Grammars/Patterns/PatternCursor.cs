namespace WpfStudio.Extensions.Grammars.Patterns;

/// <summary>
/// A place in the text of a pattern.
/// </summary>
/// <param name="text">The pattern.</param>
internal sealed class PatternCursor(string text)
{
    /// <summary>
    /// The pattern.
    /// </summary>
    public string Text { get; } = text;

    /// <summary>
    /// The place.
    /// </summary>
    public int At { get; set; }

    /// <summary>
    /// Whether nothing follows.
    /// </summary>
    public bool IsAtEnd => At >= Text.Length;

    /// <summary>
    /// The character at the place, or '\0' at the end.
    /// </summary>
    public char Current => IsAtEnd ? '\0' : Text[At];

    /// <summary>
    /// Whether some text follows.
    /// </summary>
    /// <param name="text">The text.</param>
    public bool Is(string text) => Text.AsSpan(At).StartsWith(text, StringComparison.Ordinal);

    /// <summary>
    /// Reads one character.
    /// </summary>
    public char Take() => IsAtEnd ? throw new FormatException($"The pattern ends too early: {Text}") : Text[At++];

    /// <summary>
    /// Steps over some text if it follows.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether it followed.</returns>
    public bool TryTake(string text)
    {
        if (!Is(text))
        {
            return false;
        }

        At += text.Length;

        return true;
    }

    /// <summary>
    /// Reads everything before a character, and steps over the character.
    /// </summary>
    /// <param name="end">The character.</param>
    public string TakeUntil(char end)
    {
        var stop = Text.IndexOf(end, At);
        if (stop < 0)
        {
            throw new FormatException($"'{end}' is missing in {Text}");
        }

        var taken = Text[At..stop];
        At = stop + 1;

        return taken;
    }
}
