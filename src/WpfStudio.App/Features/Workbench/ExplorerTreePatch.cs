using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// Shows a file command's result in the tree at once, before the project model has read the disk again. Additions and
/// removals are remembered and laid over every tree built after them until the model agrees, so a rebuild from the
/// model as it was a moment ago does not bring a deleted file back or hide a new one. A new empty folder stays shown
/// while it exists, as Visual Studio shows it, although the model lists only files.
/// </summary>
internal sealed class ExplorerTreePatch
{
    private const int Remembered = 256;
    private readonly ObservableCollection<ExplorerNode> _roots;
    private readonly List<(string Path, bool IsFolder, string ProjectPath)> _added = [];
    private readonly List<string> _removed = [];
    private readonly HashSet<ExplorerNode> _waiting = [];

    public ExplorerTreePatch(ObservableCollection<ExplorerNode> roots)
    {
        _roots = roots;
        _roots.CollectionChanged += OnRootsChanged;
    }

    /// <summary>A file or folder that now exists in <paramref name="projectPath"/>'s tree.</summary>
    public void Added(string path, bool isFolder, string projectPath)
    {
        path = Path.GetFullPath(path);
        _removed.RemoveAll(removed => removed.Equals(path, StringComparison.OrdinalIgnoreCase));
        _added.RemoveAll(added => added.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        _added.Add((path, isFolder, projectPath));
        if (_added.Count > Remembered) _added.RemoveAt(0);
        Apply();
    }

    /// <summary>A file or folder that is gone, with everything in it.</summary>
    public void Removed(string path)
    {
        path = Path.GetFullPath(path);
        _added.RemoveAll(added => Same(added.Path, path) || IsUnder(added.Path, path));
        _removed.Add(path);
        if (_removed.Count > Remembered) _removed.RemoveAt(0);
        Apply();
    }

    /// <summary>Selects the node of <paramref name="path"/> in <paramref name="projectPath"/>, expanding the folders above it; false when it is not in the tree.</summary>
    public bool Select(string path, string? projectPath)
    {
        foreach (var root in _roots)
            if (Find(root, Path.GetFullPath(path), projectPath) is { } node) { node.IsSelected = true; return true; }
        return false;
    }

    private static ExplorerNode? Find(ExplorerNode node, string path, string? projectPath)
    {
        if ((node.Kind is ExplorerNodeKind.File or ExplorerNodeKind.Folder) && Same(node.Path, path) && (projectPath is null || node.ProjectPath == projectPath)) return node;
        if (node.Kind is ExplorerNodeKind.Dependencies or ExplorerNodeKind.DependencyGroup or ExplorerNodeKind.Dependency) return null;
        if (node.Kind == ExplorerNodeKind.Project && projectPath is not null && node.ProjectPath != projectPath) return null;
        if (node.Directory is { } directory && node.Kind != ExplorerNodeKind.Solution && !IsUnder(path, directory)) return null;
        if (!node.HasLoadedChildren) node.IsExpanded = true;
        foreach (var child in node.Children.ToArray())
            if (Find(child, path, projectPath) is { } found) { node.IsExpanded = true; return found; }
        return null;
    }

    private void OnRootsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action is NotifyCollectionChangedAction.Reset or NotifyCollectionChangedAction.Remove)
        {
            // The tree was rebuilt: nodes still waiting to be expanded belong to the old one.
            foreach (var waiting in _waiting) waiting.PropertyChanged -= OnWaitingNodeChanged;
            _waiting.Clear();
        }
        if (e.NewItems is null || (_added.Count == 0 && _removed.Count == 0)) return;
        foreach (ExplorerNode node in e.NewItems) Patch(node);
    }

    private void Apply()
    {
        // What has gone from the disk since is no longer worth laying over the tree.
        _added.RemoveAll(added => added.IsFolder ? !Directory.Exists(added.Path) : !File.Exists(added.Path));
        _removed.RemoveAll(path => File.Exists(path) || Directory.Exists(path));
        foreach (var root in _roots.ToArray()) Patch(root);
    }

    private void Patch(ExplorerNode node)
    {
        if (node.Kind is ExplorerNodeKind.File or ExplorerNodeKind.Dependencies or ExplorerNodeKind.DependencyGroup or ExplorerNodeKind.Dependency) return;
        if (!Concerns(node)) return;
        if (!node.HasLoadedChildren)
        {
            // Its children are built when it is first expanded; the patch waits for that.
            if (_waiting.Add(node)) node.PropertyChanged += OnWaitingNodeChanged;
            return;
        }
        foreach (var child in node.Children.ToArray())
        {
            if (child.Kind is ExplorerNodeKind.File or ExplorerNodeKind.Folder && IsRemoved(child.Path)) node.Children.Remove(child);
            // Code-behind nested under its XAML file.
            else if (child.Kind == ExplorerNodeKind.File) foreach (var nested in child.Children.Where(nested => IsRemoved(nested.Path)).ToArray()) child.Children.Remove(nested);
        }
        if (node.Kind != ExplorerNodeKind.Solution && node.Directory is { } directory && node.ProjectPath is { } project)
        {
            foreach (var added in _added.Where(added => added.ProjectPath == project && IsUnder(added.Path, directory)).ToArray())
            {
                // The first step below this node toward the added path: the path itself, or a folder on the way to it.
                var step = Path.Combine(directory, Path.GetRelativePath(directory, added.Path).Split(Path.DirectorySeparatorChar)[0]);
                var isFolder = !Same(step, added.Path) || added.IsFolder;
                if (Contains(node, step)) continue;
                Insert(node, new ExplorerNode(Path.GetFileName(step), step, isFolder, projectPath: project));
            }
        }
        foreach (var child in node.Children.ToArray()) Patch(child);
    }

    private bool IsRemoved(string path) => _removed.Any(removed => Same(path, removed) || IsUnder(path, removed));

    /// <summary>Whether anything remembered lies under this node, so that nodes elsewhere are not expanded or walked.</summary>
    private bool Concerns(ExplorerNode node)
    {
        if (node.Kind == ExplorerNodeKind.Solution) return true;
        if (node.Directory is not { } directory) return false;
        return _removed.Any(path => IsUnder(path, directory)) || _added.Any(added => added.ProjectPath == node.ProjectPath && IsUnder(added.Path, directory));
    }

    private void OnWaitingNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ExplorerNode.IsExpanded) || sender is not ExplorerNode node || !node.HasLoadedChildren) return;
        node.PropertyChanged -= OnWaitingNodeChanged; _waiting.Remove(node);
        Patch(node);
    }

    private static bool Contains(ExplorerNode parent, string path) =>
        parent.Children.Any(child => Same(child.Path, path) || child.Children.Any(nested => nested.Kind == ExplorerNodeKind.File && Same(nested.Path, path)));

    /// <summary>Folders before files, each in name order, as the tree lists them; the Dependencies node stays first.</summary>
    private static void Insert(ExplorerNode parent, ExplorerNode node)
    {
        var index = 0;
        foreach (var child in parent.Children)
        {
            if (child.Kind is ExplorerNodeKind.Dependencies) { index++; continue; }
            var before = node.IsFolder == child.IsFolder ? string.Compare(child.Name, node.Name, StringComparison.OrdinalIgnoreCase) < 0 : child.IsFolder;
            if (!before) break;
            index++;
        }
        parent.Children.Insert(index, node);
    }

    private static bool Same(string first, string second) => first.Equals(second, StringComparison.OrdinalIgnoreCase);
    private static bool IsUnder(string path, string folder) => path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
