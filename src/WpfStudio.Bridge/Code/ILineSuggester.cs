namespace WpfStudio.Bridge.Code;

/// <summary>
/// Suggests how the line being typed goes on.
/// </summary>
public interface ILineSuggester
{
    /// <summary>
    /// Whether it has ideas for files like this. Called on the UI thread for each character, so it has to answer at once.
    /// </summary>
    /// <param name="path">The file.</param>
    bool Knows(string path);

    /// <summary>
    /// Finds how the line goes on. Called on the UI thread after a short rest in typing.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="cancellationToken">The user types on, so the answer isn't needed any more.</param>
    /// <returns>The text to add at the caret. Null for no idea.</returns>
    Task<string?> SuggestAsync(LineBeingTyped line, CancellationToken cancellationToken = default);
}
