using WpfStudio.Contracts;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Related files nested under the file they belong to, worked out per folder by <see cref="FileNestingRules"/>: a nested
/// file is an ordinary file node among its parent's children, so opening, the context menu, the file commands and the
/// lookups by path treat it as they treat any file.
/// </summary>
public sealed partial class ExplorerNode
{
    /// <summary>What the older yes-or-no choice meant: nesting by name, partial-class files included.</summary>
    private static FileNestingMode NestingFor(bool nestRelated) => nestRelated ? FileNestingMode.WithPartialFiles : FileNestingMode.Off;

    /// <summary>The project file's DependentUpon links; not read at all when nothing is nested.</summary>
    private static FileNestingLinks LinksOf(WorkspaceProject project, FileNestingMode nesting) =>
        nesting == FileNestingMode.Off ? FileNestingLinks.None : FileNestingLinks.Read(project.ProjectPath);

    /// <summary>
    /// Puts each file node of one folder under the node of the file it belongs to and returns the others, in the order
    /// given. Given in name order, every parent's nested files are in name order too. A node's earlier nesting is undone first.
    /// </summary>
    internal static IReadOnlyList<ExplorerNode> Nest(IReadOnlyList<ExplorerNode> files, FileNestingMode nesting, IReadOnlyDictionary<string, string>? links)
    {
        if (nesting == FileNestingMode.Off || files.Count < 2) return files;
        var plan = FileNestingRules.Plan(files.Select(file => file.Name), nesting, links);
        if (plan.Parents.Count == 0) return files;
        var byName = new Dictionary<string, ExplorerNode>(files.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files) byName.TryAdd(file.Name, file);
        var top = new List<ExplorerNode>(files.Count - plan.Parents.Count);
        foreach (var file in files)
        {
            if (plan.ParentOf(file.Name) is { } parent && byName.TryGetValue(parent, out var owner)) owner.Children.Add(file);
            else top.Add(file);
        }
        return top;
    }

    /// <summary>
    /// The matching files and, for each, the files it nests under, which a filtered tree shows around it. Only folders
    /// with a match are planned.
    /// </summary>
    private static string[] WithNestingParents(string[] matches, string[] all, FileNestingMode nesting, FileNestingLinks links)
    {
        if (nesting == FileNestingMode.Off || matches.Length == 0) return matches;
        var folders = matches.Select(System.IO.Path.GetDirectoryName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shown = new HashSet<string>(matches, StringComparer.OrdinalIgnoreCase);
        foreach (var folder in all.Where(path => System.IO.Path.GetDirectoryName(path) is { } directory && folders.Contains(directory)).GroupBy(System.IO.Path.GetDirectoryName, StringComparer.OrdinalIgnoreCase))
        {
            var plan = FileNestingRules.Plan(folder.Select(System.IO.Path.GetFileName).OfType<string>(), nesting, links.InFolder(System.IO.Path.GetFullPath(folder.Key!)));
            if (plan.Parents.Count == 0) continue;
            foreach (var match in matches.Where(match => string.Equals(System.IO.Path.GetDirectoryName(match), folder.Key, StringComparison.OrdinalIgnoreCase)))
                foreach (var ancestor in plan.AncestorsOf(System.IO.Path.GetFileName(match)))
                    shown.Add(System.IO.Path.Combine(folder.Key!, ancestor));
        }
        return shown.Count == matches.Length ? matches : [.. shown];
    }

    /// <summary>True when the node with key <paramref name="selected"/> is nested, at any depth, under <paramref name="file"/>; it is selected and the files between are expanded.</summary>
    private static bool RevealNested(ExplorerNode file, string selected)
    {
        foreach (var nested in file.Children)
        {
            if (nested.Key == selected) { nested.IsSelected = true; return true; }
            if (RevealNested(nested, selected)) { nested.IsExpanded = true; return true; }
        }
        return false;
    }

    /// <summary>
    /// Places a file that has just appeared in a folder node already shown: under the file it belongs to when there is
    /// one, and with the files already there that belong under it moved beneath it. Only this folder is looked at, and
    /// only by the naming rules: the project file's links are read again when the model catches up. False when the new
    /// file stands on its own, and the caller puts it among the folder's files.
    /// </summary>
    internal static bool NestAmong(ExplorerNode folder, ExplorerNode file, FileNestingMode nesting)
    {
        if (nesting == FileNestingMode.Off || file.IsFolder) return false;
        var files = new Dictionary<string, ExplorerNode>(StringComparer.OrdinalIgnoreCase);
        void Collect(IEnumerable<ExplorerNode> level) { foreach (var node in level) if (node.Kind == ExplorerNodeKind.File && files.TryAdd(node.Name, node)) Collect(node.Children); }
        Collect(folder.Children);
        files.Remove(file.Name);
        string? Find(string name) => name.Equals(file.Name, StringComparison.OrdinalIgnoreCase) ? file.Name : files.TryGetValue(name, out var node) ? node.Name : null;
        foreach (var sibling in folder.Children.Where(child => child.Kind == ExplorerNodeKind.File && !ReferenceEquals(child, file)).ToArray())
            if (FileNestingRules.ParentByRules(sibling.Name, Find, nesting) is { } parent && parent.Equals(file.Name, StringComparison.OrdinalIgnoreCase))
            {
                folder.Children.Remove(sibling);
                InsertByName(file.Children, sibling);
            }
        if (FileNestingRules.ParentByRules(file.Name, Find, nesting) is not { } owner || !files.TryGetValue(owner, out var ownerNode)) return false;
        InsertByName(ownerNode.Children, file);
        return true;
    }

    /// <summary>Adds a nested file among its parent's nested files, in name order.</summary>
    internal static void InsertByName(IList<ExplorerNode> children, ExplorerNode node)
    {
        var index = 0;
        while (index < children.Count && string.Compare(children[index].Name, node.Name, StringComparison.OrdinalIgnoreCase) < 0) index++;
        children.Insert(index, node);
    }
}
