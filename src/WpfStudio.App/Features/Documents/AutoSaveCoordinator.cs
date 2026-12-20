using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.Features.Documents;

/// <summary>What timed saving needs from the shell: the open editors and the state that a save touches.</summary>
public interface IAutoSaveHost
{
    IReadOnlyList<EditorViewModel> Documents { get; }
    /// <summary>Cancelled when the shell shuts down.</summary>
    CancellationToken Lifetime { get; }
    /// <summary>A change review is open; saving now could write text the user is still deciding about.</summary>
    bool IsReviewOpen { get; }
    void ReportStatus(string status);
    void AppendOutput(string line);
    /// <summary>A pass wrote at least one document, so analysis that reads disk should run again.</summary>
    void AutoSaveCompleted();
    /// <summary>A save found the file changed on disk since it was loaded; the external-changes review should look.</summary>
    void ExternalChangeDetected();
}

/// <summary>
/// Saves edited files after a pause in typing. Files that changed on disk, were never saved, are read-only or are
/// part of an open change review are left for an explicit save. Whitespace is not tidied, so text you are typing
/// does not move.
/// </summary>
public sealed class AutoSaveCoordinator : IDisposable
{
    private readonly IAutoSaveHost _host;
    private readonly DocumentStore _store;
    private readonly EditorPreferences _preferences;
    private readonly IUiDispatcher _dispatcher;
    private readonly IMessenger _messenger;
    private readonly object _runLock = new();
    private CancellationTokenSource? _timer;
    private int _suspensions;
    private bool _stopped, _disposed;
    private Task _run = Task.CompletedTask;

    public AutoSaveCoordinator(IAutoSaveHost host, DocumentStore store, EditorPreferences preferences, IUiDispatcher dispatcher, IMessenger messenger)
    {
        _host = host;
        _store = store;
        _preferences = preferences;
        _dispatcher = dispatcher;
        _messenger = messenger;
        _preferences.PropertyChanged += PreferencesChanged;
    }

    /// <summary>Automatic saving starts once the shell has loaded its settings and reopened its documents.</summary>
    public bool IsEnabled { get; set; }
    /// <summary>True while a suspension is in force or after <see cref="Stop"/>.</summary>
    public bool IsHeld => _suspensions > 0 || _stopped;

    private void PreferencesChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(EditorPreferences.AutoSave) or nameof(EditorPreferences.AutoSaveDelaySeconds)) Schedule();
    }

    private void CancelTimer()
    {
        _timer?.Cancel();
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>Restarts the pause; called on every edit.</summary>
    public void Schedule()
    {
        CancelTimer();
        if (!_preferences.AutoSave || !IsEnabled || IsHeld || _disposed) return;
        var pending = _timer = new();
        var token = pending.Token;
        Task.Delay(TimeSpan.FromSeconds(_preferences.AutoSaveDelaySeconds), token).ContinueWith(_ => _dispatcher.Post(() =>
        {
            if (!token.IsCancellationRequested && !_disposed) EnqueueSaveAsync(swallowExceptions: true).Forget();
        }), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default).Forget();
    }

    /// <summary>
    /// Holds automatic saving while documents close. A save-or-discard prompt is modal but keeps the dispatcher
    /// running, so a timed save could otherwise write edits the user is about to discard. A save that is already
    /// writing finishes before the question is asked, so its document is then simply clean.
    /// </summary>
    public async Task<IDisposable> SuspendAsync()
    {
        _suspensions++;
        CancelTimer();
        Task active;
        lock (_runLock) active = _run;
        try
        {
            await active;
        }
        catch (Exception exception)
        {
            _host.AppendOutput("Automatic save: " + exception.Message);
        }
        return new Suspension(this);
    }

    private sealed class Suspension(AutoSaveCoordinator owner) : IDisposable
    {
        private bool _released;

        public void Dispose()
        {
            if (_released) return;
            _released = true;
            if (--owner._suspensions == 0) owner.Schedule();
        }
    }

    /// <summary>Ends automatic saving for good: documents whose edits were discarded on close must never be saved afterwards.</summary>
    public void Stop()
    {
        _stopped = true;
        CancelTimer();
    }

    /// <summary>Runs the timed save now, as the timer would.</summary>
    public Task RunNowAsync() => EnqueueSaveAsync(swallowExceptions: false);

    private Task EnqueueSaveAsync(bool swallowExceptions)
    {
        lock (_runLock)
        {
            var previous = _run;
            var next = RunAfterAsync(previous, swallowExceptions);
            _run = next;
            return next;
        }
    }

    /// <summary>Serializes save passes so timed and explicit runs never overlap and <see cref="SuspendAsync"/> always awaits the active pass.</summary>
    private async Task RunAfterAsync(Task previous, bool swallowExceptions)
    {
        try
        {
            await previous;
        }
        catch { /* Previous run's exception was already observed by its own caller or timer pass. */ }
        if (swallowExceptions)
        {
            try
            {
                await SaveAsync();
            }
            catch (Exception exception)
            {
                _host.AppendOutput("Automatic save: " + exception.Message);
            }
        }
        else
        {
            await SaveAsync();
        }
    }

    private async Task SaveAsync()
    {
        if (IsHeld) return;
        if (_host.IsReviewOpen)
        {
            Schedule();
            return;
        }
        var saved = 0;
        var lifetime = _host.Lifetime;
        foreach (var document in _host.Documents.Where(document => document.State.IsDirty && document.State.DiskHash is not null && !document.IsReadOnly
                     && !document.State.HasExternalChange && File.Exists(document.State.Path)).ToArray())
        {
            if (IsHeld || !_host.Documents.Contains(document)) break;
            try
            {
                await _store.SaveAsync(document.State, cancellationToken: lifetime);
                _messenger.Send(new DocumentSavedMessage(document.State));
                saved++;
            }
            catch (OperationCanceledException)
            {
                break;
            } // The write is atomic, so the file keeps its last saved content.
            catch (ExternalFileChangedException)
            {
                _host.ExternalChangeDetected();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _host.AppendOutput("Automatic save: " + exception.Message);
            }
        }
        if (saved == 0) return;
        _host.AutoSaveCompleted();
        _host.ReportStatus(saved == 1 ? "Saved automatically" : $"Saved {saved} files automatically");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _preferences.PropertyChanged -= PreferencesChanged;
        _timer?.Cancel();
        _timer?.Dispose();
        _timer = null;
    }
}
