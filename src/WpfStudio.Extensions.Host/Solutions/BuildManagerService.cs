using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Building;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Builds as extensions ask for them. Its members are those of <see cref="IBuildManagerObject"/> that work.
/// </summary>
internal sealed class BuildManagerService : ObservableRecipient, IRecipient<BuildStartedMessage>, IRecipient<BuildEndedMessage>
{
    private readonly IIdeBuild _build;
    private readonly IIdeWorkspace _workspace;
    private readonly IIdeCommands _commands;
    private readonly IOpenProjects _projects;
    private readonly Registrations<IVsUpdateSolutionEvents> _listeners = new();

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="build">Builds.</param>
    /// <param name="workspace">The open solution.</param>
    /// <param name="commands">Starts programs.</param>
    /// <param name="projects">The objects of the projects.</param>
    /// <param name="messenger">Tells when builds start and end.</param>
    public BuildManagerService(IIdeBuild build, IIdeWorkspace workspace, IIdeCommands commands, IOpenProjects projects, IMessenger messenger)
        : base(messenger)
    {
        _build = build;
        _workspace = workspace;
        _commands = commands;
        _projects = projects;
        Interface = PartialObject.Of<IBuildManagerObject>(this);
        IsActive = true;
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public IBuildManagerObject Interface { get; }

    /// <inheritdoc/>
    public void Receive(BuildStartedMessage message)
    {
        var isCancelled = 0;
        foreach (var listener in _listeners.Items)
        {
            listener.UpdateSolution_Begin(ref isCancelled);
            listener.UpdateSolution_StartUpdate(ref isCancelled);
            foreach (var project in ProjectsOf(message.Project))
            {
                (listener as IVsUpdateSolutionEvents2)?.UpdateProjectCfg_Begin(project.Interface, pCfgProj: null, pCfgSln: null, FlagsOf(message.Action), ref isCancelled);
            }
        }

        if (isCancelled != 0)
        {
            _build.Cancel();
        }
    }

    /// <inheritdoc/>
    public void Receive(BuildEndedMessage message)
    {
        var hasSucceeded = message.Result == BuildResultKind.Succeeded ? 1 : 0;
        var isCancelled = message.Result == BuildResultKind.Cancelled ? 1 : 0;
        foreach (var listener in _listeners.Items)
        {
            if (isCancelled == 1)
            {
                listener.UpdateSolution_Cancel();
            }

            foreach (var project in ProjectsOf(message.Project))
            {
                (listener as IVsUpdateSolutionEvents2)?.UpdateProjectCfg_Done(project.Interface, pCfgProj: null, pCfgSln: null, FlagsOf(message.Action), hasSucceeded, isCancelled);
            }

            listener.UpdateSolution_Done(hasSucceeded, fModified: hasSucceeded, isCancelled);
        }
    }

    public int StartSimpleUpdateProjectConfiguration(IVsHierarchy pIVsHierarchyToBuild, IVsHierarchy pIVsHierarchyDependent, string pszDependentConfigurationCanonicalName, uint dwFlags, uint dwDefQueryResults, int fSuppressUI) =>
        _projects.Find(pIVsHierarchyToBuild) is { } project ? Start(dwFlags, project.Project.Path) : VSConstants.E_INVALIDARG;

    public int StartSimpleUpdateSolutionConfiguration(uint dwFlags, uint dwDefQueryResults, int fSuppressUI) => Start(dwFlags, project: null);

    public int AdviseUpdateSolutionEvents(IVsUpdateSolutionEvents pIVsUpdateSolutionEvents, out uint pdwCookie) => _listeners.Add(pIVsUpdateSolutionEvents, out pdwCookie);

    public int UnadviseUpdateSolutionEvents(uint dwCookie) => _listeners.Remove(dwCookie);

    public int CanCancelUpdateSolutionConfiguration(out int pfCanCancel) => QueryBuildManagerBusy(out pfCanCancel);

    public int CancelUpdateSolutionConfiguration()
    {
        _build.Cancel();

        return VSConstants.S_OK;
    }

    public int QueryBuildManagerBusy(out int pfBuildManagerBusy)
    {
        pfBuildManagerBusy = _build.IsBuilding ? 1 : 0;

        return VSConstants.S_OK;
    }

    public int get_StartupProject(out IVsHierarchy? ppHierarchy)
    {
        ppHierarchy = _workspace.StartupProject is { } path ? _projects.OwnerOf(path)?.Interface : null;

        return ppHierarchy is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    public int set_StartupProject(IVsHierarchy pHierarchy)
    {
        if (_projects.Find(pHierarchy) is not { } project)
        {
            return VSConstants.E_INVALIDARG;
        }

        _workspace.Start(project.Project.Path);

        return VSConstants.S_OK;
    }

    public int DebugLaunch(uint grfLaunch)
    {
        // The flag for a start without the debugger.
        const uint noDebug = 4;

        return _commands.RunAsync((grfLaunch & noDebug) != 0 ? "Debug.StartWithoutDebugging" : "Debug.Start", argument: null) is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    private static uint FlagsOf(BuildAction action) => (uint)(action switch
    {
        BuildAction.Clean   => VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_CLEAN,
        BuildAction.Rebuild => VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_BUILD | VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_FORCE_UPDATE,
        _                   => VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_BUILD
    });

    private static BuildAction ActionOf(VSSOLNBUILDUPDATEFLAGS flags)
    {
        if (flags.HasFlag(VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_FORCE_UPDATE))
        {
            return BuildAction.Rebuild;
        }

        return flags.HasFlag(VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_CLEAN) ? BuildAction.Clean : BuildAction.Build;
    }

    private IReadOnlyList<ProjectObject> ProjectsOf(string? project) => project is null ? _projects.All : _projects.OwnerOf(project) is { } one ? [one] : [];

    private int Start(uint flags, string? project)
    {
        if (_build.IsBuilding || _workspace.Solution is null)
        {
            return VSConstants.E_FAIL;
        }

        _ = _build.RunAsync(ActionOf((VSSOLNBUILDUPDATEFLAGS)flags), project);

        return VSConstants.S_OK;
    }
}
