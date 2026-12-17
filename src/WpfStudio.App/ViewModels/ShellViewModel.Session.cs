using System.ComponentModel;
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
        Documents.CollectionChanged += (_, change) => Session.DocumentsChanged(change);
        PropertyChanged += SessionShellChanged;
        LayoutRestoreRequested += Session.StartupFinished;
        // Raised as WpfStudio closes, once unsaved documents were dealt with and while the tabs are still open (and by Save current layout).
        LayoutSaveRequested += Session.Closing;
        Features.Git.RepositoryChanged += Session.HeadMayHaveChanged;
    }

    private void SessionShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Workspace)) Session.WorkspaceChanged(Workspace?.Path, IsBusy);
        else if (args.PropertyName == nameof(IsBusy)) Session.BusyChanged(IsBusy);
        else if (args.PropertyName == nameof(ActiveDocument)) Session.ActiveDocumentChanged();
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
    void ISessionHost.ReleasePrefetched(DocumentState state) { if (!Documents.Any(document => ReferenceEquals(document.State, state))) _store.Close(state); }
    Task<bool> ISessionHost.CloseDocumentAsync(EditorViewModel document) => CloseDocumentAsync(document);
    void ISessionHost.Pin(EditorViewModel document)
    {
        document.IsPinned = true;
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
