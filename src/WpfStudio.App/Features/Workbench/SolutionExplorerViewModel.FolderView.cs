using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// The folder as it is on disk in place of the solution's projects: read-me files, build properties, workflows and documents are in no
/// project, and are found here. A folder is read when it is first opened, and again when something in it comes or goes.
/// </summary>
public sealed partial class SolutionExplorerViewModel
{
    private const int MostMatches = 2000;
    // How the view that is away was left.
    private (HashSet<string> Expanded, HashSet<string> ClosedFolders, string? Selected)? _otherView;
    // Every file below the folder, listed for the filter; null until one is typed, and after a change.
    private IReadOnlyList<string>? _folderFiles;
    // Counts what makes a list out of date, and which one is on its way.
    private int _folderChanges;
    private (string Folder, int Changes)? _listing;
    private FolderWatch? _folderWatch;

    [ObservableProperty]
    public partial bool ShowsFolder { get; set; }

    /// <summary>Runs an action on the UI thread; the shell sets it. Without it the folder is not watched.</summary>
    internal Action<Action>? Post { get; set; }

    /// <summary>Lists every file below a folder, as quick open does.</summary>
    internal Func<string, IEnumerable<string>> ListFiles { get; set; } = WorkspaceLifecycleCoordinator.EnumerateSourceFiles;

    [RelayCommand]
    private void ToggleFolderView()
    {
        ShowsFolder = !ShowsFolder;
        _host.ReportStatus(ShowsFolder ? "Solution Explorer shows the folder on disk" : "Solution Explorer shows the projects");
    }

    partial void OnShowsFolderChanged(bool value)
    {
        if (_host.WorkspacePath is null) return;
        var selected = SelectedNode?.Path;
        var state = ExplorerNode.CaptureState(Nodes);
        if (!value) StopWatchingFolder();
        if (!value && _projects.Count == 0 && _looseFiles is { } loose) ShowFiles(loose.Root, loose.Files);
        else Rebuild(keepState: false);
        if (!IsFiltered)
        {
            if (_otherView is { } other) ExplorerNode.RestoreState(Nodes, other);
            _otherView = state;
        }
        if (selected is { Length: > 0 }) SelectAndShow(selected);
    }

    /// <summary>The folder shown for a solution: its repository's, when it lies a little below that, or its own.</summary>
    internal static string FolderFor(string workspacePath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(workspacePath))!;
        var at = folder;
        for (var step = 0; step < 4 && at is not null; step++)
        {
            if (Path.Exists(Path.Combine(at, ".git"))) return at;
            at = Path.GetDirectoryName(at);
        }
        return folder;
    }

    private DiskTree DiskTree() => new(_projects, NestingMode);

    private void AddFolder(string workspacePath, string filter)
    {
        var folder = FolderFor(workspacePath);
        if (Post is { } post && _folderWatch?.Root != folder)
        {
            StopWatchingFolder();
            _folderWatch = new(folder, folders => post(() => ReadFoldersAgain(folders)));
        }
        if (filter.Length > 0)
        {
            if (Matches(folder, filter) is { Count: > 0 } files) Nodes.Add(ExplorerNode.ForFolder(folder, files, DiskTree()));
            return;
        }
        var root = ExplorerNode.ForFolder(folder, parentProject: null, DiskTree());
        root.IsExpanded = true;
        Nodes.Add(root);
    }

    private IReadOnlyList<string> Matches(string folder, string filter)
    {
        if (_folderFiles is null) ListFolderAsync(folder).Forget(_ => { });
        var byPath = filter.AsSpan().ContainsAny('/', '\\');
        var needle = filter.Replace('/', Path.DirectorySeparatorChar);
        return [.. (_folderFiles ?? _host.WorkspaceFiles.Where(file => ProjectScopeHolds(folder, file)))
            .Where(file => (byPath ? Path.GetRelativePath(folder, file) : Path.GetFileName(file)).Contains(needle, StringComparison.OrdinalIgnoreCase))
            .Take(MostMatches)];

        static bool ProjectScopeHolds(string folder, string file) => WpfStudio.Core.Projects.FileMoves.IsUnder(file, folder);
    }

    // A large folder takes a moment to list, which typing does not wait for.
    private async Task ListFolderAsync(string folder)
    {
        (string Folder, int Changes) asked = (folder, _folderChanges);
        if (_listing == asked) return;
        _listing = asked;
        string[] files;
        try
        {
            files = await Task.Run(() => ListFiles(folder).ToArray());
        }
        finally
        {
            if (_listing == asked) _listing = null;
        }
        // Another solution may have been opened meanwhile.
        if (!ShowsFolder || _host.WorkspacePath is not { } workspace || FolderFor(workspace) != folder) return;
        _folderFiles = files;
        if (IsFiltered) Rebuild(keepState: false);
        // Good enough to show, not to keep.
        if (asked.Changes != _folderChanges) _folderFiles = null;
    }

    private void ForgetFolderFiles()
    {
        _folderChanges++;
        _folderFiles = null;
    }

    /// <summary>Reads the folders again that are open in the tree and whose contents changed, all of them for null.</summary>
    internal void ReadFoldersAgain(IReadOnlyCollection<string>? folders)
    {
        ForgetFolderFiles();
        if (!ShowsFolder || IsFiltered) return;
        var changed = folders?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tree = DiskTree();
        foreach (var root in Nodes.ToArray()) Visit(root);

        void Visit(ExplorerNode node)
        {
            if (node.Kind != ExplorerNodeKind.Folder || !node.HasLoadedChildren) return;
            if (changed is null || changed.Contains(node.Path)) ReadAgain(node, tree);
            foreach (var child in node.Children.ToArray()) Visit(child);
        }
    }

    private void ReadAgain(ExplorerNode folder, DiskTree tree)
    {
        var now = ExplorerNode.FromDisk(folder.Path, folder.ProjectPath, tree);
        var before = PathsIn(folder.Children);
        if (before.SetEquals(PathsIn(now))) return;
        // The projects do not know yet what has just come: until they are read again it counts as theirs.
        foreach (var node in now.SelectMany(node => node.Kind == ExplorerNodeKind.File ? [node, .. node.Children] : new[] { node }))
            if (!before.Contains(node.Path)) node.IsLeftOut = false;
        var state = ExplorerNode.CaptureState(folder.Children);
        var marked = _marked.ToArray();
        folder.Children.Clear();
        foreach (var node in now) folder.Children.Add(node);
        ExplorerNode.RestoreState(folder.Children, state);
        MarkAgain(marked);
    }

    // With the files nested under others.
    private static HashSet<string> PathsIn(IEnumerable<ExplorerNode> nodes)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Add(nodes);
        return paths;

        void Add(IEnumerable<ExplorerNode> level)
        {
            foreach (var node in level)
            {
                paths.Add(node.Path);
                if (node.Kind == ExplorerNodeKind.File) Add(node.Children);
            }
        }
    }

    internal void StopWatchingFolder()
    {
        _folderWatch?.Dispose();
        _folderWatch = null;
        ForgetFolderFiles();
    }
}
