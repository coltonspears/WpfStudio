using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Keeps the objects of projects in step with the open solution, and tells extensions what opens and closes.
/// </summary>
internal sealed class OpenProjects : ObservableRecipient, IOpenProjects, IRecipient<SolutionChangedMessage>, IRecipient<IdeStateChangedMessage>
{
    private readonly ProjectServices _services;
    private List<ProjectObject> _projects = [];
    private string? _folder;

    /// <summary>
    /// Takes over the projects that are open already.
    /// </summary>
    /// <param name="services">What the objects need.</param>
    /// <param name="messenger">Tells when the solution changes.</param>
    public OpenProjects(ProjectServices services, IMessenger messenger)
        : base(messenger)
    {
        _services = services;
        _projects = services.Workspace.Solution is { } solution ? Merge(solution) : [];
        IsActive = true;
    }

    /// <inheritdoc/>
    public IReadOnlyList<ProjectObject> All => _projects;

    /// <inheritdoc/>
    public SolutionNotifier Notifier { get; } = new();

    /// <inheritdoc/>
    public ProjectObject? Find(IVsHierarchy? hierarchy) => (hierarchy as IPartialObject)?.Target as ProjectObject;

    /// <inheritdoc/>
    public ProjectObject? OwnerOf(string path) => _projects.Find(project => project.Tree.Find(path) is not null);

    /// <inheritdoc/>
    public ItemPlace PlaceOf(string? path)
    {
        var project = path is null ? null : OwnerOf(path);

        return new ItemPlace(project?.Interface, project is null || path is null ? VSConstants.VSITEMID_NIL : project.Tree.Find(path)?.Id ?? VSConstants.VSITEMID_NIL);
    }

    /// <inheritdoc/>
    public void Receive(SolutionChangedMessage message)
    {
        var isSame = message.Before is { } before && message.After is { } after && before.Path.Equals(after.Path, StringComparison.OrdinalIgnoreCase);
        if (isSame && message.After is { } changed)
        {
            Update(changed);

            return;
        }

        if (message.Before is not null)
        {
            Close();
        }

        if (message.After is { } opened)
        {
            Open(opened);
        }
    }

    /// <inheritdoc/>
    public void Receive(IdeStateChangedMessage message)
    {
        var folder = message.State.Folder;
        if (string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (_folder is { } closed)
        {
            Notifier.FolderClosed(closed);
        }

        _folder = folder;
        if (folder is not null)
        {
            Notifier.FolderOpened(folder);
        }
    }

    private void Close()
    {
        Notifier.SolutionClosing(_projects);
        _projects = [];
        Notifier.SolutionClosed();
    }

    private void Open(IdeSolution solution)
    {
        Notifier.SolutionOpening(solution.Path);
        _projects = Merge(solution);
        foreach (var project in _projects)
        {
            Notifier.ProjectOpened(project);
        }

        Notifier.SolutionOpened();
    }

    private void Update(IdeSolution solution)
    {
        var before = _projects;
        var after = Merge(solution);
        foreach (var gone in before.Except(after))
        {
            Notifier.ProjectClosing(gone);
        }

        _projects = after;
        foreach (var project in after)
        {
            if (!before.Contains(project))
            {
                Notifier.ProjectOpened(project);
            }
        }
    }

    private List<ProjectObject> Merge(IdeSolution solution)
    {
        var ids = new SolutionFile(solution);
        var merged = new List<ProjectObject>();
        foreach (var project in solution.Projects)
        {
            var known = _projects.Find(item => item.Project.Path.Equals(project.Path, StringComparison.OrdinalIgnoreCase));
            merged.Add(known ?? new ProjectObject(project, ids.IdOf(project.Path), _services));
            if (known?.Update(project) is { } change)
            {
                Messenger.Send(change);
            }
        }

        return merged;
    }
}
