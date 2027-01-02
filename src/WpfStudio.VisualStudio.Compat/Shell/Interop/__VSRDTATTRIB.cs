namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// What changed about an open document.
/// </summary>
[Flags]
public enum __VSRDTATTRIB
{
    RDTA_Hierarchy = 1,
    RDTA_ItemID = 2,
    RDTA_MkDocument = 4,
    RDTA_DocDataIsDirty = 8,
    RDTA_DocDataIsNotDirty = 16,
    RDTA_NOTIFYDOCCHANGEDMASK = -65536,
    RDTA_DocDataReloaded = 0x10000,
    RDTA_AltHierarchyItemID = 0x20000
}
