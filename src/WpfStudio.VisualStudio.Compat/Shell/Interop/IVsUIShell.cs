using Microsoft.VisualStudio.OLE.Interop;

namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The window: tool windows, message boxes and context menus.
/// </summary>
public interface IVsUIShell
{
    int GetToolWindowEnum(out IEnumWindowFrames ppenum);

    int GetDocumentWindowEnum(out IEnumWindowFrames ppenum);

    int FindToolWindow(uint grfFTW, ref Guid rguidPersistenceSlot, out IVsWindowFrame ppWindowFrame);

    int GetDialogOwnerHwnd(out IntPtr phwnd);

    int EnableModeless(int fEnable);

    int SetErrorInfo(int hr, string pszDescription, uint dwReserved, string pszHelpKeyword, string pszSource);

    int ReportErrorInfo(int hr);

    int GetErrorInfo(out string pbstrErrText);

    int ShowMessageBox(uint dwCompRole, ref Guid rclsidComp, string pszTitle, string pszText, string pszHelpFile, uint dwHelpContextID, OLEMSGBUTTON msgbtn, OLEMSGDEFBUTTON msgdefbtn, OLEMSGICON msgicon, int fSysAlert, out int pnResult);

    int ShowContextMenu(uint dwCompRole, ref Guid rclsidActive, int nMenuId, POINTS[] pos, IOleCommandTarget pCmdTrgtActive);

    int PostExecCommand(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, ref object pvaIn);

    int UpdateCommandUI(int fImmediateUpdate);

    int SetWaitCursor();

    int SaveDocDataToFile(VSSAVEFLAGS grfSave, object pPersistFile, string pszUntitledPath, out string pbstrDocumentNew, out int pfCanceled);

    int GetVSSysColor(VSSYSCOLOR dwSysColIndex, out uint pdwRGBval);

    int RefreshPropertyBrowser(int dispid);
}
