namespace WpfStudio.Extensibility.Languages.Lenses;

/// <summary>
/// Says something above the declarations of a file.
/// </summary>
public interface ILensHelper
{
    /// <summary>
    /// Finds what there is to say.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="elements">Its declarations.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    Task<IReadOnlyList<ElementLens>> FindAsync(string path, IReadOnlyList<CodeElement> elements, CancellationToken cancellationToken = default);
}
