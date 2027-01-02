using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using WpfStudio.Extensibility.Ide.Building;

namespace WpfStudio.Extensions.Host.Automation.Happenings;

/// <summary>
/// Raises the events of builds.
/// </summary>
internal sealed class BuildHappenings : ObservableRecipient, BuildEvents, IRecipient<BuildStartedMessage>, IRecipient<BuildEndedMessage>
{
    private readonly IAutomation _automation;

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="messenger">Tells of builds.</param>
    public BuildHappenings(IAutomation automation, IMessenger messenger)
        : base(messenger)
    {
        _automation = automation;
        IsActive = true;
    }

    /// <inheritdoc/>
    public event _dispBuildEvents_OnBuildBeginEventHandler? OnBuildBegin;

    /// <inheritdoc/>
    public event _dispBuildEvents_OnBuildDoneEventHandler? OnBuildDone;

    /// <inheritdoc/>
    public event _dispBuildEvents_OnBuildProjConfigBeginEventHandler? OnBuildProjConfigBegin;

    /// <inheritdoc/>
    public event _dispBuildEvents_OnBuildProjConfigDoneEventHandler? OnBuildProjConfigDone;

    private string Configuration => _automation.Ide.Workspace.Configuration;

    /// <inheritdoc/>
    public void Receive(BuildStartedMessage message)
    {
        OnBuildBegin?.Invoke(ScopeOf(message.Project), ActionOf(message.Action));
        foreach (var project in NamesOf(message.Project))
        {
            OnBuildProjConfigBegin?.Invoke(project, Configuration, "Any CPU", $"{Configuration}|Any CPU");
        }
    }

    /// <inheritdoc/>
    public void Receive(BuildEndedMessage message)
    {
        foreach (var project in NamesOf(message.Project))
        {
            OnBuildProjConfigDone?.Invoke(project, Configuration, "Any CPU", $"{Configuration}|Any CPU", message.Result == BuildResultKind.Succeeded);
        }

        OnBuildDone?.Invoke(ScopeOf(message.Project), ActionOf(message.Action));
    }

    private static vsBuildScope ScopeOf(string? project) => project is null ? vsBuildScope.vsBuildScopeSolution : vsBuildScope.vsBuildScopeProject;

    private static vsBuildAction ActionOf(BuildAction action) => action switch
    {
        BuildAction.Rebuild => vsBuildAction.vsBuildActionRebuildAll,
        BuildAction.Clean   => vsBuildAction.vsBuildActionClean,
        _                   => vsBuildAction.vsBuildActionBuild
    };

    private IEnumerable<string> NamesOf(string? project) => _automation.Projects.All
        .Where(item => project is null || item.Project.Path.Equals(project, StringComparison.OrdinalIgnoreCase))
        .Select(item => item.UniqueName);
}
