namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// One selected item.
/// </summary>
public struct VSITEMSELECTION
{
    public IVsHierarchy pHier;
    public uint itemid;
}
