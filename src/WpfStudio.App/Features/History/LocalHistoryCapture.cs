using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.History;

namespace WpfStudio.App.Features.History;

/// <summary>
/// Offers versions to the local history at the moments text could otherwise be lost: a file opened, saved (by hand or
/// automatically), reloaded from disk, changed on disk while it had other text in the editor, about to be changed by a
/// rename or refactoring, closed with unsaved edits discarded, or gone from disk. Every hook only queues the text it was
/// given; the recorder writes it on a background task, so none of this slows down or fails a save.
/// </summary>
public sealed class LocalHistoryCapture : IDisposable
{
    /// <summary>Pruning waits this long after a workspace opens, so it does not compete with loading the solution.</summary>
    private static readonly TimeSpan PruneDelay = TimeSpan.FromSeconds(30);
    private readonly ObservableCollection<EditorViewModel> _documents;
    private readonly DocumentStore _store;
    private readonly WorkspaceEditTransaction _edits;
    private readonly ExternalChangesViewModel _externalChanges;
    private readonly IMessenger _messenger;
    private readonly IUiDispatcher _dispatcher;
    private readonly Action<string> _reportFailure;
    private readonly string _historyRoot;
    private readonly CancellationToken _lifetime;
    // The disk version each pending outside change was last kept at, so the banner's many property notifications keep each version once.
    private readonly Dictionary<ExternalChange, string?> _keptDiskVersions = new(ReferenceEqualityComparer.Instance);
    private readonly CancellationTokenRegistration _stopOnShutdown;
    // Queues that were told to write what they hold and stop: a closed workspace's, and at exit the open one's.
    private readonly List<Task> _stopping = [];
    private bool _disposed;

    public LocalHistoryCapture(ObservableCollection<EditorViewModel> documents, DocumentStore store, WorkspaceEditTransaction edits, ExternalChangesViewModel externalChanges,
        IMessenger messenger, IUiDispatcher dispatcher, string historyRoot, Action<string> reportFailure, CancellationToken lifetime)
    {
        _documents = documents;
        _store = store;
        _edits = edits;
        _externalChanges = externalChanges;
        _messenger = messenger;
        _dispatcher = dispatcher;
        _historyRoot = historyRoot;
        _reportFailure = reportFailure;
        _lifetime = lifetime;
        _documents.CollectionChanged += DocumentsChanged;
        _store.Reloading += Reloading;
        _store.Overwriting += Overwriting;
        _edits.Applying += Applying;
        _externalChanges.Changes.CollectionChanged += ExternalChangesChanged;
        messenger.Register<LocalHistoryCapture, DocumentSavedMessage>(this, static (capture, message) => capture.Saved(message.Document));
        messenger.Register<LocalHistoryCapture, WorkspaceChangedMessage>(this, static (capture, message) => capture.WorkspaceChanged(message.Workspace));
        _stopOnShutdown = lifetime.Register(ShuttingDown);
    }

    /// <summary>The open workspace's history; null while no workspace is open.</summary>
    public LocalHistoryRecorder? Recorder { get; private set; }
    /// <summary>Raised on the UI thread when <see cref="Recorder"/> changes.</summary>
    public event Action? RecorderChanged;

    private void WorkspaceChanged(WorkspaceSnapshot? workspace)
    {
        if (string.Equals(Recorder?.Store.WorkspacePath, workspace?.Path is { } next ? Path.GetFullPath(next) : null, StringComparison.OrdinalIgnoreCase)) return;
        // The previous workspace's queue still writes what it holds, on its own.
        if (Recorder is { } previous) Stop(previous, TimeSpan.FromSeconds(30));
        Recorder = null;
        if (workspace is not null && !_disposed)
        {
            var recorder = Recorder = new LocalHistoryRecorder(new LocalHistoryStore(_historyRoot, workspace.Path), ReportFailure);
            recorder.RunAsync(async (store, token) =>
            {
                await store.LoadSettingsAsync(token);
                return true;
            }).Forget();
            Task.Delay(PruneDelay, _lifetime).ContinueWith(_ => recorder.PruneSoon(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default).Forget();
            // Tabs restored with the workspace are already open.
            foreach (var document in _documents) Opened(document);
        }
        RecorderChanged?.Invoke();
    }

    /// <summary>
    /// The shell cancels its lifetime once every save-or-discard question is answered, so the edits still unsaved now are
    /// the ones the user discarded. They are kept, then the queue finishes what it holds; the shell waits for that
    /// with <see cref="StoppedAsync"/> before it lets the process end.
    /// </summary>
    private void ShuttingDown()
    {
        if (Recorder is not { } recorder) return;
        // Runs inside the shell's Cancel call: nothing here may throw into it.
        try
        {
            foreach (var document in _documents.Where(document => !document.IsReadOnly && IsDiscardable(document.State)).ToArray())
                recorder.Record(document.State.Path, document.State.Content, LocalHistoryReason.BeforeDiscard, encoding: document.State.Encoding);
        }
        catch (Exception) { /* Keeping discarded edits is a courtesy; closing must go on. */ }
        Stop(recorder, TimeSpan.FromSeconds(5));
    }

    private void Stop(LocalHistoryRecorder recorder, TimeSpan timeout)
    {
        var stopped = recorder.StopAsync(timeout);
        stopped.Forget();
        lock (_stopping)
        {
            _stopping.RemoveAll(task => task.IsCompleted);
            _stopping.Add(stopped);
        }
    }

    /// <summary>
    /// Completes once every queue that was told to stop has written what it held or run out of its time. The process
    /// ends soon after the shell closes, and a version still queued then would be lost.
    /// </summary>
    public Task StoppedAsync()
    {
        lock (_stopping) return Task.WhenAll(_stopping.ToArray());
    }

    private void ReportFailure(Exception failure) => _dispatcher.Post(() => _reportFailure("Local history could not keep a version: " + failure.Message));

    private void Saved(DocumentState document)
    {
        if (Recorder is not { } recorder) return;
        // The text the save wrote, taken now: the editor may already hold newer edits, and the file may be written again
        // before the queue would get to read it.
        recorder.Record(document.Path, document.SavedText, LocalHistoryReason.Saved, coalesce: true, encoding: document.Encoding);
    }

    private void Opened(EditorViewModel document)
    {
        if (Recorder is not { } recorder || document.IsReadOnly) return;
        // A recovered document opens with unsaved text; the baseline is the file on disk.
        if (!document.State.IsDirty) recorder.Record(document.State.Path, document.State.Content, LocalHistoryReason.Opened, encoding: document.State.Encoding);
        else if (document.State.DiskHash is not null) recorder.RecordFromDisk(document.State.Path, LocalHistoryReason.Opened);
    }

    private void DocumentsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (args.NewItems is not null) foreach (EditorViewModel document in args.NewItems) Opened(document);
        if (args.OldItems is null || Recorder is not { } recorder) return;
        foreach (EditorViewModel document in args.OldItems)
        {
            if (document.IsReadOnly) continue;
            var state = document.State;
            // Closed with unsaved edits: the user chose to discard them, or the file was deleted on disk and the tab closed.
            // A file never saved, or gone from disk, counts too: its editor text may be the only copy.
            if (IsDiscardable(state)) recorder.Record(state.Path, state.Content, LocalHistoryReason.BeforeDiscard, encoding: state.Encoding);
            if (state.DiskHash is not null) recorder.RecordDeleted(state.Path, state.Content, state.Encoding);
        }
    }

    /// <summary>Unsaved text worth keeping when it is thrown away; an empty file that was never saved has nothing to keep.</summary>
    private static bool IsDiscardable(DocumentState state) => state.IsDirty && (state.DiskHash is not null || state.Content.Length > 0);

    private void Reloading(DocumentState document, string diskText)
    {
        if (Recorder is not { } recorder || document.Content == diskText) return;
        recorder.Record(document.Path, document.Content, LocalHistoryReason.BeforeExternalChange, encoding: document.Encoding);
        recorder.Record(document.Path, diskText, LocalHistoryReason.Reloaded, encoding: document.Encoding);
    }

    /// <summary>
    /// The user chose to overwrite outside changes. The disk text is kept as read by the save itself, so it is kept even when
    /// the change banner has not seen that version yet; the same text seen by the banner too is kept once.
    /// </summary>
    private void Overwriting(DocumentState document, string diskText, System.Text.Encoding encoding) =>
        Recorder?.Record(document.Path, diskText, LocalHistoryReason.ChangedOnDisk, encoding: encoding);

    private void Applying(IReadOnlyList<FileChange> changes)
    {
        if (Recorder is not { } recorder) return;
        foreach (var change in changes) recorder.Record(change.Path, change.Before, LocalHistoryReason.BeforeRefactor, encoding: _store.Find(change.Path)?.Encoding);
    }

    private void ExternalChangesChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (args.NewItems is not null) foreach (ExternalChange change in args.NewItems)
        {
            change.PropertyChanged += ExternalChangeUpdated;
            _keptDiskVersions[change] = null;
        }
        if (args.OldItems is not null) foreach (ExternalChange change in args.OldItems)
        {
            change.PropertyChanged -= ExternalChangeUpdated;
            _keptDiskVersions.Remove(change);
        }
        if (args.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var change in _keptDiskVersions.Keys) change.PropertyChanged -= ExternalChangeUpdated;
            _keptDiskVersions.Clear();
        }
    }

    /// <summary>
    /// A file open with other text was changed or deleted on disk. Both sides are kept at once, before the user chooses:
    /// whichever they choose, the other version stays in the history.
    /// </summary>
    private void ExternalChangeUpdated(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ExternalChange.DiskText) || sender is not ExternalChange change || Recorder is not { } recorder) return;
        var version = change.DiskHash ?? "deleted";
        if (!_keptDiskVersions.TryGetValue(change, out var kept) || kept == version) return;
        _keptDiskVersions[change] = version;
        var encoding = change.Document.State.Encoding;
        if (change.IsDeleted)
        {
            recorder.RecordDeleted(change.Path, change.EditorText, encoding);
            return;
        }
        recorder.Record(change.Path, change.EditorText, LocalHistoryReason.BeforeExternalChange, encoding: encoding);
        if (change.DiskText is { } disk) recorder.Record(change.Path, disk, LocalHistoryReason.ChangedOnDisk, encoding: encoding);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _documents.CollectionChanged -= DocumentsChanged;
        _store.Reloading -= Reloading;
        _store.Overwriting -= Overwriting;
        _edits.Applying -= Applying;
        _externalChanges.Changes.CollectionChanged -= ExternalChangesChanged;
        foreach (var change in _keptDiskVersions.Keys) change.PropertyChanged -= ExternalChangeUpdated;
        _keptDiskVersions.Clear();
        _messenger.UnregisterAll(this);
        _stopOnShutdown.Dispose();
        if (Recorder is { } recorder) Stop(recorder, TimeSpan.FromSeconds(5));
    }
}
