using Microsoft.VisualStudio.Shell.TableControl;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensibility.Ide.Problems;

namespace WpfStudio.Extensions.Host.Tables;

/// <summary>
/// The rows of the Problems pane, for extensions that read them.
/// </summary>
/// <param name="problems">The pane.</param>
/// <param name="manager">The table with the sources.</param>
internal sealed class ErrorTable(IIdeProblems problems, ITableManager manager)
{
    /// <summary>
    /// The rows.
    /// </summary>
    public IEnumerable<ITableEntryHandle> Entries => [.. problems.All.Select(problem => new ProblemEntry(problems, problem))];

    /// <summary>
    /// The selected rows, which WpfStudio doesn't tell.
    /// </summary>
    public IEnumerable<ITableEntryHandle> SelectedEntries => [];

    /// <summary>
    /// The selected row, which WpfStudio doesn't tell.
    /// </summary>
    public ITableEntryHandle? SelectedEntry => null;

    /// <summary>
    /// The first row.
    /// </summary>
    public ITableEntryHandle? SelectedOrFirstEntry => Entries.FirstOrDefault();

    /// <summary>
    /// The table with the sources.
    /// </summary>
    public ITableManager Manager => manager;

    /// <summary>
    /// Shows what sources have now, which happens by itself.
    /// </summary>
    public void RefreshUI()
    {
    }

    /// <summary>
    /// Adds a source.
    /// </summary>
    /// <param name="source">The source.</param>
    public void SubscribeToDataSource(ITableDataSource source) => manager.AddSource(source);

    /// <summary>
    /// Removes a source.
    /// </summary>
    /// <param name="source">The source.</param>
    public void UnsubscribeFromDataSource(ITableDataSource source) => manager.RemoveSource(source);

    /// <summary>
    /// Does nothing, because the pane outlives whoever asked for it.
    /// </summary>
    public void Dispose()
    {
    }
}
