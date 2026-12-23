using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Projects;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Which projects Solution Explorer shows and pins, as the shell keeps it: personal state saved per workspace in the
/// profile, read before the workspace's tree is first built, and changed from the command palette as well.
/// </summary>
public sealed partial class ShellViewModel
{
    private WorkspaceStateStore<ProjectView>? _projectViews;
    private WorkspaceStateStore<ProjectView> ProjectViews => _projectViews ??= new("project-view", _paths.DataDirectory);

    private void InitializeProjectView() => Explorer.ProjectViewChanged += view =>
    {
        if (Workspace is { } workspace)
            ProjectViews.SaveAsync(workspace.Path, [view], _lifetime.Token).Forget(ReportBackgroundFault);
    };

    private async Task ReadProjectViewAsync(string workspacePath)
    {
        var saved = await ProjectViews.LoadAsync(workspacePath, _lifetime.Token);
        Explorer.UseProjectView(saved.FirstOrDefault() ?? ProjectView.Everything);
    }

    /// <summary>Focuses Solution Explorer on the project being worked in: the active file's, the selected one, or the startup project.</summary>
    [RelayCommand]
    private void FocusOnCurrentProject()
    {
        if (CurrentProject is not { } project)
        {
            Status = "Open a file of a project to focus on it";
            return;
        }
        Explorer.FocusOnProjects([project.ProjectPath]);
        ToolRequested?.Invoke(Workbenches.Explorer);
    }

    /// <summary>Opens the list that chooses which projects Solution Explorer shows.</summary>
    [RelayCommand]
    private void ChooseShownProjects()
    {
        if (!Explorer.CanChooseShownProjects)
        {
            Status = "Open a solution with several projects to choose which ones are shown";
            return;
        }
        ToolRequested?.Invoke(Workbenches.Explorer);
        // The list hangs from the explorer's header, which has to be on screen first.
        _dispatcher.Post(() => Explorer.IsProjectListOpen = true);
    }

    private IEnumerable<PaletteEntry> ProjectViewCommands()
    {
        yield return Command("View", "Solution Explorer: focus on the current project", FocusOnCurrentProjectCommand, icon: "Target",
            detail: CurrentProject is { } project ? $"Show only {project.Name}; the others stay loaded" : "Show only the project you are working in; the others stay loaded");
        yield return Command("View", Explorer.ShowOnlyPinned ? "Solution Explorer: show every project, not only pinned ones" : "Solution Explorer: show only pinned projects",
            Explorer.ToggleOnlyPinnedCommand, icon: "Pin", detail: "Pin a project from its menu in Solution Explorer");
        yield return Command("View", "Solution Explorer: choose the projects shown…", ChooseShownProjectsCommand, icon: "Filter", detail: "Tick the projects to list and pin the ones you use most");
        if (Explorer.IsProjectViewNarrowed)
            yield return Command("View", "Solution Explorer: show all projects", Explorer.ShowAllProjectsCommand, icon: "Eye", detail: Explorer.ProjectViewSummary);
    }
}
