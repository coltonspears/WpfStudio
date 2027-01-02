using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Gives the solution and the items of its projects as objects, and always the same object for the same item.
/// </summary>
internal sealed class HierarchyItemManager : ObservableRecipient, IVsHierarchyItemManager, IRecipient<ProjectFilesChangedMessage>, IRecipient<SolutionChangedMessage>
{
    private readonly IOpenProjects _projects;
    private readonly IIdeWorkspace _workspace;
    private readonly SolutionService _solution;
    private readonly Dictionary<ProjectObject, Dictionary<uint, HierarchyItem>> _items = [];
    private SolutionItem? _top;

    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="projects">The projects.</param>
    /// <param name="workspace">The open solution.</param>
    /// <param name="solution">The same as extensions see it.</param>
    /// <param name="messenger">Tells of files that come and go.</param>
    public HierarchyItemManager(IOpenProjects projects, IIdeWorkspace workspace, SolutionService solution, IMessenger messenger)
        : base(messenger)
    {
        _projects = projects;
        _workspace = workspace;
        _solution = solution;
        IsActive = true;
    }

    /// <inheritdoc/>
    public event EventHandler<HierarchyItemEventArgs>? AfterInvalidateItems
    {
        // Nothing is ever read again as a whole: what came and went is always known.
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public event EventHandler<HierarchyItemEventArgs>? OnItemAdded;

    /// <inheritdoc/>
    public bool IsChangingItems { get; private set; }

    /// <inheritdoc/>
    public IVsHierarchyItem GetHierarchyItem(IVsHierarchy hierarchy, uint itemId) =>
        TryGetHierarchyItem(hierarchy, itemId, out var item) ? item : throw new ArgumentException("The solution has no such item.", nameof(itemId));

    /// <inheritdoc/>
    public bool TryGetHierarchyItem(IVsHierarchy hierarchy, uint itemId, [NotNullWhen(true)] out IVsHierarchyItem? item)
    {
        if (itemId == VSConstants.VSITEMID_ROOT && ReferenceEquals(hierarchy, _solution.Interface))
        {
            item = Top();
        }
        else
        {
            item = _projects.Find(hierarchy) is { } project && project.Tree.Find(itemId) is { } node ? Of(project, node) : null;
        }

        return item is not null;
    }

    /// <inheritdoc/>
    public bool TryGetHierarchyItemIdentity(IVsHierarchy hierarchy, uint itemId, [NotNullWhen(true)] out IVsHierarchyItemIdentity? identity)
    {
        identity = TryGetHierarchyItem(hierarchy, itemId, out var item) ? item.HierarchyIdentity : null;

        return identity is not null;
    }

    /// <inheritdoc/>
    public void Receive(ProjectFilesChangedMessage message)
    {
        IsChangingItems = true;
        if (_items.TryGetValue(message.Project, out var known))
        {
            foreach (var node in message.Removed)
            {
                if (known.Remove(node.Id, out var gone))
                {
                    gone.Remove();
                }
            }
        }

        IsChangingItems = false;
        foreach (var node in message.Added)
        {
            OnItemAdded?.Invoke(this, new HierarchyItemEventArgs(Of(message.Project, node)));
        }
    }

    /// <inheritdoc/>
    public void Receive(SolutionChangedMessage message)
    {
        if (_top is { } top && !top.CanonicalName.Equals(message.After?.Path, StringComparison.OrdinalIgnoreCase))
        {
            _top = null;
            top.Remove();
        }

        foreach (var (project, items) in _items.Where(known => !IsOpen(known.Key, message.After)).ToList())
        {
            _items.Remove(project);
            foreach (var item in items.Values)
            {
                item.Remove();
            }
        }
    }

    /// <summary>
    /// The solution. Null while none is open.
    /// </summary>
    public SolutionItem? Top() => _top ??= _workspace.Solution is { } solution ? new SolutionItem(this, _projects, solution, _solution.Interface) : null;

    /// <summary>
    /// The object for a project itself.
    /// </summary>
    /// <param name="project">The project.</param>
    public HierarchyItem Of(ProjectObject project) => Of(project, project.Tree.Root);

    /// <summary>
    /// The object for an item.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="node">The item.</param>
    public HierarchyItem Of(ProjectObject project, ProjectNode node)
    {
        if (!_items.TryGetValue(project, out var known))
        {
            known = [];
            _items[project] = known;
        }

        if (!known.TryGetValue(node.Id, out var item))
        {
            item = new HierarchyItem(this, project, node);
            known[node.Id] = item;
        }

        return item;
    }

    private static bool IsOpen(ProjectObject project, IdeSolution? solution) =>
        solution?.Projects.Any(open => open.Path.Equals(project.Project.Path, StringComparison.OrdinalIgnoreCase)) == true;
}
