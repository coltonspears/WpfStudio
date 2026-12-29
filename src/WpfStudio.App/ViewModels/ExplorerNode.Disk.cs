using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.App.ViewModels;

/// <summary>Which project each folder on disk belongs to, and how files nest: what the nodes of the folder view need to know.</summary>
internal sealed class DiskTree(IEnumerable<WorkspaceProject> projects, FileNestingMode nesting)
{
    private readonly Dictionary<string, string> _projectIn = projects
        .GroupBy(project => System.IO.Path.GetDirectoryName(project.ProjectPath)!, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(folder => folder.Key, folder => folder.First().ProjectPath, StringComparer.OrdinalIgnoreCase);

    // The files of the projects, and the folders those are in.
    private readonly Lazy<HashSet<string>> _listed = new(() =>
    {
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in projects.SelectMany(project => project.Files))
            for (var path = file.Path; path is not null && listed.Add(path);)
                path = System.IO.Path.GetDirectoryName(path);
        return listed;
    });

    public FileNestingMode Nesting => nesting;

    /// <summary>Whether a file or folder lies in a project's folder without being part of it.</summary>
    public bool IsLeftOut(string path, string? project) => project is not null && !_listed.Value.Contains(path);

    /// <summary>The project a folder belongs to: its own, or that of the folder it lies in.</summary>
    public string? ProjectOf(string folder, string? parentProject) => _projectIn.GetValueOrDefault(folder) ?? parentProject;

    public string? ProjectOfFile(string path)
    {
        for (var folder = System.IO.Path.GetDirectoryName(path); folder is not null; folder = System.IO.Path.GetDirectoryName(folder))
            if (_projectIn.TryGetValue(folder, out var project)) return project;
        return null;
    }
}

/// <summary>Folders and files as they are on disk, whatever the projects list.</summary>
public sealed partial class ExplorerNode
{
    private static readonly HashSet<string> MadeByTools = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules", ".vs", ".idea" };

    /// <summary>In a project's folder and not part of the project. Only the folder view shows such files.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFaint))]
    public partial bool IsLeftOut { get; set; }

    /// <summary>Shown greyed: a project that is not loaded, what is not part of a project, or a folder that builds and tools fill.</summary>
    public bool IsFaint => IsUnloaded || IsLeftOut || IsMadeByTools;

    public bool IsMadeByTools => Kind == ExplorerNodeKind.Folder && IsForTools(Name);

    /// <summary>Whether builds and tools fill folders of this name.</summary>
    internal static bool IsForTools(string folderName) => MadeByTools.Contains(folderName) || folderName.Equals(".git", StringComparison.OrdinalIgnoreCase);

    /// <summary>A folder, which is read when it is first opened.</summary>
    internal static ExplorerNode ForFolder(string folder, string? parentProject, DiskTree tree)
    {
        var project = tree.ProjectOf(folder, parentProject);
        return new(System.IO.Path.GetFileName(folder), folder, isFolder: true, () => FromDisk(folder, project, tree), project)
        {
            IsLeftOut = tree.IsLeftOut(folder, project)
        };
    }

    /// <summary>What is in a folder now: folders first, then files with related ones nested. Nothing when it cannot be read.</summary>
    internal static IReadOnlyList<ExplorerNode> FromDisk(string folder, string? project, DiskTree tree)
    {
        var options = new System.IO.EnumerationOptions
        {
            AttributesToSkip = System.IO.FileAttributes.System,
            IgnoreInaccessible = true
        };
        try
        {
            var folders = System.IO.Directory.EnumerateDirectories(folder, "*", options)
                .Where(IsShown)
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(path => ForFolder(path, project, tree));
            var files = System.IO.Directory.EnumerateFiles(folder, "*", options)
                .Where(IsShown)
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(path => new ExplorerNode(System.IO.Path.GetFileName(path), path, isFolder: false, projectPath: project) { IsLeftOut = tree.IsLeftOut(path, project) })
                .ToArray();
            return [.. folders, .. Nest(files, tree.Nesting, links: null)];
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException)
        {
            return [];
        }

        // Git's own folder, which is a file in a worktree.
        static bool IsShown(string path) => !System.IO.Path.GetFileName(path).Equals(".git", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The folder with only some of the files below it.</summary>
    internal static ExplorerNode ForFolder(string folder, IReadOnlyList<string> files, DiskTree tree) =>
        new(System.IO.Path.GetFileName(folder), folder, ExplorerNodeKind.Folder, () => FromFiles(folder, files, tree.ProjectOfFile, tree.Nesting),
            tree.ProjectOf(folder, null), detail: files.Count == 1 ? "1 match" : $"{files.Count} matches");
}
