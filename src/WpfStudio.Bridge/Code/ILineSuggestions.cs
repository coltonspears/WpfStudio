namespace WpfStudio.Bridge.Code;

/// <summary>
/// The gray text that suggests how the line being typed goes on.
/// </summary>
public interface ILineSuggestions : IStudioFeature
{
    /// <summary>
    /// Asks WpfStudio's own Code Assist how a line of C# goes on.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>Null when it has no idea, or when the user has it turned off.</returns>
    Task<string?> SuggestAsync(LineBeingTyped line, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lets somebody else suggest lines too. WpfStudio asks each in turn and shows the first answer, before that of its own Code Assist.
    /// </summary>
    /// <param name="suggester">Who suggests.</param>
    /// <returns>Takes it away again when disposed.</returns>
    IDisposable Add(ILineSuggester suggester);
}
