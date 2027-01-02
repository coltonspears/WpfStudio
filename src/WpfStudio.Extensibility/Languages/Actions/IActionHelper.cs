namespace WpfStudio.Extensibility.Languages.Actions;

/// <summary>
/// Knows how the code at a place could be corrected or changed.
/// </summary>
public interface IActionHelper
{
    /// <summary>
    /// Whether there is anything to do, for the light bulb.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>What kind of thing is the most important, or null when there is nothing.</returns>
    Task<CodeActionKind?> ProbeAsync(CodePlace place, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds what can be done.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    Task<IReadOnlyList<CodeAction>> FindAsync(CodePlace place, CancellationToken cancellationToken = default);
}
