namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Several selected items.
/// </summary>
public interface IVsMultiItemSelect
{
    int GetSelectionInfo(out uint pcItems, out int pfSingleHierarchy);

    int GetSelectedItems(uint grfGSI, uint cItems, VSITEMSELECTION[] rgItemSel);
}
