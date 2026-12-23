namespace WpfStudio.App.ViewModels;

/// <summary>
/// The solution folders of a .sln or .slnx, which group its projects as Visual Studio shows them. They exist in the solution
/// file only: a folder on disk can have the same name, but need not be there.
/// </summary>
public sealed partial class ExplorerNode
{
    /// <summary>The folder's name after those of the folders around it, such as <c>src/Tools</c>; null for any other node.</summary>
    private string? _solutionFolder;

    public bool IsSolutionFolder => Kind == ExplorerNodeKind.SolutionFolder;

    /// <summary>The solution or one of its folders: what is below it are projects and more folders, built with the node itself.</summary>
    internal bool HoldsProjects => Kind is ExplorerNodeKind.Solution or ExplorerNodeKind.SolutionFolder;

    /// <summary>
    /// The projects under the solution folders they are in: folders first, by name, then the projects in no folder, in the order
    /// given. Pinned projects stay at the top, outside their folders. A folder without any of the projects is left out.
    /// </summary>
    /// <param name="folders">The solution folder of each project that is in one, by project path.</param>
    private static IReadOnlyList<ExplorerNode> InSolutionFolders(IReadOnlyList<ExplorerNode> projects, IReadOnlyDictionary<string, string>? folders)
    {
        if (folders is not { Count: > 0 })
            return projects;
        // The solution file and MSBuild can write the same path in different case.
        var folderOf = new Dictionary<string, string>(folders, StringComparer.OrdinalIgnoreCase);
        var others = projects.Where(project => !project.IsPinned)
            .Select(project => (project, folderOf.GetValueOrDefault(project.Path, "").Split('/', StringSplitOptions.RemoveEmptyEntries)))
            .ToArray();
        return [.. projects.Where(project => project.IsPinned), .. FolderLevel(others, "", 0)];
    }

    private static IEnumerable<ExplorerNode> FolderLevel(IReadOnlyCollection<(ExplorerNode Project, string[] Folders)> projects, string parent, int depth)
    {
        var folders = projects.Where(entry => entry.Folders.Length > depth)
            .GroupBy(entry => entry.Folders[depth], StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var group in folders)
        {
            var folder = new ExplorerNode(group.Key, "", ExplorerNodeKind.SolutionFolder)
            {
                _solutionFolder = parent + group.Key,
                IsExpanded = true
            };
            foreach (var child in FolderLevel(group.ToArray(), folder._solutionFolder + "/", depth + 1))
                folder.Children.Add(child);
            yield return folder;
        }
        foreach (var (project, inFolders) in projects)
        {
            if (inFolders.Length == depth)
                yield return project;
        }
    }

    private static bool HoldsSelection(ExplorerNode node) => node.Children.Any(child => child.IsSelected || HoldsSelection(child));
}
