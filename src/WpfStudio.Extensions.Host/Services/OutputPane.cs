using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// One named output of the Output pane.
/// </summary>
/// <param name="output">WpfStudio's Output pane.</param>
/// <param name="id">The output's id.</param>
/// <param name="name">The output's name.</param>
internal sealed class OutputPane(IIdeOutput output, Guid id, string name) : IVsOutputWindowPane, IVsOutputWindowPaneNoPump
{
    /// <summary>
    /// The output's id.
    /// </summary>
    public Guid Id { get; } = id;

    /// <summary>
    /// The output's name.
    /// </summary>
    public string Name { get; private set; } = name;

    /// <inheritdoc/>
    public int OutputString(string pszOutputString)
    {
        output.Write(Name, pszOutputString ?? "");

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int OutputStringThreadSafe(string pszOutputString) => OutputString(pszOutputString);

    /// <inheritdoc/>
    public void OutputStringNoPump(string pszOutputString) => OutputString(pszOutputString);

    /// <inheritdoc/>
    public int Activate()
    {
        output.Show(Name);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int Hide() => VSConstants.S_OK;

    /// <inheritdoc/>
    public int Clear()
    {
        output.Clear(Name);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int FlushToTaskList() => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OutputTaskItemString(string pszOutputString, VSTASKPRIORITY nPriority, VSTASKCATEGORY nCategory, string pszSubcategory, int nBitmap, string pszFilename, uint nLineNum, string pszTaskItemText) =>
        OutputString(pszOutputString);

    /// <inheritdoc/>
    public int OutputTaskItemStringEx(string pszOutputString, VSTASKPRIORITY nPriority, VSTASKCATEGORY nCategory, string pszSubcategory, int nBitmap, string pszFilename, uint nLineNum, string pszTaskItemText, string pszLookupKwd) =>
        OutputString(pszOutputString);

    /// <inheritdoc/>
    public int GetName(ref string pbstrPaneName)
    {
        pbstrPaneName = Name;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetName(string pszPaneName)
    {
        Name = pszPaneName;

        return VSConstants.S_OK;
    }
}
