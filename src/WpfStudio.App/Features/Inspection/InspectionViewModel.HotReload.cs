using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;
using WpfStudio.Core.Wpf.HotReload;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Inspection;

namespace WpfStudio.App.Features.Inspection;

/// <summary>
/// XAML Hot Reload: while an inspection session runs, a saved XAML file, or one edited and left alone for a moment, has the property
/// values that can change live sent to every running element built from it, through the same temporary-property path as Try a live
/// property value. What cannot change live is listed as needing a restart. Nothing is followed, parsed or timed while no session runs.
/// Everything here runs on the UI thread; each await is followed by a check that the same session is still current.
/// </summary>
public sealed partial class InspectionViewModel
{
    /// <summary>The most running instances of one element a change is sent to, so a list template's thousand rows do not stall the app.</summary>
    internal const int MaximumHotReloadInstances = 100;
    private IXamlHotReloadHost? _hotReloadHost;
    private IDisposable? _hotReloadWatch;
    private CancellationTokenSource? _hotReloadDelay;
    private Dictionary<string, XamlBuildSource>? _hotReloadSources;
    private bool _hotReloadRunning, _hotReloadAgain;
    // Per session: the text each file had when the application was built, the documents anchored to it, resolved source URIs,
    // files waiting to be applied, and what each file still needs a restart for.
    private readonly Dictionary<string, string> _launchTexts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XamlHotReloadDocument> _hotReloadDocuments = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XamlBuildSource?> _hotReloadUris = new(StringComparer.Ordinal);
    private readonly HashSet<string> _hotReloadPending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<XamlRestartReason>> _hotReloadRestarts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>On by default and remembered in the settings: Debug › XAML Hot Reload.</summary>
    [ObservableProperty]
    public partial bool XamlHotReload { get; set; } = true;

    /// <summary>The chip beside the inspection controls: what the last edit did. Empty hides it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHotReloadStatus))]
    public partial string HotReloadStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool HotReloadNeedsRestart { get; set; }

    public bool HasHotReloadStatus => HotReloadStatus.Length > 0;
    /// <summary>How long typing must pause before an edit is applied. Saving applies at once.</summary>
    public TimeSpan HotReloadDelay { get; set; } = TimeSpan.FromMilliseconds(400);
    /// <summary>How many times, and how far apart, the outcome of a change the running app has not confirmed is asked for again.</summary>
    internal const int HotReloadOutcomeChecks = 4;
    public TimeSpan HotReloadOutcomeDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Connects the shell that reports document edits and can restart the application. The shell calls this once.</summary>
    public void AttachHotReloadHost(IXamlHotReloadHost host)
    {
        if (_hotReloadHost is not null) throw new InvalidOperationException("XAML Hot Reload already has a host.");
        _hotReloadHost = host;
        RestartForHotReloadCommand.NotifyCanExecuteChanged();
    }

    partial void OnXamlHotReloadChanged(bool value)
    {
        if (value && _session is not null) StartHotReload(_generation);
        else
        {
            StopHotReload();
            _hotReloadPending.Clear();
            HotReloadStatus = "";
            HotReloadNeedsRestart = false;
        }
    }

    /// <summary>Begins following the open documents for a session that was just attached.</summary>
    private void StartHotReload(long generation)
    {
        StopHotReload();
        if (!XamlHotReload || _hotReloadHost is not { } host || _session is null || _disposed) return;
        var sources = host.HotReloadSources;
        if (sources.Count == 0)
        {
            HotReloadStatus = "XAML Hot Reload is off for this run: turn on Verify source on build and launch again.";
            return;
        }
        _hotReloadSources = [];
        foreach (var source in sources) _hotReloadSources.TryAdd(Path.GetFullPath(source.Path), source);
        _hotReloadWatch = host.WatchXamlDocuments((document, change) => HotReloadDocumentChanged(generation, document, change));
    }

    private void StopHotReload()
    {
        _hotReloadWatch?.Dispose();
        _hotReloadWatch = null;
        _hotReloadDelay?.Cancel();
        _hotReloadDelay?.Dispose();
        _hotReloadDelay = null;
    }

    /// <summary>Forgets the session's files: called when a session ends or another replaces it.</summary>
    private void ResetHotReload()
    {
        StopHotReload();
        _hotReloadSources = null;
        _launchTexts.Clear();
        _hotReloadDocuments.Clear();
        _hotReloadUris.Clear();
        _hotReloadPending.Clear();
        _hotReloadRestarts.Clear();
        HotReloadStatus = "";
        HotReloadNeedsRestart = false;
    }

    private void HotReloadDocumentChanged(long generation, DocumentState document, XamlDocumentEvent change)
    {
        if (generation != _generation || _disposed || _hotReloadSources is null || !_hotReloadSources.TryGetValue(document.Path, out var source)) return;
        // Until the file is saved again, the editor's saved text is exactly what the build read: the disk hash proves it.
        if (!_launchTexts.ContainsKey(document.Path) && !_hotReloadDocuments.ContainsKey(document.Path)
            && string.Equals(document.DiskHash, source.Sha256, StringComparison.OrdinalIgnoreCase))
            _launchTexts[document.Path] = document.SavedText;
        if (change == XamlDocumentEvent.Opened) return;
        _hotReloadPending.Add(document.Path);
        _hotReloadDelay?.Cancel();
        _hotReloadDelay?.Dispose();
        _hotReloadDelay = new CancellationTokenSource();
        ApplyHotReloadAfterAsync(change == XamlDocumentEvent.Saved ? TimeSpan.Zero : HotReloadDelay, _hotReloadDelay.Token).Forget(ReportFault);
    }

    private async Task ApplyHotReloadAfterAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cancellationToken.IsCancellationRequested) return;
        if (_hotReloadRunning)
        {
            _hotReloadAgain = true;
            return;
        }
        _hotReloadRunning = true;
        try
        {
            do
            {
                _hotReloadAgain = false;
                await ApplyHotReloadAsync();
            }
            while (_hotReloadAgain && !_disposed);
        }
        finally
        {
            _hotReloadRunning = false;
        }
    }

    private XamlHotReloadDocument? HotReloadDocumentFor(string path)
    {
        if (_hotReloadDocuments.TryGetValue(path, out var document)) return document;
        if (!_launchTexts.Remove(path, out var text)) return null;
        return _hotReloadDocuments[path] = new XamlHotReloadDocument(text);
    }

    private async Task ApplyHotReloadAsync()
    {
        if (!XamlHotReload || _hotReloadPending.Count == 0 || _hotReloadHost is not { } host || _session is not { } session) return;
        var generation = _generation;
        bool Current() => generation == _generation && ReferenceEquals(session, _session) && !_disposed && IsConnected && !IsPaused;
        // A paused or reconnecting application keeps the edits waiting; the next edit or save tries again.
        if (!Current()) return;
        for (int waits = 0; _refreshing || IsPropertyOperationRunning || IsSourceEditRunning || _pendingEdit is not null; waits++)
        {
            if (_pendingEdit is not null)
            {
                HotReloadStatus = "XAML Hot Reload is waiting: a live property edit has an unknown outcome. Check its outcome in Properties; the next edit tries again.";
                return;
            }
            if (waits >= 30)
            {
                HotReloadStatus = "XAML Hot Reload is waiting for another live property operation to finish. The next edit tries again.";
                return;
            }
            await Task.Delay(100);
            if (!Current()) return;
        }
        var batch = new List<HotReloadFile>();
        foreach (var path in _hotReloadPending.ToArray())
        {
            _hotReloadPending.Remove(path);
            string name = Path.GetFileName(path);
            if (HotReloadDocumentFor(path) is not { } document)
            {
                _hotReloadRestarts[path] = [new($"{name} was saved before XAML Hot Reload read the version the app was built from", 1, 1)];
                continue;
            }
            if (host.FindOpenDocument(path)?.Content is not { } text) continue;
            // Parsing a long file is kept off the UI thread. Only this loop uses the document, one apply at a time.
            var result = await Task.Run(() => document.Update(text));
            if (!Current()) return;
            if (result.State == XamlHotReloadState.NotReady)
            {
                HotReloadStatus = $"XAML Hot Reload ({name}): {result.Status}";
                continue;
            }
            _hotReloadRestarts[path] = result.RestartReasons;
            batch.Add(new(path, document, result));
        }
        if (batch.Any(item => item.Result.Changes.Count > 0))
        {
            if (session.Hello?.Capabilities.Contains("property-edit") != true)
                foreach (var file in batch) file.Failed.AddRange(file.Result.Changes.Select(change => change.Describe() + ": this inspection agent cannot change properties"));
            else
            {
                // The pane's own refresh gives the node ids and revision every request below is checked against.
                await RefreshAsync();
                if (!Current()) return;
                if (!await ApplyHotReloadChangesAsync(session, batch, Current)) return;
            }
        }
        ReportHotReload(batch);
        if (batch.Any(file => file.Applied.Count > 0) && Current()) await RefreshAsync();
    }

    /// <summary>Sends each live change to the running elements built from its file. False when the session went away meanwhile.</summary>
    private async Task<bool> ApplyHotReloadChangesAsync(IInspectionSession session, List<HotReloadFile> batch, Func<bool> current)
    {
        var generation = _generation;
        var revision = _revision;
        var nodes = _lastNodes;
        var token = _poll?.Token ?? default;
        IsPropertyOperationRunning = true;
        try
        {
            // Which file each running element came from: one resolution per source URI and session, proven against the build's checksums.
            InspectionModuleCatalog? modules = null;
            var byPath = new Dictionary<string, List<InspectionNode>>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in nodes)
            {
                if (node.Source is not { } hint) continue;
                if (!_hotReloadUris.TryGetValue(hint.Uri, out var source))
                {
                    modules ??= await session.GetModulesAsync(token);
                    if (!current()) return false;
                    source = await _hotReloadHost!.ResolveHotReloadSourceAsync(hint, modules, token);
                    if (!current()) return false;
                    _hotReloadUris[hint.Uri] = source;
                }
                if (source is not null)
                {
                    string path = Path.GetFullPath(source.Path);
                    (byPath.TryGetValue(path, out var list) ? list : byPath[path] = []).Add(node);
                }
            }
            var observed = new Dictionary<string, InspectionElement>(StringComparer.Ordinal);
            bool unconfirmed = false;
            foreach (var file in batch)
            {
                var (_, document, result) = file;
                if (result.Changes.Count == 0) continue;
                var instances = new Dictionary<int, List<InspectionNode>>();
                foreach (var node in byPath.GetValueOrDefault(file.Path) ?? [])
                    if (document.FindElement(node.Source!.Line, node.Source.Column, node.Type, node.Name) is { } element)
                        (instances.TryGetValue(element, out var found) ? found : instances[element] = []).Add(node);
                foreach (var change in result.Changes)
                {
                    if (unconfirmed)
                    {
                        file.Failed.Add($"{change.Describe()}: an earlier change has an unknown outcome, so it was not sent; the next edit tries again");
                        continue;
                    }
                    if (!instances.TryGetValue(change.Element, out var targets))
                    {
                        file.Failed.Add($"{change.Describe()}: no running element was built from it, so it shows after a restart");
                        continue;
                    }
                    // Every instance is asked, even after one refuses: they are separate elements.
                    int count = Math.Min(targets.Count, MaximumHotReloadInstances), took = 0, refusedCount = 0;
                    string? error = null;
                    foreach (var target in targets.Take(MaximumHotReloadInstances))
                    {
                        var (refused, pending) = await ApplyHotReloadChangeAsync(session, revision, target.Id, change, observed, current, token);
                        if (pending is not null)
                        {
                            if (generation != _generation) return false;
                            // Kept for Check edit outcome in Properties, like an unconfirmed Try value: until its outcome is known, no other
                            // property edit is sent, hot reload's included, and this one is never sent again under a new operation id.
                            _pendingEdit = pending;
                            EditStatus = $"XAML Hot Reload: {change.Describe()} is still unconfirmed. Check its outcome; do not resend it.";
                            unconfirmed = true;
                            break;
                        }
                        if (!current()) return false;
                        if (refused is null)
                        {
                            took++;
                        }
                        else
                        {
                            refusedCount++;
                            error ??= refused;
                        }
                    }
                    // A value that reached any instance, or may have, is recorded, so undoing the edit restores that instance and the same value is
                    // not sent again; a restore is recorded only once every instance has it, so the next edit asks again for the ones that still
                    // hold the value.
                    bool restore = change.Kind is XamlLiveChangeKind.Reset or XamlLiveChangeKind.Clear;
                    if (restore ? took == count : took > 0 || unconfirmed) document.MarkApplied(change);
                    if (took > 0) file.Applied.Add(change.Describe() + (took < count ? $" ({took} of {count} instances)" : count > 1 ? $" ({count} instances)" : ""));
                    // One line per change, so the chip counts changes: the instances that refused it, then the one whose outcome is unknown.
                    var notApplied = new List<string>();
                    if (refusedCount > 0) notApplied.Add((refusedCount < count ? $" ({refusedCount} of {count} instances)" : "") + $": {error}");
                    if (unconfirmed)
                    {
                        int unasked = count - took - refusedCount - 1;
                        notApplied.Add((count > 1 ? $" (1 of {count} instances)" : "")
                            + ": the running app has not confirmed it yet, so it may show once the app catches up. Check its outcome in Properties before the next edit"
                            + (unasked > 0 ? $"; {unasked} more {(unasked == 1 ? "instance was" : "instances were")} not asked" : ""));
                    }
                    if (notApplied.Count > 0) file.Failed.Add(change.Describe() + string.Join(";", notApplied));
                }
            }
            return current();
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (!current()) return false;
            batch[0].Failed.Add(exception.Message);
            return true;
        }
        finally
        {
            if (generation == _generation) IsPropertyOperationRunning = false;
        }
    }

    /// <summary>
    /// Sets, or resets, one property of one running element. The error is null when it worked, otherwise why not; the edit is returned as
    /// pending when the running app has not confirmed its outcome even after being asked again.
    /// </summary>
    private async Task<(string? Error, InspectionPropertyEdit? Pending)> ApplyHotReloadChangeAsync(IInspectionSession session, long revision, string nodeId,
        XamlLiveChange change, Dictionary<string, InspectionElement> observed, Func<bool> current, CancellationToken token)
    {
        if (!observed.TryGetValue(nodeId, out var element)) observed[nodeId] = element = await session.InspectAsync(new(revision, nodeId), token);
        if (!element.Available) return (element.Status ?? "the element is no longer in the running app", null);
        var matches = element.Properties.Where(property => property.Name == change.Property).ToArray();
        if (matches.Length != 1)
            return (matches.Length == 0 ? $"the running {change.ElementType} has no property named {change.Property} that the inspector can see" : $"more than one property is named {change.Property}", null);
        var property = matches[0];
        bool reset = change.Kind is XamlLiveChangeKind.Reset or XamlLiveChangeKind.Clear;
        // An instance that never took the value (it refused it, say because the property is animated) holds no override, so there is
        // nothing to restore. The agent gives such a property no edit token; with a token it answers a reset with "Reset" anyway.
        if (reset && !property.IsOverridden && (property.PropertyId is null || property.EditToken is null)) return (null, null);
        if (property.PropertyId is null || property.EditToken is null || !reset && !property.CanEdit)
            return (property.EditUnavailableReason ?? "this property cannot be changed live", null);
        var edit = new InspectionPropertyEdit(Guid.NewGuid().ToString("N"), revision, nodeId, property.PropertyId, property.EditToken,
            reset ? null : change.Value, change.Kind == XamlLiveChangeKind.SetNull, reset);
        var outcome = await session.SetPropertyAsync(edit, token);
        // A property callback that outlasts the agent's wait leaves the outcome unknown while it may still complete. Its outcome is asked for
        // under the same operation id, a few times while the session stays current; sending it again could apply it twice.
        for (int checks = 0; outcome.Outcome == "Unknown" && checks < HotReloadOutcomeChecks; checks++)
        {
            try
            {
                if (HotReloadOutcomeDelay > TimeSpan.Zero) await Task.Delay(HotReloadOutcomeDelay, token);
                if (!current()) break;
                outcome = await session.GetEditStatusAsync(new(edit.OperationId), token);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                break;
            }
        }
        // The application answers with the element's new observation: later changes to it need those tokens.
        if (outcome.Element is { } refreshed) observed[nodeId] = refreshed; else observed.Remove(nodeId);
        if (outcome.Outcome == "Unknown") return (null, edit);
        return (outcome.Outcome is "Applied" or "Reset" ? null : outcome.Error ?? $"the running app answered {outcome.Outcome}", null);
    }

    /// <summary>One file's turn in an apply: its comparison, then what was applied and what was not.</summary>
    private sealed record HotReloadFile(string Path, XamlHotReloadDocument Document, XamlHotReloadResult Result)
    {
        public List<string> Applied { get; } = [];
        public List<string> Failed { get; } = [];
    }

    /// <summary>Updates the chip from this apply and every file's outstanding restart reasons, and writes one Output line per file.</summary>
    private void ReportHotReload(List<HotReloadFile> batch)
    {
        var restarts = _hotReloadRestarts.Values.SelectMany(reasons => reasons).ToArray();
        HotReloadNeedsRestart = restarts.Length > 0;
        int applied = batch.Sum(file => file.Applied.Count), failedCount = batch.Sum(file => file.Failed.Count);
        var parts = new List<string>();
        if (applied > 0) parts.Add(applied == 1 ? "1 change applied" : $"{applied} changes applied");
        if (failedCount > 0) parts.Add((failedCount == 1 ? "1 change not applied: " : $"{failedCount} changes not applied: ") + batch.SelectMany(file => file.Failed).First());
        if (restarts.Length > 0) parts.Add((restarts.Length == 1 ? "1 change needs a restart: " : $"{restarts.Length} changes need a restart: ") + restarts[0].Reason);
        if (parts.Count == 0 && batch.Count == 0) return;
        HotReloadStatus = "XAML Hot Reload: " + (parts.Count == 0 ? "nothing to apply" : string.Join(" · ", parts));
        if (_hotReloadHost is not { } host) return;
        foreach (var file in batch)
        {
            var line = new List<string>();
            if (file.Applied.Count > 0) line.Add("applied " + string.Join("; ", file.Applied));
            if (file.Failed.Count > 0) line.Add("not applied: " + string.Join("; ", file.Failed));
            if (file.Result.RestartReasons.Count > 0)
                line.Add("needs a restart: " + string.Join("; ", file.Result.RestartReasons.Select(reason => $"{reason.Reason} (line {reason.Line})")));
            if (line.Count > 0) host.AppendHotReloadOutput($"XAML Hot Reload · {System.IO.Path.GetFileName(file.Path)}: " + string.Join(" · ", line));
        }
    }

    private bool CanRestartForHotReload() => _hotReloadHost is not null;

    /// <summary>Closes the running application and launches it again with inspection, for the changes that need a restart.</summary>
    [RelayCommand(CanExecute = nameof(CanRestartForHotReload))]
    private Task RestartForHotReloadAsync() =>
        _hotReloadHost?.RestartWithInspectionAsync(_debugging, IsConnected ? _session?.Hello?.ProcessId : null) ?? Task.CompletedTask;
}
