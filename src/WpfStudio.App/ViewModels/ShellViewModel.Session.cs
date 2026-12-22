using System.ComponentModel;
using System.IO;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Session;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The tabs each workspace and Git branch had, brought back when the workspace opens (<see cref="SessionCoordinator"/>). The shell
/// tells it what it already announces: the workspace changing, the operation that loaded it ending, tabs opening, closing and coming to
/// the front, the window's layout coming back at start-up and being saved as WpfStudio closes, and the Git pane changing the repository.
/// </summary>
public sealed partial class ShellViewModel : ISessionHost
{
    private object? _sessionClosedTop;

    /// <summary>Reopening the last session's tabs, its settings and the question asked after a branch switch.</summary>
    public SessionCoordinator Session { get; private set; } = null!;

    private void InitializeSession()
    {
        Session = new(this, _paths.DataDirectory);
        // The list of every file's tab, which follows the editors and the images as they open and close.
        _openTabs.CollectionChanged += (_, change) => Session.TabsChanged(change);
        PropertyChanged += SessionShellChanged;
        // An image coming to the front from another image or from a tool pane changes no editor, so nothing above reports it.
        Images.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ImageDocumentsViewModel.Active) && Images.Active is not null) Session.ActiveTabChanged();
        };
        LayoutRestoreRequested += Session.StartupFinished;
        // Raised as WpfStudio closes, once unsaved documents were dealt with and while the tabs are still open (and by Save current layout).
        LayoutSaveRequested += Session.Closing;
        Features.Git.RepositoryChanged += Session.HeadMayHaveChanged;
    }

    private void SessionShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Workspace)) Session.WorkspaceChanged(Workspace?.Path, IsBusy);
        else if (args.PropertyName == nameof(IsBusy)) Session.BusyChanged(IsBusy);
        else if (args.PropertyName == nameof(ActiveDocument)) Session.ActiveTabChanged();
    }

    private IEnumerable<PaletteEntry> SessionCommands()
    {
        yield return Command("Window", "Reopen last session's tabs", Session.ReopenLastSessionCommand, icon: "Restart", detail: "The tabs this solution had open, where their carets were");
        yield return Command("Window", "Forget this workspace's saved tabs", Session.ForgetSavedTabsCommand, icon: "Trash", detail: "On every branch; the tabs are remembered again once you open, close or switch a tab");
        if (!Session.HasOffer) yield break;
        yield return Command("Window", "Reopen this branch's tabs", Session.ReopenBranchTabsCommand, icon: "Git", detail: Session.OfferText + " Tabs with unsaved changes and pinned tabs stay open.");
        yield return Command("Window", "Keep current tabs", Session.KeepCurrentTabsCommand, icon: "Git", detail: "Remember the tabs open now for " + (Session.Branch ?? "this detached HEAD"));
    }

    bool ISessionHost.IsInitialized => _initialized;
    bool ISessionHost.IsDisposed => _disposed;
    IUiDispatcher ISessionHost.Dispatcher => _dispatcher;
    CancellationToken ISessionHost.Lifetime => _lifetime.Token;
    Task<DocumentState?> ISessionHost.PrefetchAsync(string path, CancellationToken token) => DocumentSessions.PrefetchDocumentAsync(path, token);
    void ISessionHost.AddDocument(DocumentState state) => AddDocument(state);

    void ISessionHost.ReleasePrefetched(DocumentState state)
    {
        if (!Documents.Any(document => ReferenceEquals(document.State, state))) _store.Close(state);
    }

    IReadOnlyList<IDocumentTab> ISessionHost.Tabs => _openTabs;
    IDocumentTab? ISessionHost.ActiveTab => ActiveTab;
    void ISessionHost.Activate(IDocumentTab tab) => ActivateTab(tab);

    bool ISessionHost.AddImage(string path)
    {
        if (FileTypes.For(path).Opening != FileOpening.Image) return false;
        // A file deleted since it was found is only counted as gone, by the restore that asked for it.
        Images.OpenAsync(path).Forget(fault =>
        {
            if (fault is not FileNotFoundException) ReportBackgroundFault(fault);
        });
        return true;
    }

    Task<bool> ISessionHost.CloseTabAsync(IDocumentTab tab)
    {
        if (tab is EditorViewModel document) return CloseDocumentAsync(document);
        if (tab is ImageDocumentViewModel image) CloseImage(image);
        return Task.FromResult(true);
    }

    void ISessionHost.Pin(IDocumentTab tab)
    {
        tab.IsPinned = true;
        KeepPinnedFirst();
        SavePinsAsync(except: null).Forget(ReportBackgroundFault);
    }

    bool ISessionHost.IsClosingByHand(string path)
    {
        // The newest entry of the closed-tab stack, if it is new since the last tab left: a tab closed on its own is pushed just before
        // it leaves the list, and one that closes with its workspace is not pushed at all.
        var top = _closedTabs.Count > 0 ? _closedTabs.Items[0] : null;
        var byHand = top is not null && !ReferenceEquals(top, _sessionClosedTop) && top.Path.Equals(path, StringComparison.OrdinalIgnoreCase);
        _sessionClosedTop = top;
        return byHand;
    }

    void ISessionHost.ReportBackgroundFault(Exception fault) => ReportBackgroundFault(fault);
}
