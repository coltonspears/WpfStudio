namespace WpfStudio.Extensibility.Languages;

/// <summary>
/// Knows where the symbols of a language are declared and used.
/// </summary>
public interface INavigationHelper
{
    /// <summary>
    /// Finds where the symbol at a place is declared.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    Task<IReadOnlyList<CodeLocation>> FindDefinitionsAsync(CodePlace place, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds where the symbol at a place is used.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    Task<IReadOnlyList<CodeLocation>> FindUsesAsync(CodePlace place, CancellationToken cancellationToken = default);
}
