using System.IO;
using WpfStudio.Contracts;
using WpfStudio.Core.Imaging.SnapshotCompare;

namespace WpfStudio.App.Features.Snapshots;

/// <summary>
/// A project as view snapshots need it: its folder, its last build and how to resolve its references. The folder names
/// the project's snapshot folder, so the designer and Compare all find the same pictures.
/// </summary>
public sealed record ViewSnapshotProject(string Directory, string? AssemblyPath = null, string? ProjectAssetsPath = null,
    Func<CancellationToken, Task<PreviewReferenceSet>>? ResolveReferences = null);

/// <summary>
/// Everything needed to render one view for its snapshot: the XAML text (the editor's buffer when the file is open),
/// its project, how to render it and, for a named scenario, the scenario as the project's wpfstudio.preview.json declares it.
/// </summary>
public sealed record ViewSnapshotSource(string ViewPath, string Text, ViewSnapshotProject Project, SnapshotSettings Settings, PreviewScenario? Scenario,
    IReadOnlyList<string>? SymbolDirectories = null)
{
    /// <summary>The view's path relative to its project folder, with forward slashes: its name in the snapshot index.</summary>
    public string View => SnapshotNaming.RelativeView(Project.Directory, ViewPath);

    /// <summary>The preview request, made the way the designer makes its own, at the recorded size and settings.</summary>
    public PreviewRequest ToRequest(long version, PreviewReferenceSet? references)
    {
        var assembly = string.IsNullOrWhiteSpace(Project.AssemblyPath) || Settings.Mode != PreviewMode.Compiled && !File.Exists(Project.AssemblyPath) ? null : Project.AssemblyPath;
        return new(ViewPath, Text, version, Settings.Width, Settings.Height, assembly, Project.Directory, Settings.Mode,
            string.IsNullOrWhiteSpace(Settings.ViewType) ? null : Settings.ViewType,
            string.IsNullOrWhiteSpace(Settings.ApplicationResources) ? null : Settings.ApplicationResources,
            Scenario, Settings.DesignTimeValues, Settings.SizeToRoot, Project.ProjectAssetsPath, references, Settings.InferDesignData, SymbolDirectories);
    }
}

/// <summary>What the view snapshots overlay needs from the shell.</summary>
public interface IViewSnapshotHost
{
    /// <summary>The open solution or folder; null when nothing is open.</summary>
    string? WorkspacePath { get; }
    /// <summary>The folder that holds the solution, for snapshots kept beside it.</summary>
    string? SolutionDirectory { get; }
    /// <summary>The WpfStudio data folder, for snapshots kept on this machine only.</summary>
    string DataDirectory { get; }
    /// <summary>Settings › Symbol directories, which the preview searches for assemblies.</summary>
    IReadOnlyList<string>? SymbolDirectories { get; }
    CancellationToken Lifetime { get; }
    /// <summary>The loaded projects, each once.</summary>
    IReadOnlyList<ViewSnapshotProject> SnapshotProjects();
    /// <summary>The text of every open XAML editor by full path, so that open views are compared as they are in the editor. UI thread.</summary>
    IReadOnlyDictionary<string, string> OpenXamlTexts();
    Task<bool> ConfirmAsync(string title, string message);
    Task OpenViewAsync(string path);
    void RevealFolder(string path);
    void ReportStatus(string status);
    /// <summary>The overlay opened or closed: the designer's native preview must not draw over it.</summary>
    void SnapshotOverlayChanged(bool isOpen);
    Task<SnapshotLocation> LoadSnapshotLocationAsync(string workspacePath, CancellationToken token);
    Task SaveSnapshotLocationAsync(string workspacePath, SnapshotLocation location, CancellationToken token);
}

/// <summary>The designer's two snapshot commands, answered by the shell. Each returns the line to show in the designer's status.</summary>
public interface IViewSnapshotDesignerHost
{
    Task<string> ApproveViewSnapshotAsync(ViewSnapshotSource source);
    Task<string> CompareWithViewSnapshotAsync(ViewSnapshotSource source);
}
