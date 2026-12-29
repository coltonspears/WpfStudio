using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;

namespace WpfStudio.App.ViewModels;

/// <summary>Opening what the user dropped on the window.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Opens files in tabs, and a solution, a project or a folder with one of those as the workspace.</summary>
    [RelayCommand]
    private Task OpenPathsAsync(IReadOnlyList<string>? paths) => GuardAsync(async () =>
    {
        if (paths is null || paths.Count == 0) return;
        var workspace = Workspace?.Path;
        string[] projects = [.. Projects.Select(project => project.ProjectPath)];
        var plan = await Task.Run(() => OpenPaths.Plan(paths, workspace, projects), _lifetime.Token);
        if (plan.Workspace is not null) await OpenAndLoadBehindAsync(plan.Workspace);
        await OpenFilesAsync(plan);
    });

    private async Task OpenFilesAsync(OpenPaths plan)
    {
        foreach (var file in plan.Files) await GuardAsync(() => OpenDocumentAsync(file));
        if (plan.Note.Length > 0) Status = plan.Note;
    }
}
