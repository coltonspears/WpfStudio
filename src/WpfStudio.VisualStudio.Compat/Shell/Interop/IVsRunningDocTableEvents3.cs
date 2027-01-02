namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about open documents, right before each is saved too.
/// </summary>
public interface IVsRunningDocTableEvents3 : IVsRunningDocTableEvents2
{
    new int OnAfterFirstDocumentLock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining);

    new int OnBeforeLastDocumentUnlock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining);

    new int OnAfterSave(uint docCookie);

    new int OnAfterAttributeChange(uint docCookie, uint grfAttribs);

    new int OnBeforeDocumentWindowShow(uint docCookie, int fFirstShow, IVsWindowFrame pFrame);

    new int OnAfterDocumentWindowHide(uint docCookie, IVsWindowFrame pFrame);

    new int OnAfterAttributeChangeEx(uint docCookie, uint grfAttribs, IVsHierarchy pHierOld, uint itemidOld, string pszMkDocumentOld, IVsHierarchy pHierNew, uint itemidNew, string pszMkDocumentNew);

    int OnBeforeSave(uint docCookie);
}
