using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Projects.FileNesting;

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
    private readonly Func<FileNestingMode> _nesting;

    /// <param name="nesting">How the tree nests files now: a file added to it goes under the file it belongs to.</param>
    public ExplorerTreePatch(ObservableCollection<ExplorerNode> roots, Func<FileNestingMode>? nesting = null)
    {
        _roots = roots; _nesting = nesting ?? (() => FileNestingMode.Off);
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

    /// <summary>A file or folder that is still there and no longer belongs in the tree, with everything in it.</summary>
    public void Forget(string path)
    {
        path = Path.GetFullPath(path);
        _added.RemoveAll(added => Same(added.Path, path) || IsUnder(added.Path, path));
    }

    /// <summary>Selects the node of <paramref name="path"/> in <paramref name="projectPath"/>, expanding the folders above it; false when it is not in the tree.</summary>
    public bool Select(string path, string? projectPath) => SelectPath(path, projectPath).Count > 0;

    /// <summary>As <see cref="Select"/>, and returns the nodes from the root down to the selected one; none when it is not in the tree.</summary>
    public IReadOnlyList<ExplorerNode> SelectPath(string path, string? projectPath)
    {
        var full = Path.GetFullPath(path);
        foreach (var root in _roots)
        {
            var steps = new List<ExplorerNode>();
            if (Find(root, full, projectPath, steps) is not { } node) continue;
            node.IsSelected = true;
            return steps;
        }
        return [];
    }

    /// <param name="steps">Receives the nodes from this one down to the one that is found.</param>
    private static ExplorerNode? Find(ExplorerNode node, string path, string? projectPath, List<ExplorerNode>? steps = null)
    {
        if ((node.Kind is ExplorerNodeKind.File or ExplorerNodeKind.Folder) && Same(node.Path, path) && (projectPath is null || node.ProjectPath == projectPath))
        {
            steps?.Add(node);
            return node;
        }
        if (node.Kind is ExplorerNodeKind.Dependencies or ExplorerNodeKind.DependencyGroup or ExplorerNodeKind.Dependency) return null;
        if (node.Kind == ExplorerNodeKind.Project && projectPath is not null && node.ProjectPath != projectPath) return null;
        if (node.Directory is { } directory && node.Kind != ExplorerNodeKind.Solution && !IsUnder(path, directory)) return null;
        if (!node.HasLoadedChildren) node.IsExpanded = true;
        foreach (var child in node.Children.ToArray())
            if (Find(child, path, projectPath, steps) is { } found)
            {
                node.IsExpanded = true;
                steps?.Insert(0, node);
                return found;
            }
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
            if (child.Kind is ExplorerNodeKind.File or ExplorerNodeKind.Folder && IsRemoved(child.Path))
            {
                node.Children.Remove(child);
                // Files nested under a removed file that are still there, such as appsettings.Development.json under a deleted appsettings.json, stay in the folder.
                if (child.Kind == ExplorerNodeKind.File) foreach (var orphan in Survivors(child)) Insert(node, orphan);
            }
            else if (child.Kind == ExplorerNodeKind.File) Prune(node, child);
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

    /// <summary>Takes removed files out from under <paramref name="file"/>, at any depth; what was nested under them and remains goes back to <paramref name="folder"/>.</summary>
    private void Prune(ExplorerNode folder, ExplorerNode file)
    {
        foreach (var nested in file.Children.ToArray())
        {
            if (!IsRemoved(nested.Path)) { Prune(folder, nested); continue; }
            file.Children.Remove(nested);
            foreach (var orphan in Survivors(nested)) Insert(folder, orphan);
        }
    }

    /// <summary>The files nested under a removed file that are not removed themselves, taken from under it, with removed files pruned from under them.</summary>
    private List<ExplorerNode> Survivors(ExplorerNode removed)
    {
        var survivors = new List<ExplorerNode>();
        foreach (var nested in removed.Children.ToArray())
        {
            removed.Children.Remove(nested);
            if (IsRemoved(nested.Path)) survivors.AddRange(Survivors(nested));
            else { survivors.Add(nested); PruneOwn(nested, survivors); }
        }
        return survivors;
    }

    /// <summary>Like <see cref="Prune"/>, for a file not yet back in a folder: what it loses goes to <paramref name="survivors"/>.</summary>
    private void PruneOwn(ExplorerNode file, List<ExplorerNode> survivors)
    {
        foreach (var nested in file.Children.ToArray())
        {
            if (!IsRemoved(nested.Path)) { PruneOwn(nested, survivors); continue; }
            file.Children.Remove(nested);
            survivors.AddRange(Survivors(nested));
        }
    }

    /// <summary>Whether anything remembered lies under this node, so that nodes elsewhere are not expanded or walked.</summary>
    private bool Concerns(ExplorerNode node)
    {
        if (node.HoldsProjects) return true;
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
        parent.Children.Any(child => Same(child.Path, path) || child.Kind == ExplorerNodeKind.File && Contains(child, path));

    /// <summary>
    /// Folders before files, each in name order, as the tree lists them; the Dependencies node stays first. A file goes
    /// under the file it belongs to when the tree nests files.
    /// </summary>
    private void Insert(ExplorerNode parent, ExplorerNode node)
    {
        InsertInFolder(parent, node);
        var nesting = _nesting();
        if (node.IsFolder || nesting == FileNestingMode.Off) return;
        // The folder is planned again as a whole, as a rebuild would plan it, so adding files one at a time gives the same tree.
        var links = parent.ProjectPath is { } project && parent.Directory is { } directory ? FileNestingLinks.Read(project).InFolder(Path.GetFullPath(directory)) : null;
        ExplorerNode.Renest(parent, nesting, links, file => InsertInFolder(parent, file));
    }

    private static void InsertInFolder(ExplorerNode parent, ExplorerNode node)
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
