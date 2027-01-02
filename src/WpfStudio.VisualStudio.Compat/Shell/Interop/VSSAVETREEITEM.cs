namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// An item to save.
/// </summary>
public struct VSSAVETREEITEM
{
    public uint grfSave;
    public uint docCookie;
    public uint itemid;
    public IVsHierarchy pHier;
}
