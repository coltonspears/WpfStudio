using Microsoft.Internal.VisualStudio.PlatformUI;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// Finds the items of the open solution that rows of the tree stand for.
/// </summary>
/// <param name="items">The items.</param>
/// <param name="solution">The solution.</param>
/// <param name="projects">Its projects.</param>
internal sealed class RowItems(IVsHierarchyItemManager items, SolutionService solution, IOpenProjects projects) : IRowItems
{
    /// <inheritdoc/>
    public IVsHierarchyItem? ItemOf(ExplorerItem row)
    {
        if (row.Kind == ExplorerItemKind.Solution)
        {
            return Find(solution.Interface, VSConstants.VSITEMID_ROOT);
        }

        var project = projects.All.FirstOrDefault(project => project.Project.Path.Equals(row.ProjectPath ?? row.Path, StringComparison.OrdinalIgnoreCase));
        var id = row.Kind == ExplorerItemKind.Project ? VSConstants.VSITEMID_ROOT : project?.Tree.Find(row.Path)?.Id;

        return project is not null && id is { } found ? Find(project.Interface, found) : null;
    }

    /// <inheritdoc/>
    public ExplorerItem? RowOf(IVsHierarchyItem item)
    {
        var identity = item.HierarchyIdentity;
        if (HierarchyUtilities.IsSolutionNode(identity))
        {
            return new ExplorerItem(ExplorerItemKind.Solution, item.CanonicalName);
        }

        if (projects.Find(identity.NestedHierarchy) is not { } project || project.Tree.Find(identity.NestedItemID) is not { } node)
        {
            return null;
        }

        return new ExplorerItem(
            node.Kind switch
            {
                ItemKind.Root   => ExplorerItemKind.Project,
                ItemKind.Folder => ExplorerItemKind.Folder,
                _               => ExplorerItemKind.File
            },
            node.Path,
            project.Project.Path);
    }

    private IVsHierarchyItem? Find(IVsHierarchy hierarchy, uint id) => items.TryGetHierarchyItem(hierarchy, id, out var item) ? item : null;
}
