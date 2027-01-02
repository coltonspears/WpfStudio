namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Which documents are open.
/// </summary>
public interface IVsRunningDocumentTable
{
    int RegisterAndLockDocument(uint grfRDTLockType, string pszMkDocument, IVsHierarchy pHier, uint itemid, IntPtr punkDocData, out uint pdwCookie);

    int LockDocument(uint grfRDTLockType, uint dwCookie);

    int UnlockDocument(uint grfRDTLockType, uint dwCookie);

    int FindAndLockDocument(uint dwRDTLockType, string pszMkDocument, out IVsHierarchy ppHier, out uint pitemid, out IntPtr ppunkDocData, out uint pdwCookie);

    int GetDocumentInfo(uint docCookie, out uint pgrfRDTFlags, out uint pdwReadLocks, out uint pdwEditLocks, out string pbstrMkDocument, out IVsHierarchy ppHier, out uint pitemid, out IntPtr ppunkDocData);

    int AdviseRunningDocTableEvents(IVsRunningDocTableEvents pSink, out uint pdwCookie);

    int UnadviseRunningDocTableEvents(uint dwCookie);

    int GetRunningDocumentsEnum(out IEnumRunningDocuments ppenum);

    int SaveDocuments(uint grfSaveOpts, IVsHierarchy pHier, uint itemid, uint docCookie);
}
