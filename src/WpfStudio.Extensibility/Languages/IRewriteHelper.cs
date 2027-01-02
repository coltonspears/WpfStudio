using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensibility.Languages;

/// <summary>
/// Knows how to lay out code and how to rename symbols.
/// </summary>
public interface IRewriteHelper
{
    /// <summary>
    /// Lays out a file, or what is selected of it.
    /// </summary>
    /// <param name="place">The file and its selection.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>What to change. Null when it doesn't know how.</returns>
    Task<IReadOnlyList<DocumentEdit>?> FormatAsync(CodePlace place, CancellationToken cancellationToken = default);

    /// <summary>
    /// Renames the symbol at a place wherever it is used.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>What to change. Null when it doesn't know how.</returns>
    Task<IReadOnlyList<FileEdits>?> RenameAsync(CodePlace place, string name, CancellationToken cancellationToken = default);
}
