namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about open documents.
/// </summary>
public interface IVsRunningDocTableEvents
{
    int OnAfterFirstDocumentLock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining);

    int OnBeforeLastDocumentUnlock(uint docCookie, uint dwRDTLockType, uint dwReadLocksRemaining, uint dwEditLocksRemaining);

    int OnAfterSave(uint docCookie);

    int OnAfterAttributeChange(uint docCookie, uint grfAttribs);

    int OnBeforeDocumentWindowShow(uint docCookie, int fFirstShow, IVsWindowFrame pFrame);

    int OnAfterDocumentWindowHide(uint docCookie, IVsWindowFrame pFrame);
}
