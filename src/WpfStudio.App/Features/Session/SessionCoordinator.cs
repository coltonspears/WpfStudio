using System.Collections.Specialized;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Session;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.Session;

/// <summary>What reopening a workspace's tabs needs from the shell. Everything here is called on the UI thread.</summary>
internal interface ISessionHost
{
    /// <summary>The tab of every open file, images among the editors, in the order of the tabs.</summary>
    IReadOnlyList<IDocumentTab> Tabs { get; }
    /// <summary>The file tab in front; null while a tool pane is.</summary>
    IDocumentTab? ActiveTab { get; }
    void Activate(IDocumentTab tab);
    string Status { get; set; }
    /// <summary>True once the shell has started reading its settings at start-up; false in a shell that was never started.</summary>
    bool IsInitialized { get; }
    bool IsDisposed { get; }
    IUiDispatcher Dispatcher { get; }
    CancellationToken Lifetime { get; }
    /// <summary>Reads a file into a document off the UI thread without opening a tab; null when it cannot be read.</summary>
    Task<DocumentState?> PrefetchAsync(string path, CancellationToken token);
    /// <summary>Opens a tab for a document and makes it active, as opening a file does.</summary>
    void AddDocument(DocumentState state);
    /// <summary>Lets go of a document read by <see cref="PrefetchAsync"/> that no tab shows.</summary>
    void ReleasePrefetched(DocumentState state);
    /// <summary>
    /// Opens a tab for a file that opens as a picture and makes it active, as opening the file does; false for any other file.
    /// There is no document to read first: the tab is there at once, and its picture is read after it.
    /// </summary>
    bool AddImage(string path);
    Task<bool> CloseTabAsync(IDocumentTab tab);
    /// <summary>Pins a tab, keeps pinned tabs first and remembers the pin, as the tab menu does.</summary>
    void Pin(IDocumentTab tab);
    /// <summary>Whether the tab of <paramref name="path"/> is closing on its own (its close went through the closed-tab stack), rather than with its workspace.</summary>
    bool IsClosingByHand(string path);
    void ReportBackgroundFault(Exception fault);
}

/// <summary>
/// Remembers the tabs of each workspace, and of each Git branch in it, and brings them back: when the workspace opens, on demand from
/// Window › Reopen last session's tabs, and, offered rather than forced, when the branch changes while the workspace is open.
/// <para>
/// The shell's tab list is saved a second after it changes (a tab opened, closed or brought to the front), when the workspace's tabs
/// close with it, and when WpfStudio closes. Tabs that close with their workspace are told apart from tabs closed by hand because only
/// the latter go through the closed-tab stack: the first of them saves the list as it was, and nothing more is saved until a tab opens.
/// </para>
/// <para>
/// A tab is any file's tab. An editor's comes back with its caret and its scroll position; an image's has neither, and comes back in
/// its place among the others, pinned or in front as it was.
/// </para>
/// </summary>
public sealed partial class SessionCoordinator : ObservableObject
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);
    // A checkout touches HEAD more than once (lock file, rename); its last change is the one that counts.
    private static readonly TimeSpan HeadSettleDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan KeepSessionsFor = TimeSpan.FromDays(90);

    private readonly ISessionHost _host;
    private readonly SessionStore _store;
    private readonly SessionSettingsStore _settingsStore;
    private readonly Task _settingsLoaded;
    private readonly Dictionary<string, long> _lastActive = new(StringComparer.OrdinalIgnoreCase);
    private long _clock;
    private bool _applyingSettings, _settingsTouched, _pruned;

    private string? _workspace;           // the workspace whose tabs are remembered
    private string? _headFile;            // its Git HEAD, when it is in a repository
    private string? _branch;              // the branch it is on; null outside Git or on a detached HEAD
    private bool _openPending;            // the workspace changed while an operation held the shell; open when it ends
    private bool _startupDone, _openAfterStartup;
    private bool _tracking;               // tab changes are saved
    private bool _frozen;                 // the tabs are closing with the workspace: what was saved stays
    private bool _restoring;
    private bool _changedSinceOpen;
    private bool _forgotten;              // the saved tabs were forgotten: nothing is saved until a tab opens, closes or comes to the front
    private int _generation;
    private SessionRecord? _lastSession;  // what was saved before this workspace opened, for Reopen last session's tabs
    private SessionRecord? _offer;
    private CancellationTokenSource? _saveDelay, _restore, _headCheck;
    private SessionHeadWatcher? _watcher;
    private Task _branchCheck = Task.CompletedTask;

    internal SessionCoordinator(ISessionHost host, string dataDirectory)
    {
        _host = host;
        _store = new(dataDirectory);
        _settingsStore = new(dataDirectory);
        _settingsLoaded = LoadSettingsAsync();
        _settingsLoaded.Forget(host.ReportBackgroundFault);
        // The watcher holds the repository's folder open; a shell that is gone must let go of it.
        host.Lifetime.Register(() => Interlocked.Exchange(ref _watcher, null)?.Dispose());
    }

    /// <summary>Settings › Files and saving › Tabs: reopen a workspace's tabs when it opens.</summary>
    [ObservableProperty]
    public partial bool ReopenTabsOnOpen { get; set; } = true;

    /// <summary>Settings › Files and saving › Tabs: keep a set of tabs for each Git branch and offer it after a switch.</summary>
    [ObservableProperty]
    public partial bool KeepTabsPerBranch { get; set; } = true;

    /// <summary>The question asked after a branch switch, while it stands; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOffer))]
    public partial string OfferText { get; private set; } = "";

    public bool HasOffer => OfferText.Length > 0;
    /// <summary>The restore under way, or the last one; complete when there is none. For tests and for commands that wait for it.</summary>
    public Task Restoring { get; private set; } = Task.CompletedTask;
    /// <summary>The last write of a session; tests wait for it before reading what was saved.</summary>
    public Task Saving { get; private set; } = Task.CompletedTask;
    /// <summary>The branch the open workspace is on, as last read; null outside Git or on a detached HEAD.</summary>
    public string? Branch => _branch;
    /// <summary>The branch the session is kept under: none when sessions are not kept per branch.</summary>
    private string? KeyBranch => KeepTabsPerBranch ? _branch : null;

    partial void OnReopenTabsOnOpenChanged(bool value) => SettingChanged();
    partial void OnKeepTabsPerBranchChanged(bool value) => SettingChanged();

    private void SettingChanged()
    {
        if (_applyingSettings) return;
        _settingsTouched = true;
        if (!KeepTabsPerBranch) ClearOffer();
        _settingsStore.SaveAsync(new(ReopenTabsOnOpen, KeepTabsPerBranch), _host.Lifetime).Forget(_host.ReportBackgroundFault);
    }

    private async Task LoadSettingsAsync()
    {
        var settings = await Task.Run(() => _settingsStore.LoadAsync(_host.Lifetime));
        await _host.Dispatcher.InvokeAsync(() =>
        {
            // A choice made in Settings before the file was read is the newer one.
            if (_settingsTouched) return;
            _applyingSettings = true;
            try
            {
                ReopenTabsOnOpen = settings.ReopenTabs;
                KeepTabsPerBranch = settings.PerBranch;
            }
            finally
            {
                _applyingSettings = false;
            }
        });
    }

    // ------------------------------------------------------------------ What the shell reports

    /// <summary>The workspace changed: a new one is opening (its tabs come back once it has loaded), or it closed.</summary>
    internal void WorkspaceChanged(string? path, bool shellBusy)
    {
        // The same path again is a reload or a refreshed project model, unless the tabs closed with the workspace: it was opened again.
        if (string.Equals(path, _workspace, StringComparison.OrdinalIgnoreCase) && !_frozen) return;
        LeaveWorkspace();
        _workspace = path;
        _openPending = path is not null;
        if (_openPending && !shellBusy) BeginOpen();
    }

    /// <summary>The operation holding the shell ended: a workspace load is done, so the workspace is usable and its tabs can come back.</summary>
    internal void BusyChanged(bool busy)
    {
        if (!busy && _openPending) BeginOpen();
    }

    /// <summary>Start-up finished: the window's layout is back, and the tabs open at start-up are open.</summary>
    internal void StartupFinished()
    {
        _startupDone = true;
        if (!_openAfterStartup) return;
        _openAfterStartup = false;
        // After the layout's own handlers: the dock must hold its restored layout before tabs are added to it.
        _host.Dispatcher.Post(() =>
        {
            if (_workspace is { } workspace && !_host.IsDisposed) Restoring = Observed(OpenAsync(workspace, startup: true));
        });
    }

    internal void TabsChanged(NotifyCollectionChangedEventArgs change)
    {
        if (_restoring && change.Action == NotifyCollectionChangedAction.Remove && change.OldItems?.Count == 1 && change.OldItems[0] is IDocumentTab leaving && !ClosedByHand(leaving))
        {
            // The workspace is closing its tabs before the restore finished: no more of its tabs may open, and what was saved stays.
            _restore?.Cancel();
            _generation++;
            _restoring = false;
            _tracking = true;
            _frozen = true;
            return;
        }
        if (!_tracking || _restoring) return;
        if (change.Action == NotifyCollectionChangedAction.Remove && change.OldItems?.Count == 1 && change.OldItems[0] is IDocumentTab removed)
        {
            if (!ClosedByHand(removed))
            {
                // The workspace is closing its tabs (or an undone edit removed one): keep the list as it was before this one went.
                if (_frozen) return;
                var before = _host.Tabs.ToList();
                before.Insert(Math.Clamp(change.OldStartingIndex, 0, before.Count), removed);
                _frozen = true;
                CancelPendingSave();
                // While a branch's tabs are offered, the tabs open were saved for the branch left at the switch, and the offered ones
                // stay as they are, as at exit and when the workspace changes.
                if (!HasOffer && !_forgotten) SaveAsync(_workspace!, KeyBranch, Snapshot(before, _host.ActiveTab ?? removed)).Forget(_host.ReportBackgroundFault);
                return;
            }
        }
        if (_frozen)
        {
            if (change.Action != NotifyCollectionChangedAction.Add) return;
            _frozen = false;
        }
        _changedSinceOpen = true;
        _forgotten = false;
        ScheduleSave();
    }

    internal void ActiveTabChanged()
    {
        if (_restoring || _host.ActiveTab is not { } active) return;
        _lastActive[active.ContentId] = ++_clock;
        if (!_tracking || _frozen) return;
        _changedSinceOpen = true;
        _forgotten = false;
        ScheduleSave();
    }

    /// <summary>WpfStudio is closing, after its unsaved documents were dealt with: the tabs and their carets are written before it goes.</summary>
    internal void Closing()
    {
        if (_workspace is null || !_tracking || _frozen || _restoring || HasOffer || _forgotten) return;
        // A workspace opened with nothing restored and nothing opened keeps what it had saved.
        if (_host.Tabs.Count == 0 && !_changedSinceOpen) return;
        CancelPendingSave();
        try
        {
            _store.Save(Record(_workspace, KeyBranch, Snapshot(_host.Tabs, _host.ActiveTab)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Git's HEAD may have changed (a checkout, from anywhere): look again once it has settled. Safe on any thread.</summary>
    internal void HeadMayHaveChanged() => _host.Dispatcher.Post(() =>
    {
        if (_host.IsDisposed || _headFile is null) return;
        _headCheck?.Cancel();
        _headCheck = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        CheckBranchLaterAsync(_headCheck.Token).Forget(_host.ReportBackgroundFault);
    });

    private async Task CheckBranchLaterAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(HeadSettleDelay, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await CheckBranchAsync();
    }

    // ------------------------------------------------------------------ Opening and leaving a workspace

    private void BeginOpen()
    {
        _openPending = false;
        // At start-up the shell reopens the files that were open after loading the workspace; the session follows them.
        if (_host.IsInitialized && !_startupDone)
        {
            _openAfterStartup = true;
            return;
        }
        if (_workspace is { } workspace) Restoring = Observed(OpenAsync(workspace, startup: false));
    }

    private async Task OpenAsync(string workspace, bool startup)
    {
        int generation = _generation;
        var token = RestartRestoreToken();
        var frontAtOpen = _host.ActiveTab;
        await _settingsLoaded;
        var headFile = await Task.Run(() => SessionGitHead.FindHeadFile(workspace), token);
        var branch = headFile is null ? null : await Task.Run(() => SessionGitHead.ReadBranch(headFile), token);
        if (generation != _generation) return;
        _headFile = headFile;
        _branch = branch;
        if (headFile is not null) _watcher = SessionHeadWatcher.Watch(headFile, HeadMayHaveChanged);
        _lastSession = await LoadAsync(workspace, KeyBranch, token);
        if (generation != _generation) return;
        // A command line that asks for a file as well as the workspace wants that file, not yesterday's tabs around it.
        bool reopen = ReopenTabsOnOpen && !(startup && SessionPlanner.AsksForMoreThanWorkspace(Environment.GetCommandLineArgs().Skip(1).ToArray(), ProjectDiscovery.IsWorkspaceFile));
        if (reopen && _lastSession is { } record) await RestoreAsync(record, replace: false, reportNothing: false, generation, token, openedMeanwhile: () => ReferenceEquals(_host.ActiveTab, frontAtOpen) ? null : _host.ActiveTab);
        if (generation != _generation) return;
        _tracking = true;
        _frozen = false;
        _changedSinceOpen = false;
    }

    /// <summary>The session of the workspace on a branch, or, for a branch never seen, the one of the workspace alone.</summary>
    private async Task<SessionRecord?> LoadAsync(string workspace, string? branch, CancellationToken token) =>
        await _store.LoadAsync(workspace, branch, token) ?? (branch is null ? null : await _store.LoadAsync(workspace, null, token));

    private void LeaveWorkspace()
    {
        // Tabs still open when the workspace goes (it was swapped under them) are the ones it had.
        if (_workspace is { } workspace && _tracking && !_frozen && !_restoring && !HasOffer && !_forgotten && _host.Tabs.Count > 0)
            SaveAsync(workspace, KeyBranch, Snapshot(_host.Tabs, _host.ActiveTab)).Forget(_host.ReportBackgroundFault);
        _generation++;
        CancelPendingSave();
        _restore?.Cancel();
        _restore = null;
        _headCheck?.Cancel();
        _headCheck = null;
        _watcher?.Dispose();
        _watcher = null;
        _headFile = null;
        _branch = null;
        _lastSession = null;
        _tracking = false;
        _frozen = false;
        _restoring = false;
        _openPending = false;
        _openAfterStartup = false;
        _forgotten = false;
        _lastActive.Clear();
        ClearOffer();
    }

    private CancellationToken RestartRestoreToken()
    {
        _restore?.Cancel();
        _restore = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        return _restore.Token;
    }

    // ------------------------------------------------------------------ Restoring

    /// <summary>
    /// Brings back the tabs of <paramref name="record"/>. The tabs up to the active one come back together, so the dock shows them in
    /// their order with the active one in front at once; the rest follow one at a time, each text read from disk off the UI thread, leaving
    /// whichever tab is in front where it is. With <paramref name="replace"/>, saved tabs that are not in the session close first.
    /// <paramref name="openedMeanwhile"/> gives the tab that came to the front since the workspace opened; it stays there.
    /// </summary>
    private async Task RestoreAsync(SessionRecord record, bool replace, bool reportNothing, int generation, CancellationToken token, Func<IDocumentTab?>? openedMeanwhile = null)
    {
        _restoring = true;
        try
        {
            var plan = await Task.Run(() => SessionPlanner.Plan(record, File.Exists), token);
            if (generation != _generation) return;
            foreach (var tab in record.Tabs)
                if (tab.LastActive > _lastActive.GetValueOrDefault(tab.Path)) _lastActive[tab.Path] = tab.LastActive;
            _clock = Math.Max(_clock, record.Tabs.Count == 0 ? 0 : record.Tabs.Max(tab => tab.LastActive));
            if (replace) await CloseTabsNotInAsync(plan, generation);
            if (generation != _generation) return;

            int missing = plan.Missing;
            int split = plan.ActiveIndex + 1;
            var first = plan.Tabs.Take(split).ToList();
            var states = await Task.WhenAll(first.Select(tab => Find(tab.Path) is null ? _host.PrefetchAsync(tab.Path, token) : Task.FromResult<DocumentState?>(null)));
            if (generation != _generation || token.IsCancellationRequested)
            {
                Release(states);
                return;
            }
            // Read before the saved tabs are added, because adding one brings it to the front.
            var opened = openedMeanwhile?.Invoke();
            IDocumentTab? front = null;
            for (int i = 0; i < first.Count; i++)
            {
                var shown = Show(first[i], states[i]);
                if (shown is null)
                {
                    missing++;
                    continue;
                }
                if (ReferenceEquals(first[i], plan.Active)) front = shown;
            }
            front = opened ?? front;
            if (front is not null)
            {
                _host.Activate(front);
                _lastActive[front.ContentId] = ++_clock;
            }

            foreach (var tab in plan.Tabs.Skip(split))
            {
                var open = Find(tab.Path);
                var state = open is null ? await _host.PrefetchAsync(tab.Path, token) : null;
                if (generation != _generation || token.IsCancellationRequested)
                {
                    Release([state]);
                    return;
                }
                var keep = _host.ActiveTab;
                if (Show(tab, state) is null)
                {
                    missing++;
                    continue;
                }
                if (keep is not null && !ReferenceEquals(keep, _host.ActiveTab) && _host.Tabs.Contains(keep)) _host.Activate(keep);
            }

            int reopened = plan.Tabs.Count(tab => Find(tab.Path) is not null);
            if (reportNothing || reopened > 0 || missing > 0) _host.Status = SessionPlanner.Message(reopened, missing);
        }
        catch (OperationCanceledException) when (generation != _generation || token.IsCancellationRequested) { }
        finally
        {
            if (generation == _generation) _restoring = false;
        }
    }

    /// <summary>The tab of a saved tab: the open one, or a new one for its document or its picture. Null when its file could not be read.</summary>
    private IDocumentTab? Show(SessionTab tab, DocumentState? state)
    {
        if (Find(tab.Path) is { } open)
        {
            if (state is not null && !(open is EditorViewModel shown && ReferenceEquals(shown.State, state))) _host.ReleasePrefetched(state);
            // A tab opened a moment ago (at start-up, the shell reopens the files) still has its caret at the start: put it where it was.
            if (open is EditorViewModel { State: { CaretOffset: 0, IsDirty: false } } editor) PlaceCaret(editor, tab);
            if (tab.IsPinned && !open.IsPinned) _host.Pin(open);
            return open;
        }
        if (state is not null) _host.AddDocument(state);
        else if (!_host.AddImage(tab.Path)) return null;
        if (Find(tab.Path) is not { } added) return null;
        if (added is EditorViewModel document) PlaceCaret(document, tab);
        if (tab.IsPinned && !added.IsPinned) _host.Pin(added);
        return added;
    }

    private static void PlaceCaret(EditorViewModel editor, SessionTab tab)
    {
        var offset = SessionPlanner.OffsetOf(editor.State.Content, tab.CaretLine, tab.CaretColumn);
        // The line and column are what the next save writes, even if the tab is never shown and its editor never reports them.
        editor.ReportCaret(Math.Max(1, tab.CaretLine), Math.Max(1, tab.CaretColumn), offset);
        editor.RestoreCaret(offset);
        if (tab.VerticalOffset > 0) editor.PendingScroll = tab.VerticalOffset;
    }

    /// <summary>Closes the tabs a branch's session does not have, except pinned tabs and tabs with unsaved changes, which never close here.</summary>
    private async Task CloseTabsNotInAsync(SessionRestorePlan plan, int generation)
    {
        var wanted = plan.Tabs.Select(tab => tab.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var tab in _host.Tabs.Where(tab => !wanted.Contains(tab.ContentId) && !tab.IsPinned && !IsDirty(tab)).ToArray())
        {
            if (generation != _generation) return;
            // Checked again at the moment of closing: an edit made while earlier tabs closed counts.
            if (IsDirty(tab) || !_host.Tabs.Contains(tab)) continue;
            await _host.CloseTabAsync(tab);
        }
    }

    /// <summary>Only an editor holds text that is not on disk yet; an image shows its file.</summary>
    private static bool IsDirty(IDocumentTab tab) => tab is EditorViewModel { State.IsDirty: true };

    private IDocumentTab? Find(string path) => _host.Tabs.FirstOrDefault(tab => tab.ContentId.Equals(path, StringComparison.OrdinalIgnoreCase));

    private void Release(IEnumerable<DocumentState?> states)
    {
        foreach (var state in states)
            if (state is not null) _host.ReleasePrefetched(state);
    }

    /// <summary>Restores a session the user asked for, then goes on remembering the tabs.</summary>
    private Task RestoreOnRequestAsync(SessionRecord record, bool replace)
    {
        int generation = _generation;
        var token = RestartRestoreToken();
        return Restoring = Observed(RunAsync());

        async Task RunAsync()
        {
            await RestoreAsync(record, replace, reportNothing: true, generation, token);
            if (generation != _generation) return;
            _tracking = true;
            _frozen = false;
            _changedSinceOpen = true;
            _forgotten = false;
            ScheduleSave();
        }
    }

    // ------------------------------------------------------------------ Branches

    /// <summary>
    /// Reads the branch again; after a switch, keeps the tabs open now as those of the branch left, and offers the tabs saved for the
    /// new branch when they differ and no tab has unsaved changes. Public for tests, which cannot wait for a file watcher.
    /// </summary>
    public Task CheckBranchAsync() => _branchCheck = CheckAfterAsync(_branchCheck);

    /// <summary>One check at a time: a check from the file watcher and one asked for meanwhile must not both act on the same switch.</summary>
    private async Task CheckAfterAsync(Task previous)
    {
        try
        {
            await previous;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException) { }
        await CheckBranchNowAsync();
    }

    private async Task CheckBranchNowAsync()
    {
        if (_workspace is not { } workspace || _headFile is not { } headFile) return;
        int generation = _generation;
        var branch = await Task.Run(() => SessionGitHead.ReadBranch(headFile));
        if (generation != _generation || branch == _branch) return;
        var left = KeyBranch;
        _branch = branch;
        OnPropertyChanged(nameof(Branch));
        if (!KeepTabsPerBranch) return;
        // A restore of the branch left must not go on filling the tabs of this one.
        _restore?.Cancel();
        if (_restoring)
        {
            _restoring = false;
            _generation++;
            generation = _generation;
        }
        else if (_tracking && !_frozen && !HasOffer && !_forgotten) SaveAsync(workspace, left, Snapshot(_host.Tabs, _host.ActiveTab)).Forget(_host.ReportBackgroundFault);
        CancelPendingSave();
        ClearOffer();
        var record = await _store.LoadAsync(workspace, branch);
        if (generation != _generation || branch != _branch) return;
        _lastSession = record;
        var plan = await Task.Run(() => SessionPlanner.Plan(record, File.Exists));
        if (generation != _generation || branch != _branch) return;
        _tracking = true;
        _frozen = false;
        bool differs = plan.Tabs.Count > 0 && !SessionPlanner.SameFiles(plan.Tabs.Select(tab => tab.Path), _host.Tabs.Select(tab => tab.ContentId));
        // Unsaved changes belong to the tabs open now; the question would only be about closing them, so it is not asked.
        if (!differs || _host.Tabs.Any(IsDirty))
        {
            _changedSinceOpen = true;
            ScheduleSave();
            return;
        }
        _offer = record;
        OfferText = SessionPlanner.Offer(branch, plan.Tabs.Count);
        _host.Status = OfferText + " Press Ctrl+Shift+P and choose Reopen this branch's tabs or Keep current tabs.";
    }

    private void ClearOffer()
    {
        _offer = null;
        OfferText = "";
    }

    // ------------------------------------------------------------------ Commands

    /// <summary>Window › Reopen last session's tabs: the tabs saved for this workspace (and branch), added to those open now.</summary>
    [RelayCommand]
    private Task ReopenLastSessionAsync()
    {
        if (_workspace is not { } workspace)
        {
            _host.Status = "Open a solution to reopen its tabs";
            return Task.CompletedTask;
        }
        return ReopenAsync();

        async Task ReopenAsync()
        {
            int generation = _generation;
            await Restoring;
            var record = _lastSession ?? await LoadAsync(workspace, KeyBranch, _host.Lifetime);
            if (generation != _generation) return;
            if (record is null || record.Tabs.Count == 0)
            {
                _host.Status = "No saved tabs for this solution";
                return;
            }
            ClearOffer();
            await RestoreOnRequestAsync(record, replace: false);
        }
    }

    /// <summary>The answer Reopen to the question after a branch switch: the branch's tabs, closing others that are saved and not pinned.</summary>
    [RelayCommand]
    private Task ReopenBranchTabsAsync()
    {
        if (_offer is not { } record)
        {
            _host.Status = "No other tabs are saved for this branch";
            return Task.CompletedTask;
        }
        ClearOffer();
        return RestoreOnRequestAsync(record, replace: true);
    }

    /// <summary>The answer Keep current tabs: the tabs open now become this branch's.</summary>
    [RelayCommand]
    private void KeepCurrentTabs()
    {
        if (!HasOffer) return;
        ClearOffer();
        _host.Status = "Kept the current tabs" + (_branch is null ? "" : " for " + _branch);
        _changedSinceOpen = true;
        ScheduleSave();
    }

    /// <summary>
    /// Deletes the tabs saved for this workspace on every branch. The tabs open now are not saved again, at exit or as the solution
    /// closes, until a tab is opened, closed or brought to the front.
    /// </summary>
    [RelayCommand]
    private async Task ForgetSavedTabsAsync()
    {
        if (_workspace is not { } workspace)
        {
            _host.Status = "Open a solution first";
            return;
        }
        CancelPendingSave();
        _forgotten = true;
        ClearOffer();
        _lastSession = null;
        int count = await Task.Run(() => _store.Forget(workspace));
        _host.Status = count == 0 ? "No saved tabs for this solution" : $"Forgot the saved tabs of {Path.GetFileName(workspace)}";
    }

    // ------------------------------------------------------------------ Saving

    private void ScheduleSave()
    {
        CancelPendingSave();
        if (_host.IsDisposed) return;
        _saveDelay = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        SaveLaterAsync(_saveDelay.Token).Forget(_host.ReportBackgroundFault);
    }

    private void CancelPendingSave()
    {
        _saveDelay?.Cancel();
        _saveDelay = null;
    }

    private async Task SaveLaterAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(SaveDelay, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await SaveNowAsync();
    }

    /// <summary>Writes the tabs as they are now, unless a restore or a question about a branch is under way. Public for tests.</summary>
    public Task SaveNowAsync()
    {
        CancelPendingSave();
        if (_workspace is not { } workspace || !_tracking || _frozen || _restoring || HasOffer || _forgotten || _host.IsDisposed) return Task.CompletedTask;
        return SaveAsync(workspace, KeyBranch, Snapshot(_host.Tabs, _host.ActiveTab));
    }

    private Task SaveAsync(string workspace, string? branch, IReadOnlyList<SessionTab> tabs)
    {
        if (!_pruned)
        {
            _pruned = true;
            Task.Run(() => _store.Prune(DateTime.UtcNow, KeepSessionsFor)).Forget(_host.ReportBackgroundFault);
        }
        return Saving = _store.SaveAsync(Record(workspace, branch, tabs));
    }

    private static SessionRecord Record(string workspace, string? branch, IReadOnlyList<SessionTab> tabs) => new(workspace, branch, DateTimeOffset.UtcNow, tabs);

    /// <summary>
    /// The tabs in their order. With no tab in front (a tool pane is), the one in front last counts as active. An image has no caret
    /// and nothing to scroll back to, so only its place, its pin and whether it was in front are kept.
    /// </summary>
    private IReadOnlyList<SessionTab> Snapshot(IReadOnlyList<IDocumentTab> tabs, IDocumentTab? active)
    {
        var saved = tabs.Where(tab => tab is not EditorViewModel { IsReadOnly: true }).ToList();
        if (active is null || !saved.Contains(active)) active = saved.OrderByDescending(tab => _lastActive.GetValueOrDefault(tab.ContentId)).FirstOrDefault();
        return saved.Select(tab =>
        {
            var document = tab as EditorViewModel;
            return new SessionTab(tab.ContentId, document?.State.CaretLine ?? 1, document?.State.CaretColumn ?? 1, document is null ? 0 : document.PendingScroll ?? document.ScrollOffset,
                tab.IsPinned, ReferenceEquals(tab, active), _lastActive.GetValueOrDefault(tab.ContentId));
        }).ToList();
    }

    /// <summary>A tab closed on its own goes onto the closed-tab stack just before it leaves the list; one that closes with its workspace does not.</summary>
    private bool ClosedByHand(IDocumentTab removed) => _host.IsClosingByHand(removed.ContentId);

    /// <summary>A restore nobody awaits but tests: a cancellation is its normal end, and a fault is reported like any background fault.</summary>
    private async Task Observed(Task work)
    {
        try
        {
            await work;
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            _host.ReportBackgroundFault(exception);
        }
    }
}
