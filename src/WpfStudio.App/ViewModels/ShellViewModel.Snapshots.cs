using System.IO;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Snapshots;
using WpfStudio.App.Services;
using WpfStudio.Core;
using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// View snapshots as the shell serves them: WPF › Compare all view snapshots…, the overlay's host, and the designer's
/// Approve snapshot and Compare with snapshot. Nothing is created or read until one of those is first used.
/// </summary>
public sealed partial class ShellViewModel : IViewSnapshotHost, IViewSnapshotDesignerHost
{
    private WorkspaceStateStore<string>? _snapshotLocations;

    /// <summary>The view snapshots overlay. Created when the window first binds to it; it does nothing until asked.</summary>
    public ViewSnapshotsViewModel ViewSnapshots => field ??= CreateViewSnapshots();

    /// <summary>Makes the renderer for each comparison; tests replace it, the application renders in an isolated preview process.</summary>
    internal Func<IViewSnapshotRenderer> ViewSnapshotRenderers { get; set; } = () => new PreviewViewSnapshotRenderer();

    private ViewSnapshotsViewModel CreateViewSnapshots()
    {
        var snapshots = new ViewSnapshotsViewModel(this, _dispatcher, () => ViewSnapshotRenderers());
        Messenger.Register<ViewSnapshotsViewModel, WorkspaceChangedMessage>(snapshots, static (overlay, message) => overlay.WorkspaceChanged(message.Workspace?.Path));
        // The designer's native preview draws above WPF content; another overlay closing must not bring it back over this one.
        Designer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Designer.IsOverlayOpen) && snapshots.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        return snapshots;
    }

    /// <summary>WPF › Compare all view snapshots…</summary>
    [RelayCommand]
    private Task CompareAllViewSnapshotsAsync() => GuardAsync(ViewSnapshots.CompareAllAsync);

    Task<string> IViewSnapshotDesignerHost.ApproveViewSnapshotAsync(ViewSnapshotSource source) => ViewSnapshots.ApproveFromDesignerAsync(source);
    Task<string> IViewSnapshotDesignerHost.CompareWithViewSnapshotAsync(ViewSnapshotSource source) => ViewSnapshots.CompareFromDesignerAsync(source);

    string? IViewSnapshotHost.WorkspacePath => Workspace?.Path;
    string? IViewSnapshotHost.SolutionDirectory => Workspace?.Path is { } path ? Directory.Exists(path) ? path : Path.GetDirectoryName(path) : null;
    string IViewSnapshotHost.DataDirectory => _paths.DataDirectory;
    IReadOnlyList<string>? IViewSnapshotHost.SymbolDirectories => Symbols.Paths;
    CancellationToken IViewSnapshotHost.Lifetime => _lifetime.Token;

    IReadOnlyList<ViewSnapshotProject> IViewSnapshotHost.SnapshotProjects()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var projects = new List<ViewSnapshotProject>();
        foreach (var project in Projects)
        {
            // A project built for several frameworks is listed once for each; its views and snapshots are the same.
            if (Path.GetDirectoryName(project.ProjectPath) is not { } directory || !seen.Add(directory)) continue;
            var assembly = ProjectDiscovery.FindBuiltAssembly(project, Configuration);
            if (assembly != null && Directory.Exists(assembly)) assembly = Path.Combine(assembly, (project.AssemblyName ?? project.Name) + ".dll");
            var owner = project;
            projects.Add(new(directory, assembly, project.ProjectAssetsPath,
                token => _build.ResolvePreviewReferencesAsync(owner.ProjectPath, Configuration, owner.TargetFramework, token)));
        }
        return projects;
    }

    IReadOnlyDictionary<string, string> IViewSnapshotHost.OpenXamlTexts()
    {
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in _store.Documents.Where(document => document.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)))
            texts[Path.GetFullPath(document.Path)] = document.Content;
        return texts;
    }

    Task<bool> IViewSnapshotHost.ConfirmAsync(string title, string message) => _dialogs.ConfirmAsync(title, message);
    Task IViewSnapshotHost.OpenViewAsync(string path) => GuardAsync(() => NavigateAsync(path, 1, 1));
    void IViewSnapshotHost.RevealFolder(string path) => _desktop.Reveal(path);
    void IViewSnapshotHost.ReportStatus(string status) => Status = status;

    void IViewSnapshotHost.SnapshotOverlayChanged(bool isOpen)
    {
        UpdateDesignerOverlay();
        if (isOpen) Designer.IsOverlayOpen = true;
    }

    /// <summary>Where snapshots are kept is chosen per workspace and remembered in the profile, not in the repository.</summary>
    async Task<SnapshotLocation> IViewSnapshotHost.LoadSnapshotLocationAsync(string workspacePath, CancellationToken token) =>
        (await SnapshotLocations.LoadAsync(workspacePath, token)).FirstOrDefault() is { } saved && Enum.TryParse(saved, out SnapshotLocation location) && Enum.IsDefined(location)
            ? location : SnapshotLocation.ProjectFolder;

    Task IViewSnapshotHost.SaveSnapshotLocationAsync(string workspacePath, SnapshotLocation location, CancellationToken token) =>
        SnapshotLocations.SaveAsync(workspacePath, [location.ToString()], token);

    private WorkspaceStateStore<string> SnapshotLocations => _snapshotLocations ??= new("view-snapshot-location", _paths.DataDirectory);
}
