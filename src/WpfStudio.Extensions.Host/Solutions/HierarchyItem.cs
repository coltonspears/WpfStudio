using System.ComponentModel;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// A project, folder or file as an object.
/// </summary>
/// <param name="items">Gives the items around it.</param>
/// <param name="project">The project.</param>
/// <param name="node">The item.</param>
internal sealed class HierarchyItem(HierarchyItemManager items, ProjectObject project, ProjectNode node) : IVsHierarchyItem, IVsHierarchyItemIdentity
{
    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc/>
    public event PropertyChangingEventHandler? PropertyChanging;

    /// <inheritdoc/>
    public string CanonicalName => node.Path;

    /// <inheritdoc/>
    public string Text => node.Name;

    /// <inheritdoc/>
    public IVsHierarchyItem? Parent => Now.Parent is { } parent ? items.Of(project, parent) : items.Top();

    /// <inheritdoc/>
    public IEnumerable<IVsHierarchyItem> Children => [.. Now.Children.Select(child => items.Of(project, child))];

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
    public IVsHierarchy Hierarchy => project.Interface;

    /// <inheritdoc/>
    public uint ItemID => node.Id;

    /// <inheritdoc/>
    public IVsHierarchy NestedHierarchy => project.Interface;

    /// <inheritdoc/>
    public uint NestedItemID => node.Id;

    /// <inheritdoc/>
    public bool IsNestedItem => false;

    /// <inheritdoc/>
    public bool IsRoot => node.Kind == ItemKind.Root;

    // A project that changes makes its tree anew. What an item is stays the same, but not what is around it.
    private ProjectNode Now => project.Tree.Find(node.Id) ?? node;

    /// <summary>
    /// Tells whoever holds the item that it is gone.
    /// </summary>
    public void Remove()
    {
        PropertyChanging?.Invoke(this, new PropertyChangingEventArgs(nameof(IsDisposed)));
        IsDisposed = true;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDisposed)));
    }
}
