using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// Opens files for extensions. Its members are those of <see cref="IVsUIShellOpenDocument"/> that work.
/// </summary>
internal sealed class OpenDocumentService
{
    private readonly IRunningDocuments _running;
    private readonly IOpenProjects _projects;

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="running">The open files.</param>
    /// <param name="projects">The projects they belong to.</param>
    public OpenDocumentService(IRunningDocuments running, IOpenProjects projects)
    {
        _running = running;
        _projects = projects;
        Interface = PartialObject.Of<IVsUIShellOpenDocument>(this);
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public IVsUIShellOpenDocument Interface { get; }

    public int OpenDocumentViaProject(string pszMkDocument, ref Guid rguidLogicalView, out Microsoft.VisualStudio.OLE.Interop.IServiceProvider? ppSP, out IVsUIHierarchy? ppHier, out uint pitemid, out IVsWindowFrame? ppWindowFrame)
    {
        ppSP = null;
        ppWindowFrame = _running.Open(pszMkDocument)?.Frame;
        (ppHier, pitemid) = _projects.PlaceOf(pszMkDocument);

        return ppWindowFrame is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    public int IsDocumentInAProject(string pszMkDocument, out IVsUIHierarchy? ppUIH, out uint pitemid, out Microsoft.VisualStudio.OLE.Interop.IServiceProvider? ppSP, out int pDocInProj)
    {
        ppSP = null;
        (ppUIH, pitemid) = _projects.PlaceOf(pszMkDocument);
        pDocInProj = ppUIH is null ? 0 : 1;

        return VSConstants.S_OK;
    }

    public int IsDocumentOpen(IVsUIHierarchy? pHierCaller, uint itemidCaller, string pszMkDocument, ref Guid rguidLogicalView, uint grfIDO, out IVsUIHierarchy? ppHierOpen, uint[]? pitemidOpen, out IVsWindowFrame? ppWindowFrame, out int pfOpen)
    {
        ppWindowFrame = _running.Find(pszMkDocument)?.Frame;
        pfOpen = ppWindowFrame is null ? 0 : 1;
        (ppHierOpen, var item) = _projects.PlaceOf(pszMkDocument);
        if (pitemidOpen is [_, ..])
        {
            pitemidOpen[0] = item;
        }

        return VSConstants.S_OK;
    }
}
