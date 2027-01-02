namespace WpfStudio.Extensibility.Languages.Completion;

/// <summary>
/// Knows what could be typed at a place.
/// </summary>
public interface ICompletionHelper
{
    /// <summary>
    /// Whether the list opens by itself after a character.
    /// </summary>
    /// <param name="place">The place after the character.</param>
    /// <param name="typed">The character.</param>
    bool Begins(CodePlace place, char typed);

    /// <summary>
    /// Finds what could be typed.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="typed">The character that opens the list. Null when the user asks for it.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The entries, or null when there is nothing to offer.</returns>
    Task<CompletionOffer?> CompleteAsync(CodePlace place, char? typed, CancellationToken cancellationToken = default);
}
