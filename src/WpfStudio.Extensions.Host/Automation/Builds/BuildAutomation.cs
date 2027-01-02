using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using EnvDTE80;
using WpfStudio.Extensibility.Ide.Building;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Automation.Builds;

/// <summary>
/// Builds in the automation model. Its members are those of <see cref="SolutionBuild2"/> that work.
/// </summary>
internal sealed class BuildAutomation : ObservableRecipient, IRecipient<BuildEndedMessage>
{
    private readonly IAutomation _automation;
    private BuildResultKind? _last;

    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="messenger">Tells how builds end.</param>
    public BuildAutomation(IAutomation automation, IMessenger messenger)
        : base(messenger)
    {
        _automation = automation;
        Interface = PartialObject.Of<SolutionBuild2>(this);
        IsActive = true;
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public SolutionBuild2 Interface { get; }

    public DTE DTE => _automation.Dte;

    public Solution Parent => DTE.Solution;

    public SolutionConfiguration ActiveConfiguration =>
        PartialObject.Of<SolutionConfiguration2>(new SolutionConfigurationAutomation(_automation, _automation.Ide.Workspace.Configuration));

    public vsBuildState BuildState
    {
        get
        {
            if (_automation.Ide.Build.IsBuilding)
            {
                return vsBuildState.vsBuildStateInProgress;
            }

            return _last is null ? vsBuildState.vsBuildStateNotStarted : vsBuildState.vsBuildStateDone;
        }
    }

    /// <summary>
    /// How many projects failed. WpfStudio knows only whether the build as a whole did.
    /// </summary>
    public int LastBuildInfo => _last is null or BuildResultKind.Succeeded ? 0 : 1;

    public object? StartupProjects
    {
        get => _automation.Ide.Workspace.StartupProject is { } path && _automation.Projects.OwnerOf(path) is { } project ? new object[] { project.UniqueName } : null;
        set
        {
            var name = value is object[] { Length: > 0 } names ? names[0] : value;
            if (name is string wanted && FindProject(wanted) is { } project)
            {
                _automation.Ide.Workspace.Start(project.Project.Path);
            }
        }
    }

    /// <inheritdoc/>
    public void Receive(BuildEndedMessage message) => _last = message.Result;

    public void Build(bool WaitForBuildToFinish = false) => Run(BuildAction.Build, project: null, WaitForBuildToFinish);

    public void Clean(bool WaitForCleanToFinish = false) => Run(BuildAction.Clean, project: null, WaitForCleanToFinish);

    public void BuildProject(string SolutionConfiguration, string ProjectUniqueName, bool WaitForBuildToFinish = false)
    {
        var project = FindProject(ProjectUniqueName) ?? throw new ArgumentException($"The solution has no project \"{ProjectUniqueName}\".", nameof(ProjectUniqueName));
        Run(BuildAction.Build, project.Project.Path, WaitForBuildToFinish);
    }

    public void Debug() => _automation.Commands.RunByName("Debug.Start", argument: null);

    public void Run() => _automation.Commands.RunByName("Debug.StartWithoutDebugging", argument: null);

    private ProjectObject? FindProject(string name) => _automation.Projects.All.FirstOrDefault(project =>
        project.UniqueName.Equals(name, StringComparison.OrdinalIgnoreCase) || project.Project.Path.Equals(name, StringComparison.OrdinalIgnoreCase));

    private void Run(BuildAction action, string? project, bool isWaitedFor)
    {
        if (isWaitedFor)
        {
            UiWait.For(() => _automation.Ide.Build.RunAsync(action, project));

            return;
        }

        _ = _automation.Ide.Build.RunAsync(action, project);
    }
}
