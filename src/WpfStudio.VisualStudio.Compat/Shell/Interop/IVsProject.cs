namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The files of a project.
/// </summary>
public interface IVsProject
{
    int IsDocumentInProject(string pszMkDocument, out int pfFound, VSDOCUMENTPRIORITY[] pdwPriority, out uint pitemid);

    int GetMkDocument(uint itemid, out string pbstrMkDocument);

    int OpenItem(uint itemid, ref Guid rguidLogicalView, IntPtr punkDocDataExisting, out IVsWindowFrame ppWindowFrame);

    int GetItemContext(uint itemid, out OLE.Interop.IServiceProvider ppSP);

    int GenerateUniqueItemName(uint itemidLoc, string pszExt, string pszSuggestedRoot, out string pbstrItemName);

    int AddItem(uint itemidLoc, VSADDITEMOPERATION dwAddItemOperation, string pszItemName, uint cFilesToOpen, string[] rgpszFilesToOpen, IntPtr hwndDlgOwner, VSADDRESULT[] pResult);
}
