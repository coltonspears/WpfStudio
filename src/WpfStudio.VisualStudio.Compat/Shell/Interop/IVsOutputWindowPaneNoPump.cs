namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A pane of the Output window that can be written to from any thread without waiting.
/// </summary>
public interface IVsOutputWindowPaneNoPump
{
    void OutputStringNoPump(string pszOutputString);
}
