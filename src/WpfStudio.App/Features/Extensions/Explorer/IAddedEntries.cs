using System.Collections;
using System.ComponentModel;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// The rows that extensions add to Solution Explorer. They stay beside the tree's own, which every command for files works on.
/// </summary>
public interface IAddedEntries : INotifyPropertyChanged
{
    /// <summary>
    /// Changes when <see cref="RowsOf"/> has something else to say than before.
    /// </summary>
    int Generation { get; }

    /// <summary>
    /// What the tree shows below a node: the node's children, and the rows of extensions above and below them.
    /// </summary>
    /// <param name="node">The node.</param>
    IEnumerable RowsOf(ExplorerNode node);

    /// <summary>
    /// Fills in the rows below a node that has been opened.
    /// </summary>
    /// <param name="node">The node.</param>
    void Open(ExplorerNode node);

    /// <summary>
    /// Has extensions read again what their rows show, because the user reloads the solution.
    /// </summary>
    /// <param name="cancellationToken">Ends it early.</param>
    Task RefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Looks for rows, and ends a search that is still going on. From then on only what was found is shown.
    /// </summary>
    /// <param name="text">What to look for.</param>
    /// <returns>Whether there is something to show.</returns>
    Task<bool> SearchAsync(string text);

    /// <summary>
    /// Shows all rows again.
    /// </summary>
    void EndSearch();

    /// <summary>
    /// Whether the search found something below a project.
    /// </summary>
    /// <param name="projectPath">The project file. Null for the solution itself.</param>
    bool HasFoundIn(string? projectPath);
}
