using System.ComponentModel;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell.TableControl;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensibility.Ide.Problems;

namespace WpfStudio.Extensions.Host.Tables;

/// <summary>
/// The Problems pane, as the Error List that extensions know.
/// </summary>
/// <param name="problems">The pane.</param>
/// <param name="tables">The tables.</param>
internal sealed class ErrorList(IIdeProblems problems, ITableManagerProvider tables) : IVsErrorList, IErrorList
{
    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged
    {
        // Nothing here ever changes.
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public bool AreBuildErrorSourceEntriesShown => true;

    /// <inheritdoc/>
    public bool AreErrorsShown => true;

    /// <inheritdoc/>
    public bool AreMessagesShown => true;

    /// <inheritdoc/>
    public bool AreOtherErrorSourceEntriesShown => true;

    /// <inheritdoc/>
    public bool AreWarningsShown => true;

    /// <inheritdoc/>
    public IWpfTableControl TableControl { get; } = PartialObject.Of<IWpfTableControl>(new ErrorTable(problems, tables.GetTableManager(StandardTables.ErrorsTable)));

    /// <inheritdoc/>
    public int BringToFront()
    {
        problems.Show();

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int ForceShowErrors() => BringToFront();
}
