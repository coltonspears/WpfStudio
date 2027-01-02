using System.ComponentModel;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// The open solution as an item, above its projects.
/// </summary>
/// <param name="items">Gives the items of the projects.</param>
/// <param name="projects">The projects.</param>
/// <param name="solution">The solution.</param>
/// <param name="hierarchy">The object of the solution that extensions know.</param>
internal sealed class SolutionItem(HierarchyItemManager items, IOpenProjects projects, IdeSolution solution, IVsHierarchy hierarchy) : IVsHierarchyItem, IVsHierarchyItemIdentity
{
    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc/>
    public event PropertyChangingEventHandler? PropertyChanging;

    /// <inheritdoc/>
    public string CanonicalName => solution.Path;

    /// <inheritdoc/>
    public string Text => solution.Name;

    /// <inheritdoc/>
    public IVsHierarchyItem? Parent => null;

    /// <inheritdoc/>
    public IEnumerable<IVsHierarchyItem> Children => [.. projects.All.Select(items.Of)];

    /// <inheritdoc/>
    public bool AreChildrenRealized => true;

    /// <inheritdoc/>
    public IVsHierarchyItemIdentity HierarchyIdentity => this;

    /// <inheritdoc/>
    public bool IsBold { get; set; }

    /// <inheritdoc/>
    public bool IsCut { get; set; }

    /// <inheritdoc/>
    public bool IsDisposed { get; private set; }

    /// <inheritdoc/>
    public IVsHierarchy Hierarchy => hierarchy;

    /// <inheritdoc/>
    public uint ItemID => VSConstants.VSITEMID_ROOT;

    /// <inheritdoc/>
    public IVsHierarchy NestedHierarchy => hierarchy;

    /// <inheritdoc/>
    public uint NestedItemID => VSConstants.VSITEMID_ROOT;

    /// <inheritdoc/>
    public bool IsNestedItem => false;

    /// <inheritdoc/>
    public bool IsRoot => true;

    /// <summary>
    /// Tells whoever holds the item that the solution is closed.
    /// </summary>
    public void Remove()
    {
        PropertyChanging?.Invoke(this, new PropertyChangingEventArgs(nameof(IsDisposed)));
        IsDisposed = true;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDisposed)));
    }
}
