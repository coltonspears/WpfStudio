namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Opens documents.
/// </summary>
public interface IVsUIShellOpenDocument
{
    int OpenDocumentViaProject(string pszMkDocument, ref Guid rguidLogicalView, out OLE.Interop.IServiceProvider ppSP, out IVsUIHierarchy ppHier, out uint pitemid, out IVsWindowFrame ppWindowFrame);

    int IsDocumentInAProject(string pszMkDocument, out IVsUIHierarchy ppUIH, out uint pitemid, out OLE.Interop.IServiceProvider ppSP, out int pDocInProj);

    int IsDocumentOpen(IVsUIHierarchy pHierCaller, uint itemidCaller, string pszMkDocument, ref Guid rguidLogicalView, uint grfIDO, out IVsUIHierarchy ppHierOpen, uint[] pitemidOpen, out IVsWindowFrame ppWindowFrame, out int pfOpen);
}
