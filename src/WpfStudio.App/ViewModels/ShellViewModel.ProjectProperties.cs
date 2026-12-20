using System.IO;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.ProjectProperties;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Tasks;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The project properties overlay: opened from Solution Explorer (Properties, Alt+Enter), the Build menu and the command
/// palette, hosted over the window like Settings. The shell writes nothing itself; it answers the overlay's questions and
/// refreshes the project model and the Run toolbar once the overlay has written a file.
/// </summary>
public sealed partial class ShellViewModel : IProjectPropertiesHost
{
    private ProjectPropertiesViewModel? _projectProperties;

    /// <summary>Created when the window first binds to it; it holds nothing until opened.</summary>
    public ProjectPropertiesViewModel ProjectProperties => _projectProperties ??= CreateProjectProperties();

    private ProjectPropertiesViewModel CreateProjectProperties()
    {
        var properties = new ProjectPropertiesViewModel(this, _files, _clipboard);
        // The designer's native preview would cover the overlay, as it would Settings. The other overlays decide the flag
        // among themselves, so while this one is open it is held on whatever they decide.
        properties.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ProjectPropertiesViewModel.IsOpen)) return;
            if (properties.IsOpen) Designer.IsOverlayOpen = true; else UpdateDesignerOverlay();
        };
        Designer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Designer.IsOverlayOpen) && properties.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        // Another workspace, or none, makes the projects shown stale.
        var shownWorkspace = Workspace?.Path;
        Messenger.Register<ProjectPropertiesViewModel, WorkspaceChangedMessage>(properties, (recipient, message) =>
        {
            if (message.Workspace?.Path is { } path && string.Equals(path, shownWorkspace, StringComparison.OrdinalIgnoreCase)) return;
            shownWorkspace = message.Workspace?.Path;
            if (recipient.IsOpen) recipient.WorkspaceClosed();
        });
        return properties;
    }

    /// <summary>Properties of the project the active document belongs to, else the startup project.</summary>
    [RelayCommand]
    private Task OpenProjectPropertiesAsync() => GuardAsync(() => ProjectProperties.OpenAsync(ActiveDocumentProject() ?? StartupProject?.ProjectPath));

    /// <summary>Properties of the project selected in Solution Explorer, or of anything selected inside it; else as <see cref="OpenProjectPropertiesAsync"/>.</summary>
    [RelayCommand]
    private Task OpenSelectedProjectPropertiesAsync() => GuardAsync(() => ProjectProperties.OpenAsync(Explorer.SelectedNode?.ProjectPath ?? ActiveDocumentProject() ?? StartupProject?.ProjectPath));

    private string? ActiveDocumentProject() => ActiveDocument?.State.Path is { } path
        ? Projects.FirstOrDefault(project => project.Files.Any(file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))?.ProjectPath : null;

    IReadOnlyList<WorkspaceProject> IProjectPropertiesHost.WorkspaceProjects => [.. Projects];
    string IProjectPropertiesHost.ActiveConfiguration => Configuration;
    Task<bool> IProjectPropertiesHost.ReviewProjectChangesAsync(string title, IReadOnlyList<FileChange> changes, string warnings) => PreviewAsync(title, changes, warnings);
    bool IProjectPropertiesHost.HasUnsavedEdits(string path) => _store.Find(path) is { IsDirty: true };

    async Task IProjectPropertiesHost.ProjectFilesWrittenAsync(string projectPath, IReadOnlyList<string> paths, bool launchProfilesChanged)
    {
        // An editor that shows one of the files, without edits of its own, shows what is on disk now.
        foreach (var path in paths)
            if (_store.Find(path) is { IsDirty: false } document)
            {
                await _store.ReloadAsync(document, _lifetime.Token);
                if (Documents.FirstOrDefault(editor => ReferenceEquals(editor.State, document)) is { } editor) ExternalChanges.Forget(editor);
            }
        if (paths.Any(path => path.Equals(projectPath, StringComparison.OrdinalIgnoreCase)))
            RefreshProjectModelAsync("Project properties changed. Refreshing the project model…").Forget(ReportBackgroundFault);
        // The Run toolbar lists the startup project's profiles; it reads them again the way it does when the startup project changes.
        if (launchProfilesChanged && StartupProject?.ProjectPath.Equals(projectPath, StringComparison.OrdinalIgnoreCase) == true)
            await GuardAsync(RefreshLaunchChoicesAsync);
    }

    async Task<IReadOnlyList<string>> IProjectPropertiesHost.FindStartupObjectsAsync(string projectPath, CancellationToken cancellationToken)
    {
        if (!_workspace.IsConnected) return [];
        var directory = Path.GetDirectoryName(projectPath)! + Path.DirectorySeparatorChar;
        var symbols = await _workspace.SearchSymbolsAsync(new("Main", 200), cancellationToken);
        // Generated sources (App.g.cs) have a path under obj\ or none on disk at all; both count when they name a type.
        return [.. symbols.Where(symbol => symbol is { Name: "Main", Kind: "Method", Container: not null }
                && (symbol.Location.Path.StartsWith(directory, StringComparison.OrdinalIgnoreCase) || !Path.IsPathRooted(symbol.Location.Path)))
            .Select(symbol => symbol.Container!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    async Task IProjectPropertiesHost.RunDotNetInTerminalAsync(string title, string workingDirectory, IReadOnlyList<string> arguments)
    {
        var dotnet = TaskCommandLine.FindOnPath("dotnet.exe") ?? TaskCommandLine.FindOnPath("dotnet")
            ?? throw new InvalidOperationException("dotnet was not found on PATH. Copy the command and run it where the .NET SDK is installed.");
        ToolRequested?.Invoke(Workbenches.Terminal);
        var tab = await Terminal.StartTaskAsync(new(title, title, dotnet, string.Join(" ", arguments.Select(TaskCommandLine.QuoteForWindows)), workingDirectory));
        Status = tab is null ? "The terminal is closed; the command did not start" : title + " started in the terminal";
    }

    Task IProjectPropertiesHost.EditProjectFileAsync(string projectPath) => OpenDocumentAsync(projectPath);
}
