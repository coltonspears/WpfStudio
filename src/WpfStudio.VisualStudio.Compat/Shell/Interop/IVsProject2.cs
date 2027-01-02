namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The files of a project, and removing them.
/// </summary>
public interface IVsProject2 : IVsProject
{
    new int IsDocumentInProject(string pszMkDocument, out int pfFound, VSDOCUMENTPRIORITY[] pdwPriority, out uint pitemid);

    new int GetMkDocument(uint itemid, out string pbstrMkDocument);

    new int OpenItem(uint itemid, ref Guid rguidLogicalView, IntPtr punkDocDataExisting, out IVsWindowFrame ppWindowFrame);

    new int GetItemContext(uint itemid, out OLE.Interop.IServiceProvider ppSP);

    new int GenerateUniqueItemName(uint itemidLoc, string pszExt, string pszSuggestedRoot, out string pbstrItemName);

    new int AddItem(uint itemidLoc, VSADDITEMOPERATION dwAddItemOperation, string pszItemName, uint cFilesToOpen, string[] rgpszFilesToOpen, IntPtr hwndDlgOwner, VSADDRESULT[] pResult);

    int RemoveItem(uint dwReserved, uint itemid, out int pfResult);

    int ReopenItem(uint itemid, ref Guid rguidEditorType, string pszPhysicalView, ref Guid rguidLogicalView, IntPtr punkDocDataExisting, out IVsWindowFrame ppWindowFrame);
}
