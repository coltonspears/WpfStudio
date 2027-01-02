using System.IO;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// The open solution as extensions see it. Its members are those of <see cref="ISolutionObject"/> that work.
/// </summary>
internal sealed class SolutionService
{
    private readonly IIdeWorkspace _workspace;
    private readonly IOpenProjects _projects;
    private readonly Registrations<IVsHierarchyEvents> _listeners = new();

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="workspace">The open solution.</param>
    /// <param name="projects">The objects of its projects.</param>
    public SolutionService(IIdeWorkspace workspace, IOpenProjects projects)
    {
        _workspace = workspace;
        _projects = projects;
        Interface = PartialObject.Of<ISolutionObject>(this);
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public ISolutionObject Interface { get; }

    public int GetProjectEnum(uint grfEnumFlags, ref Guid rguidEnumOnlyThisType, out IEnumHierarchies ppenum)
    {
        var flags = (__VSENUMPROJFLAGS)grfEnumFlags;
        var kind = rguidEnumOnlyThisType;
        var loaded = flags.HasFlag(__VSENUMPROJFLAGS.EPF_LOADEDINSOLUTION) ? _projects.All : [];
        ppenum = new HierarchyEnumerator(
        [
            .. loaded
                .Where(project => !flags.HasFlag(__VSENUMPROJFLAGS.EPF_MATCHTYPE) || ProjectKinds.Of(project.Project.Path, project.Project.IsSdkStyle) == kind)
                .Select(project => project.Interface)
        ]);

        return VSConstants.S_OK;
    }

    public int OpenSolutionFile(uint grfOpenOpts, string pszFilename)
    {
        UiWait.For(() => _workspace.OpenAsync(pszFilename));

        return _workspace.Solution is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    public int CloseSolutionElement(uint grfCloseOpts, IVsHierarchy? pHier, uint docCookie)
    {
        if (_projects.Find(pHier) is not null || docCookie != VSConstants.VSCOOKIE_NIL)
        {
            return VSConstants.E_NOTIMPL;
        }

        UiWait.For(_workspace.CloseAsync);

        return VSConstants.S_OK;
    }

    public int GetSolutionInfo(out string? pbstrSolutionDirectory, out string? pbstrSolutionFile, out string? pbstrUserOptsFile)
    {
        pbstrSolutionDirectory = _workspace.Solution is { } solution ? solution.Folder + Path.DirectorySeparatorChar : null;
        pbstrSolutionFile = _workspace.Solution?.Path;
        pbstrUserOptsFile = null;

        return _workspace.Solution is null ? VSConstants.S_FALSE : VSConstants.S_OK;
    }

    public int AdviseSolutionEvents(IVsSolutionEvents pSink, out uint pdwCookie) => _projects.Notifier.Add(pSink, out pdwCookie);

    public int UnadviseSolutionEvents(uint dwCookie) => _projects.Notifier.Remove(dwCookie);

    public int GetProjectOfUniqueName(string pszUniqueName, out IVsHierarchy? ppHierarchy) =>
        Give(project => project.UniqueName.Equals(pszUniqueName, StringComparison.OrdinalIgnoreCase) || project.Project.Path.Equals(pszUniqueName, StringComparison.OrdinalIgnoreCase), out ppHierarchy);

    public int GetUniqueNameOfProject(IVsHierarchy pHierarchy, out string? pbstrUniqueName)
    {
        pbstrUniqueName = _projects.Find(pHierarchy)?.UniqueName;

        return pbstrUniqueName is null ? VSConstants.E_INVALIDARG : VSConstants.S_OK;
    }

    public int GetProjectOfGuid(ref Guid rguidProjectID, out IVsHierarchy? ppHierarchy)
    {
        var id = rguidProjectID;

        return Give(project => project.Id == id, out ppHierarchy);
    }

    public int GetGuidOfProject(IVsHierarchy pHierarchy, out Guid pguidProjectID)
    {
        pguidProjectID = _projects.Find(pHierarchy)?.Id ?? Guid.Empty;

        return pguidProjectID == Guid.Empty ? VSConstants.E_INVALIDARG : VSConstants.S_OK;
    }

    // The long form of a reference to a project: its id, its place, and its name.
    public int GetProjrefOfProject(IVsHierarchy pHierarchy, out string? pbstrProjref)
    {
        pbstrProjref = _projects.Find(pHierarchy) is { } project ? $"{project.Id:B}|{project.UniqueName}|{project.Project.Path}" : null;

        return pbstrProjref is null ? VSConstants.E_INVALIDARG : VSConstants.S_OK;
    }

    public int GetProjectOfProjref(string pszProjref, out IVsHierarchy? ppHierarchy, out string pbstrUpdatedProjref, VSUPDATEPROJREFREASON[]? puprUpdateReason)
    {
        pbstrUpdatedProjref = pszProjref;
        if (puprUpdateReason is [_, ..])
        {
            puprUpdateReason[0] = VSUPDATEPROJREFREASON.UPR_NoUpdate;
        }

        var id = Guid.TryParse(pszProjref.Split('|')[0], out var parsed) ? parsed : Guid.Empty;

        return Give(project => project.Id == id, out ppHierarchy);
    }

    public int GetProperty(int propid, out object? pvar)
    {
        var solution = _workspace.Solution;
        pvar = propid switch
        {
            (int)__VSPROPID.VSPROPID_IsSolutionOpen           => solution is not null,
            (int)__VSPROPID.VSPROPID_IsSolutionOpening        => false,
            (int)__VSPROPID.VSPROPID_IsSolutionDirty          => false,
            (int)__VSPROPID.VSPROPID_ProjectCount             => _projects.All.Count,
            (int)__VSPROPID.VSPROPID_SolutionFileName         => solution?.Path ?? "",
            (int)__VSPROPID.VSPROPID_SolutionBaseName         => solution?.Name ?? "",
            (int)__VSPROPID.VSPROPID_SolutionDirectory        => solution is null ? "" : solution.Folder + Path.DirectorySeparatorChar,
            (int)__VSPROPID4.VSPROPID_IsSolutionFullyLoaded   => solution is not null,
            (int)__VSPROPID4.VSPROPID_SolutionExplorerCaption => solution?.Name ?? "",
            _                                                 => null
        };

        return pvar is null ? VSConstants.E_NOTIMPL : VSConstants.S_OK;
    }

    public int SaveSolutionElement(uint grfSaveOpts, IVsHierarchy? pHier, uint docCookie) => VSConstants.S_OK;

    public int EnsureSolutionIsLoaded(uint grfFlags) => VSConstants.S_OK;

    public int EnsureProjectIsLoaded(ref Guid guidProject, uint grfFlags) => VSConstants.S_OK;

    public int ReloadProject(ref Guid guidProjectID)
    {
        _workspace.Refresh();

        return VSConstants.S_OK;
    }

    // From here on the solution is the top of the tree, with a project in each of its places.
    public int GetProperty(uint itemid, int propid, out object? pvar)
    {
        var index = (int)itemid - 1;
        pvar = itemid == VSConstants.VSITEMID_ROOT ? ValueOfTop(propid) : index >= 0 && index < _projects.All.Count ? ValueOfPlace(index, propid) : null;

        return pvar is null ? VSConstants.E_NOTIMPL : VSConstants.S_OK;
    }

    public int GetCanonicalName(uint itemid, out string? pbstrName)
    {
        pbstrName = itemid == VSConstants.VSITEMID_ROOT ? _workspace.Solution?.Path : _projects.All.ElementAtOrDefault((int)itemid - 1)?.Project.Path;

        return pbstrName is null ? VSConstants.E_INVALIDARG : VSConstants.S_OK;
    }

    public int GetNestedHierarchy(uint itemid, ref Guid iidHierarchyNested, out nint ppHierarchyNested, out uint pitemidNested)
    {
        var project = itemid == VSConstants.VSITEMID_ROOT ? null : _projects.All.ElementAtOrDefault((int)itemid - 1);
        ppHierarchyNested = project is null ? 0 : Marshal.GetIUnknownForObject(project.Interface);
        pitemidNested = project is null ? VSConstants.VSITEMID_NIL : VSConstants.VSITEMID_ROOT;

        return project is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    public int AdviseHierarchyEvents(IVsHierarchyEvents pEventSink, out uint pdwCookie) => _listeners.Add(pEventSink, out pdwCookie);

    public int UnadviseHierarchyEvents(uint dwCookie) => _listeners.Remove(dwCookie);

    private static object Number(uint id) => unchecked((int)id);

    private int Give(Predicate<ProjectObject> isWanted, out IVsHierarchy? hierarchy)
    {
        hierarchy = _projects.All.FirstOrDefault(project => isWanted(project))?.Interface;

        return hierarchy is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    private object? ValueOfTop(int property) => (__VSHPROPID)property switch
    {
        __VSHPROPID.VSHPROPID_Parent or __VSHPROPID.VSHPROPID_NextSibling or __VSHPROPID.VSHPROPID_NextVisibleSibling => Number(VSConstants.VSITEMID_NIL),
        __VSHPROPID.VSHPROPID_FirstChild or __VSHPROPID.VSHPROPID_FirstVisibleChild                                   => Number(_projects.All.Count > 0 ? 1 : VSConstants.VSITEMID_NIL),
        __VSHPROPID.VSHPROPID_Root                                                                                    => Number(VSConstants.VSITEMID_ROOT),
        __VSHPROPID.VSHPROPID_Name or __VSHPROPID.VSHPROPID_Caption                                                   => _workspace.Solution?.Name,
        __VSHPROPID.VSHPROPID_ProjectDir                                                                              => _workspace.Solution?.Folder,
        __VSHPROPID.VSHPROPID_Expandable                                                                              => _projects.All.Count > 0,
        _                                                                                                             => null
    };

    private object? ValueOfPlace(int index, int property) => (__VSHPROPID)property switch
    {
        __VSHPROPID.VSHPROPID_Parent                                                  => Number(VSConstants.VSITEMID_ROOT),
        __VSHPROPID.VSHPROPID_FirstChild or __VSHPROPID.VSHPROPID_FirstVisibleChild   => Number(VSConstants.VSITEMID_NIL),
        __VSHPROPID.VSHPROPID_NextSibling or __VSHPROPID.VSHPROPID_NextVisibleSibling => Number(index + 1 < _projects.All.Count ? (uint)index + 2 : VSConstants.VSITEMID_NIL),
        __VSHPROPID.VSHPROPID_Name or __VSHPROPID.VSHPROPID_Caption                   => _projects.All[index].Project.Name,
        _                                                                             => null
    };
}
