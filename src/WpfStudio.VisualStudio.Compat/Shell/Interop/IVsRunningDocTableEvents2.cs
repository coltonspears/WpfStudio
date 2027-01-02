namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about open documents, with the old and new name of each.
/// </summary>
public interface IVsRunningDocTableEvents2 : IVsRunningDocTableEvents
{
    new int OnAfterFirstDocumentLock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining);

    new int OnBeforeLastDocumentUnlock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining);

    new int OnAfterSave(uint docCookie);

    new int OnAfterAttributeChange(uint docCookie, uint grfAttribs);

    new int OnBeforeDocumentWindowShow(uint docCookie, int fFirstShow, IVsWindowFrame pFrame);

    new int OnAfterDocumentWindowHide(uint docCookie, IVsWindowFrame pFrame);

    int OnAfterAttributeChangeEx(uint docCookie, uint grfAttribs, IVsHierarchy pHierOld, uint itemidOld, string pszMkDocumentOld, IVsHierarchy pHierNew, uint itemidNew, string pszMkDocumentNew);
}
