using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Menus;
using WpfStudio.Extensions.Translation;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// The frames around the windows of extensions.
/// </summary>
/// <param name="panes">The panes of WpfStudio's window.</param>
/// <param name="dialogs">Knows the window that dialogs belong to.</param>
/// <param name="registry">What extensions add to the window.</param>
/// <param name="messenger">Told of new frames, and of a page of options that is to be shown.</param>
public sealed class WindowFrames(IIdePanes panes, IIdeDialogs dialogs, IContributionRegistry registry, IMessenger messenger) : IPackageHost
{
    private readonly Dictionary<string, WindowFrame> _frames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, Package> _owners = [];

    /// <inheritdoc/>
    public System.Windows.Window? OwnerWindow => dialogs.OwnerWindow as System.Windows.Window;

    /// <summary>
    /// The frames of all windows that were opened.
    /// </summary>
    internal IReadOnlyList<WindowFrame> All => [.. _frames.Values];

    /// <summary>
    /// Finds the frame of a window by the window's id.
    /// </summary>
    /// <param name="window">The window's id.</param>
    /// <param name="create">Whether to open the window when it hasn't been.</param>
    /// <returns>The frame, or null.</returns>
    public IVsWindowFrame? Find(Guid window, bool create)
    {
        if (_frames.TryGetValue(PaneIds.Of(window), out var frame))
        {
            return frame;
        }

        if (create && _owners.TryGetValue(window, out var owner))
        {
            owner.CreateToolWindowCore(window, 0);
        }

        return _frames.GetValueOrDefault(PaneIds.Of(window));
    }

    /// <summary>
    /// Finds the frame of a window that was opened.
    /// </summary>
    /// <param name="pane">The id of the window's pane.</param>
    /// <returns>The frame, or null.</returns>
    internal WindowFrame? Find(string pane) => _frames.GetValueOrDefault(pane);

    /// <summary>
    /// Remembers which windows a package can open.
    /// </summary>
    /// <param name="package">The package.</param>
    public void Add(Package package)
    {
        foreach (var tool in PackageAttributes.ToolWindows(package.GetType()))
        {
            _owners[tool.ToolType.GUID] = package;
        }
    }

    IVsWindowFrame IPackageHost.FrameFor(Package package, WindowPane pane, int id)
    {
        var paneId = PaneIds.Of(pane.GetType().GUID, id);
        var title = (pane as ToolWindowPane)?.Caption ?? (package as AsyncPackage)?.TitleOf(pane.GetType(), id) ?? "";
        var frame = new WindowFrame(panes, pane, paneId);
        _frames[paneId] = frame;
        if (id > 0)
        {
            AddInstance(pane, paneId, title);
        }

        if (title.Length > 0)
        {
            panes.SetTitle(paneId, title);
        }

        if (pane is ToolWindowPane { ToolBar: { } toolbar })
        {
            panes.SetToolbar(paneId, new CommandKey(toolbar.Guid, toolbar.ID).ToString());
        }

        messenger.Send(new FrameCreatedMessage(frame));

        return frame;
    }

    void IPackageHost.ShowOptionsPage(Type optionsPageType) => messenger.Send(new ShowOptionsPageMessage(optionsPageType.GUID.ToString("D")));

    // The extension's files name only the first window of a kind; the others come into being while it runs.
    private void AddInstance(WindowPane pane, string id, string title)
    {
        if (registry.FindPane(id) is null && registry.FindPane(PaneIds.Of(pane.GetType().GUID)) is { } first)
        {
            registry.Add(new ContributionSet { Panes = [new ContributedPane(id, title.Length > 0 ? title : first.Title, first.Owner, first.Side, new OpenedPaneHandler(pane))] });
        }
    }
}
