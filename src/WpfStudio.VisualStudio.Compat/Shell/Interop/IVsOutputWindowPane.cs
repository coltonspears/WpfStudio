namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// One pane of the Output window.
/// </summary>
public interface IVsOutputWindowPane
{
    int OutputString(string pszOutputString);

    int Activate();

    int Hide();

    int Clear();

    int FlushToTaskList();

    int OutputTaskItemString(string pszOutputString, VSTASKPRIORITY nPriority, VSTASKCATEGORY nCategory, string pszSubcategory, int nBitmap, string pszFilename, uint nLineNum, string pszTaskItemText);

    int OutputTaskItemStringEx(string pszOutputString, VSTASKPRIORITY nPriority, VSTASKCATEGORY nCategory, string pszSubcategory, int nBitmap, string pszFilename, uint nLineNum, string pszTaskItemText, string pszLookupKwd);

    int GetName(ref string pbstrPaneName);

    int SetName(string pszPaneName);

    int OutputStringThreadSafe(string pszOutputString);
}
