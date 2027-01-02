namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More about the open documents, by their cookies.
/// </summary>
public interface IVsRunningDocumentTable4
{
    uint GetRelatedSaveTreeItems(uint cookie, uint grfSave, uint celt, VSSAVETREEITEM[] rgSaveTreeItems);

    bool IsCookieValid(uint cookie);

    bool IsMonikerValid(string moniker);

    string GetDocumentMoniker(uint cookie);

    uint GetDocumentCookie(string moniker);

    uint GetDocumentFlags(uint cookie);

    object GetDocumentData(uint cookie);

    void GetDocumentHierarchyItem(uint cookie, out IVsHierarchy hierarchy, out uint itemID);

    Guid GetDocumentProjectGuid(uint cookie);

    uint GetDocumentReadLockCount(uint cookie);

    uint GetDocumentEditLockCount(uint cookie);
}
