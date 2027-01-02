using System.Reflection;
using System.Runtime.CompilerServices;
using StreamJsonRpc;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Hosting;

namespace WpfStudio.Workspace;

/// <summary>A disposable connection to a dedicated worker. Reload/restart replays unsaved buffers.</summary>
public sealed class WorkspaceClient : IWorkspaceRpc, IAsyncDisposable
{
    private readonly string? _hostPath;
    private readonly TimeSpan _disposeTimeout;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Dictionary<string, UpdateDocumentRequest> _buffers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _acceptedDocumentTexts = new(StringComparer.OrdinalIgnoreCase);
    // Documents whose last text the worker may have taken without answering. What it says of the next one compares with that text.
    private readonly HashSet<string> _unansweredDocuments = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XamlNameProjectionPlan> _nameProjections = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _bufferGate = new();
    private readonly PerfMonitor _perf;
    private WorkerProcessHost? _worker;
    private Task _stopping = Task.CompletedTask;
    private JsonRpc? _rpc;
    private IWorkspaceRpc? _proxy;
    private IWorkerDiagnosticsRpc? _diagnostics;
    private string _lifecycleHolder = "";
    private LoadWorkspaceRequest? _lastLoad;
    private ExtensionAnalyzersRequest _extensionAnalyzers = new([]);
    private volatile bool _disposed;
    // Completes once the worker's model is ready to be asked. Each load and refresh puts its own here, so a request can tell that the model was replaced under it.
    private volatile Task _modelReady = Task.CompletedTask;
    // Loads and restarts asked for and not finished yet, and how many there have been.
    private int _loading;
    private int _loadsStarted;
    // The worker has a model. It listens long before that, and would answer every question about code with nothing.
    private volatile bool _hasModel;
    // The worker listens before resolving the SDK, so this only has to cover its start.
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);
    private string _stoppedWorkerError = "";
    private string WorkerError => _worker?.ErrorTail ?? _stoppedWorkerError;

    /// <param name="disposeTimeout">How long shutdown waits for an in-flight call to let go of the lifecycle lock before the worker is stopped regardless.</param>
    /// <param name="perf">Where each request's duration is recorded, and where the worker's own slow operations are passed on.</param>
    public WorkspaceClient(string? hostPath = null, TimeSpan? disposeTimeout = null, PerfMonitor? perf = null)
    {
        _hostPath = hostPath;
        _disposeTimeout = disposeTimeout ?? TimeSpan.FromSeconds(5);
        _perf = perf ?? new PerfMonitor();
    }
    public event EventHandler<WorkspaceDiagnosticEvent>? DiagnosticsReceived;
    public event EventHandler<string>? WorkerExited;
    /// <summary>Project types or worker availability changed; subscribers must marshal to their UI dispatcher.</summary>
    public event EventHandler? SemanticStateChanged;
    /// <summary>Current XAML field semantics or worker availability changed; C# subscribers must invalidate same-version observations.</summary>
    public event EventHandler? NameProjectionChanged;
    /// <summary>An accepted C# model change affects other editors. The canonical changed path lets its own editor retain the analysis that synchronized it.</summary>
    public event EventHandler<string>? CSharpModelChanged;
    /// <summary>A C# file changed only where nothing outside it can depend on, although reference counts elsewhere may differ.</summary>
    public event EventHandler<string>? CSharpBodyChanged;
    /// <summary>A whole-project compilation contradicted an analysis reply. Nothing semantic changed, so same-version observations stay valid; subscribers must marshal to their UI dispatcher.</summary>
    public event EventHandler? ProjectDiagnosticsChanged;
    /// <summary>The errors of projects beyond the open files changed, or the worker that knew them is gone; subscribers must marshal to their UI dispatcher.</summary>
    public event EventHandler? ProjectErrorsChanged;
    public int? WorkerProcessId => _worker is { HasExited: false } worker ? worker.ProcessId : null;
    /// <summary>The worker runs and has a model to answer from. While a load is under way it has none, and <see cref="IsLoading"/> tells that apart from a worker that is off.</summary>
    public bool IsConnected => _hasModel && IsWorkerRunning;
    /// <summary>A load or restart has been asked for and has not ended. What needs the worker can be asked for again once <see cref="SemanticStateChanged"/> is raised.</summary>
    public bool IsLoading => Volatile.Read(ref _loading) > 0;
    private bool IsWorkerRunning => _rpc is { IsDisposed: false } && _worker is { HasExited: false };

    public Task<WorkspaceSnapshot> LoadAsync(LoadWorkspaceRequest request, CancellationToken cancellationToken = default) => WithNewModelAsync(async token =>
    {
        lock (_bufferGate)
        {
            _buffers.Clear();
            _nameProjections.Clear();
        }
        // A restart reloads from MSBuild; only the first start of a session uses the saved model.
        _lastLoad = request with { UseCache = false };
        await StartWorkerAsync(request.Path, token).ConfigureAwait(false);
        // RPC cancellation otherwise waits for the server to acknowledge it. User build tasks may ignore cancellation.
        return await Timed(PerfMonitor.Now, Proxy.LoadAsync(request, token), nameof(IWorkspaceRpc.LoadAsync)).WaitAsync(token).ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>Stops the worker and has <paramref name="load"/> start another one with a model. Until it is done the client is loading, not connected.</summary>
    private async Task<WorkspaceSnapshot> WithNewModelAsync(Func<CancellationToken, Task<WorkspaceSnapshot>> load, CancellationToken cancellationToken, [CallerMemberName] string operation = "")
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        // Before the wait for the lock: from here on whoever asks is told that a model is on its way.
        Interlocked.Increment(ref _loadsStarted);
        Interlocked.Increment(ref _loading);
        bool loading = true;
        void EndLoading()
        {
            if (!loading) return;
            loading = false;
            Interlocked.Decrement(ref _loading);
        }
        try
        {
            await EnterLifecycleAsync(lifetime.Token, operation).ConfigureAwait(false);
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _modelReady = ready.Task;
                StopWorker();
                var snapshot = await load(lifetime.Token).ConfigureAwait(false);
                _hasModel = true;
                EndLoading();
                SemanticStateChanged?.Invoke(this, EventArgs.Empty);
                NotifyNameProjectionChanged();
                return snapshot;
            }
            catch
            {
                EndLoading();
                StopWorker();
                // Whoever was told to wait has to hear that nothing is coming, also when no worker was left to stop.
                SemanticStateChanged?.Invoke(this, EventArgs.Empty);
                NotifyNameProjectionChanged();
                throw;
            }
            finally
            {
                ready.SetResult();
                _lifecycle.Release();
            }
        }
        finally { EndLoading(); }
    }
    public Task<ProjectDependencyUseResult> GetProjectDependencyUseAsync(ProjectDependencyUseRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetProjectDependencyUseAsync(request, cancellationToken), cancellationToken);

    public Task<WorkspaceSnapshot> RestartAsync(CancellationToken cancellationToken = default) => WithNewModelAsync(async token =>
    {
        var request = _lastLoad ?? throw new InvalidOperationException("No workspace has been opened.");
        await StartWorkerAsync(request.Path, token).ConfigureAwait(false);
        var snapshot = await Timed(PerfMonitor.Now, Proxy.LoadAsync(request, token), nameof(IWorkspaceRpc.LoadAsync)).WaitAsync(token).ConfigureAwait(false);
        await ReplayBuffersAsync(token).ConfigureAwait(false);
        return snapshot;
    }, cancellationToken);

    /// <inheritdoc/>
    public async Task SetExtensionAnalyzersAsync(ExtensionAnalyzersRequest request, CancellationToken cancellationToken = default)
    {
        await EnterLifecycleAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _extensionAnalyzers = request;
            if (IsWorkerRunning)
            {
                await Proxy.SetExtensionAnalyzersAsync(request, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Stops the language worker and forgets the loaded workspace, as when its solution is closed.</summary>
    public async Task UnloadAsync(CancellationToken cancellationToken = default)
    {
        await EnterLifecycleAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            await StopWorkerAndWaitAsync().ConfigureAwait(false);
            lock (_bufferGate) { _buffers.Clear(); _nameProjections.Clear(); }
            _lastLoad = null;
        }
        finally { _lifecycle.Release(); }
    }

    /// <summary>
    /// Replaces a cached start with a full MSBuild load in the same worker. The load runs outside the lifecycle lock,
    /// so typing keeps updating the current solution; open buffers are replayed into the new one afterwards.
    /// </summary>
    public async Task<WorkspaceSnapshot> RefreshAsync(LoadWorkspaceRequest request, CancellationToken cancellationToken = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        cancellationToken = lifetime.Token;
        IWorkspaceRpc proxy;
        WorkerProcessHost? worker;
        await EnterLifecycleAsync(cancellationToken).ConfigureAwait(false);
        try { ObjectDisposedException.ThrowIf(_disposed, this); proxy = Proxy; worker = _worker; }
        finally { _lifecycle.Release(); }
        request = request with { UseCache = false };
        await Timed(PerfMonitor.Now, proxy.PrepareRefreshAsync(request, cancellationToken), nameof(IWorkspaceRpc.PrepareRefreshAsync)).WaitAsync(cancellationToken).ConfigureAwait(false);
        await EnterLifecycleAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(worker, _worker)) throw new OperationCanceledException("The language worker restarted while the project model was refreshing.");
            // The new model knows none of the open buffers until they are replayed, and refuses their versions as stale.
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _modelReady = ready.Task;
            try
            {
                var snapshot = await Timed(PerfMonitor.Now, Proxy.CommitRefreshAsync(request, cancellationToken), nameof(IWorkspaceRpc.CommitRefreshAsync)).WaitAsync(cancellationToken).ConfigureAwait(false);
                await ReplayBuffersAsync(cancellationToken).ConfigureAwait(false);
                AnnounceReplay();
                return snapshot;
            }
            finally { ready.SetResult(); }
        }
        finally { _lifecycle.Release(); }
    }

    // RefreshAsync is the supported entry point; these satisfy the shared contract.
    Task<bool> IWorkspaceRpc.PrepareRefreshAsync(LoadWorkspaceRequest request, CancellationToken cancellationToken) => Proxy.PrepareRefreshAsync(request, cancellationToken);
    Task<WorkspaceSnapshot> IWorkspaceRpc.CommitRefreshAsync(LoadWorkspaceRequest request, CancellationToken cancellationToken) => Proxy.CommitRefreshAsync(request, cancellationToken);

    // Called with the lifecycle lock held, after the worker replaced its solution.
    private async Task ReplayBuffersAsync(CancellationToken cancellationToken)
    {
        UpdateDocumentRequest[] buffers;
        lock (_bufferGate) buffers = _buffers.Values.ToArray();
        foreach (var buffer in buffers)
        {
            // Text only. With analysis the worker would compute each buffer's diagnostics here, under the lifecycle lock, for nobody:
            // the replay does not publish them, and the editors analyze again when the semantic change below is announced.
            var synchronized = await Proxy.UpdateDocumentAsync(buffer with { Analyze = false }, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (synchronized.Accepted && synchronized.Version == buffer.Version) RememberAcceptedDocument(buffer);
        }
        var replayPlans = NameProjectionPlans();
        foreach (var plan in replayPlans)
        {
            var result = await Proxy.ApplyXamlNameProjectionAsync(new(plan, buffers, Replay: true), cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (!result.Accepted) throw new InvalidOperationException("Generated-name projection could not be restored: " + result.Status);
            if (result.BaselineRefreshed) ForgetNameProjection(plan);
        }
    }

    private void AnnounceReplay()
    {
        NotifyNameProjectionChanged();
        SemanticStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<DocumentUpdateResult> UpdateDocumentAsync(UpdateDocumentRequest request, CancellationToken cancellationToken = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        // XAML is analyzed by a request of its own. For a page this only waits until what it declares is in place.
        bool analyze = request.Analyze && !IsXaml(request.Path);
        DocumentUpdateResult result;
        IWorkspaceRpc? worker;
        // Only the text has to keep its place among edits, closes and reloads. Held for the diagnostics as well, the lock made every
        // other tab wait for them, and at a start for the first projection of all XAML pages, which they wait for in turn.
        await EnterLifecycleAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            result = await UpdateDocumentCoreAsync(request with { Analyze = request.Analyze && !analyze }, lifetime.Token).ConfigureAwait(false);
            worker = _proxy;
        }
        finally
        {
            _lifecycle.Release();
        }
        if (analyze && result.Accepted && result.Version == request.Version)
        {
            bool declarationsChanged = result.DeclarationsChanged;
            bool textChanged = result.TextChanged;
            result = await AnalyzeDocumentAsync(worker, new(request.Path, request.Version), lifetime.Token).ConfigureAwait(false) with { DeclarationsChanged = declarationsChanged, TextChanged = textChanged };
        }
        if (result.Accepted && request.Analyze) DiagnosticsReceived?.Invoke(this, new WorkspaceDiagnosticEvent(request.Path, result.Version, result.Diagnostics));
        return result;
    }

    public Task<DocumentUpdateResult> AnalyzeDocumentAsync(DocumentRequest request, CancellationToken cancellationToken = default) => AnalyzeDocumentAsync(_proxy, request, cancellationToken);

    /// <param name="worker">The worker that has the text. One that was stopped since is no failure of the analysis.</param>
    private async Task<DocumentUpdateResult> AnalyzeDocumentAsync(IWorkspaceRpc? worker, DocumentRequest request, CancellationToken cancellationToken)
    {
        // Bounded by our token even when the worker never acknowledges the cancellation.
        try
        {
            return await AskAsync(proxy => proxy.AnalyzeDocumentAsync(request, cancellationToken), cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        // Closing or reloading the solution does not wait for this, and whoever asked is told of the new model.
        catch (Exception exception) when (exception is not OperationCanceledException && worker is not null && !ReferenceEquals(worker, _proxy))
        {
            throw new OperationCanceledException("The language worker was stopped or replaced during the analysis.", exception);
        }
    }

    private async Task<DocumentUpdateResult> UpdateDocumentCoreAsync(UpdateDocumentRequest request, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool changed = RememberBuffer(request);
        bool semanticChange = changed && !IsXaml(request.Path);
        // After a request without an answer there is no telling what the worker compared this edit with. The first text of a document it
        // compares with the file it loaded, which is what everything shown so far was worked out from.
        bool uncertain = IsUnanswered(request.Path);
        var proxy = Proxy;
        cancellationToken.ThrowIfCancellationRequested();
        DocumentUpdateResult result;
        // WaitAsync bounds the call by our token even when the worker never acknowledges the cancellation; this runs
        // under the lifecycle lock, so an unbounded wait here would also block close, reload and shutdown.
        try { result = await Timed(PerfMonitor.Now, proxy.UpdateDocumentAsync(request, cancellationToken), nameof(UpdateDocumentAsync)).WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch
        {
            // The worker can commit authored text before cancellable projection
            // work completes. A failed reply therefore invalidates our last
            // acknowledged identity, even if the next edit restores that text.
            // The accepted text sent again is the exception: the worker holds that text whichever way the request went, and
            // its fields were projected when it was accepted. Analyses and XAML scans resend unchanged text and are cancelled
            // whenever they are superseded. Forgetting it made the next update announce a model or field change no edit
            // had made, and every C# editor then dropped its diagnostics and analyzed again.
            if (!IsAcceptedText(request)) MarkUnanswered(request.Path);
            if (semanticChange) SemanticStateChanged?.Invoke(this, EventArgs.Empty);
            throw;
        }
        bool declarationsChanged = result.DeclarationsChanged || uncertain;
        // Only C# synchronization invalidates dependent XAML here, and only a change to what
        // it declares can matter to XAML. XAML editors already share resource invalidation;
        // firing their own event would cancel the synchronization at the start of every analysis.
        if (semanticChange && declarationsChanged) SemanticStateChanged?.Invoke(this, EventArgs.Empty);
        // Replay buffers remember the latest requested text even if a worker
        // fails. Notification identity must instead follow accepted text, so a
        // successful retry after cancellation still refreshes unchanged C#.
        if (result.Accepted && result.Version == request.Version && RememberAcceptedDocument(request) && (result.TextChanged || uncertain))
        {
            if (IsXaml(request.Path))
            {
                if (declarationsChanged) NotifyNameProjectionChanged();
            }
            else if (IsCSharp(request.Path))
                (declarationsChanged ? CSharpModelChanged : CSharpBodyChanged)?.Invoke(this, Path.GetFullPath(request.Path));
        }
        return result;
    }

    private bool RememberBuffer(UpdateDocumentRequest request)
    {
        lock (_bufferGate)
        {
            if (_buffers.TryGetValue(request.Path, out var existing) && existing.Version == request.Version && existing.Text != request.Text)
                throw new InvalidOperationException("A document version cannot identify different text. Increment its version before updating.");
            bool changed = !_buffers.TryGetValue(request.Path, out var previous) || (request.Version >= previous.Version && request.Text != previous.Text);
            if (previous is null || request.Version >= previous.Version) _buffers[request.Path] = request;
            return changed;
        }
    }

    private bool RememberAcceptedDocument(UpdateDocumentRequest request)
    {
        if (!IsXaml(request.Path) && !IsCSharp(request.Path)) return false;
        string path = Path.GetFullPath(request.Path);
        lock (_bufferGate)
        {
            bool changed = !_acceptedDocumentTexts.TryGetValue(path, out var previous) || previous != request.Text;
            _acceptedDocumentTexts[path] = request.Text;
            _unansweredDocuments.Remove(path);
            return changed;
        }
    }

    private bool HasBuffer(string path)
    {
        lock (_bufferGate) return _buffers.ContainsKey(path);
    }

    private bool IsUnanswered(string path)
    {
        lock (_bufferGate) return _unansweredDocuments.Contains(Path.GetFullPath(path));
    }

    private void MarkUnanswered(string path)
    {
        ForgetAcceptedDocument(path);
        lock (_bufferGate) _unansweredDocuments.Add(Path.GetFullPath(path));
    }

    private bool IsAcceptedText(UpdateDocumentRequest request)
    {
        lock (_bufferGate) return _acceptedDocumentTexts.TryGetValue(Path.GetFullPath(request.Path), out var accepted) && accepted == request.Text;
    }

    private void ForgetAcceptedDocument(string path)
    {
        lock (_bufferGate) _acceptedDocumentTexts.Remove(Path.GetFullPath(path));
    }

    /// <summary>Forgets the unsaved text of a document, and says whether that changed anything for other files. Only then the other editors are told.</summary>
    public async Task<bool> CloseDocumentAsync(string path, CancellationToken cancellationToken = default)
    {
        // The load under way holds the lock until the model is there. It knows nothing of a document opened meanwhile, so closing one need not wait for it.
        if (IsLoading && !HasBuffer(path)) return false;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        await EnterLifecycleAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            // Forget discarded text even if the worker is gone or crashes while processing close.
            lock (_bufferGate) _buffers.Remove(path);
            bool changed = true;
            if (IsConnected)
            {
                bool uncertain = IsUnanswered(path);
                var proxy = Proxy;
                lifetime.Token.ThrowIfCancellationRequested();
                try { changed = await _perf.TimeAsync(PerfAreas.WorkerCall, nameof(CloseDocumentAsync), PerfMonitor.Now, proxy.CloseDocumentAsync(path, lifetime.Token)).WaitAsync(lifetime.Token).ConfigureAwait(false); }
                catch { MarkUnanswered(path); throw; }
                changed |= uncertain;
            }
            ForgetAcceptedDocument(path);
            lock (_bufferGate) _unansweredDocuments.Remove(Path.GetFullPath(path));
            if (!changed) return false;
            SemanticStateChanged?.Invoke(this, EventArgs.Empty);
            if (IsXaml(path)) NotifyNameProjectionChanged();
            else if (IsCSharp(path)) CSharpModelChanged?.Invoke(this, Path.GetFullPath(path));
            return true;
        }
        finally { _lifecycle.Release(); }
    }

    public async Task<XamlNameProjectionResult> ApplyXamlNameProjectionAsync(XamlNameProjectionRequest request, CancellationToken cancellationToken = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        await EnterLifecycleAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            lock (_bufferGate)
                if (!_nameProjections.ContainsKey(request.Plan.XamlPath) && _nameProjections.Count >= 32)
                    return new(false, "The generated-name projection limit was reached. Save, build and reload before another page rename.");
            ValidateProjectionBuffers(request.Documents);
            var result = await Timed(PerfMonitor.Now, Proxy.ApplyXamlNameProjectionAsync(request, lifetime.Token)).WaitAsync(lifetime.Token).ConfigureAwait(false);
            if (result.Accepted)
            {
                foreach (var document in request.Documents) { RememberBuffer(document); RememberAcceptedDocument(document); }
                if (result.BaselineRefreshed) ForgetNameProjection(request.Plan);
                else lock (_bufferGate) _nameProjections[request.Plan.XamlPath] = request.Plan;
                SemanticStateChanged?.Invoke(this, EventArgs.Empty);
                NameProjectionChanged?.Invoke(this, EventArgs.Empty);
            }
            return result;
        }
        finally { _lifecycle.Release(); }
    }

    /// <summary>Reconciles an entire completed editor transaction, without observing its per-file intermediate states.</summary>
    public async Task<XamlNameProjectionResult> ReconcileNameProjectionsAsync(IReadOnlyList<UpdateDocumentRequest> documents, CancellationToken cancellationToken = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        await EnterLifecycleAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ValidateProjectionBuffers(documents);
            var plans = NameProjectionPlans();
            if (plans.Length == 0)
            {
                foreach (var document in documents)
                {
                    var synchronized = await UpdateDocumentCoreAsync(document, lifetime.Token).ConfigureAwait(false);
                    // Unowned scratch files have no worker document. They must
                    // not prevent operations on a separate, evaluated page.
                    if (!synchronized.Accepted && synchronized.Version != document.Version)
                        return new(false, "An editor buffer could not be synchronized.");
                }
                return new(true);
            }
            var statuses = new List<string>();
            foreach (var plan in plans)
            {
                var result = await Proxy.ApplyXamlNameProjectionAsync(new(plan, documents, Replay: true), lifetime.Token).WaitAsync(lifetime.Token).ConfigureAwait(false);
                if (!result.Accepted) return result;
                if (result.BaselineRefreshed) ForgetNameProjection(plan);
                if (!string.IsNullOrWhiteSpace(result.Status)) statuses.Add(result.Status);
                foreach (var document in documents) { RememberBuffer(document); RememberAcceptedDocument(document); }
            }
            SemanticStateChanged?.Invoke(this, EventArgs.Empty);
            NameProjectionChanged?.Invoke(this, EventArgs.Empty);
            return new(true, statuses.Count == 0 ? null : string.Join(" ", statuses.Distinct()));
        }
        finally { _lifecycle.Release(); }
    }

    private void ValidateProjectionBuffers(IReadOnlyList<UpdateDocumentRequest> documents)
    {
        lock (_bufferGate)
            foreach (var document in documents)
                if (_buffers.TryGetValue(document.Path, out var current) &&
                    (current.Version > document.Version || current.Version == document.Version && current.Text != document.Text))
                    throw new InvalidOperationException("An editor buffer changed before generated-name synchronization. Retry with current buffers.");
    }
    private XamlNameProjectionPlan[] NameProjectionPlans() { lock (_bufferGate) return _nameProjections.Values.ToArray(); }
    private void ForgetNameProjection(XamlNameProjectionPlan plan) { lock (_bufferGate) _nameProjections.Remove(plan.XamlPath); }
    private void NotifyNameProjectionChanged()
    {
        NameProjectionChanged?.Invoke(this, EventArgs.Empty);
    }
    private static bool IsXaml(string path) => Path.GetExtension(path).Equals(".xaml", StringComparison.OrdinalIgnoreCase);
    private static bool IsCSharp(string path) => Path.GetExtension(path).Equals(".cs", StringComparison.OrdinalIgnoreCase);

    public Task<CompletionResult> GetCompletionsAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetCompletionsAsync(request, cancellationToken), cancellationToken);
    public Task<XamlAnalysisResult> AnalyzeXamlAsync(XamlDocumentRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.AnalyzeXamlAsync(request, cancellationToken), cancellationToken);
    public Task<XamlProjectAnalysisResult> AnalyzeXamlProjectAsync(XamlProjectAnalysisRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.AnalyzeXamlProjectAsync(request, cancellationToken), cancellationToken);
    public Task<XamlCleanupResult> AnalyzeXamlCleanupAsync(XamlCleanupRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.AnalyzeXamlCleanupAsync(request, cancellationToken), cancellationToken);
    public Task<XamlRepeatedValuesResult> FindXamlRepeatedValuesAsync(XamlRepeatedValuesRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindXamlRepeatedValuesAsync(request, cancellationToken), cancellationToken);
    public Task<XamlRefactoringResult> EditXamlRepeatedValuesAsync(XamlRepeatedValueEditRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.EditXamlRepeatedValuesAsync(request, cancellationToken), cancellationToken);
    public async Task<RefreshDiskDocumentsResult> RefreshDiskDocumentsAsync(RefreshDiskDocumentsRequest request, CancellationToken cancellationToken = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        await EnterLifecycleAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            var result = await Timed(PerfMonitor.Now, Proxy.RefreshDiskDocumentsAsync(request, lifetime.Token)).WaitAsync(lifetime.Token).ConfigureAwait(false);
            if (result.Changed) { SemanticStateChanged?.Invoke(this, EventArgs.Empty); NotifyNameProjectionChanged(); }
            return result;
        }
        finally { _lifecycle.Release(); }
    }
    public Task<XamlCompletionResult> GetXamlCompletionsAsync(XamlCompletionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetXamlCompletionsAsync(request, cancellationToken), cancellationToken);
    public Task<DiRegistrationReport> FindDiRegistrationsAsync(DiRegistrationRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => DiRegistrationWorker.AskAsync(proxy, request, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<SourceLocation>> GetXamlDefinitionAsync(XamlCompletionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetXamlDefinitionAsync(request, cancellationToken), cancellationToken);
    public Task<XamlHoverInfo?> GetXamlHoverAsync(XamlCompletionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetXamlHoverAsync(request, cancellationToken), cancellationToken);
    public Task<UnusedCodeReport> FindUnusedCodeAsync(UnusedCodeRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindUnusedCodeAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> RemoveUnusedCodeAsync(UnusedCodeRemovalRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.RemoveUnusedCodeAsync(request, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<XamlCodeAction>> GetXamlCodeActionsAsync(XamlCompletionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetXamlCodeActionsAsync(request, cancellationToken), cancellationToken);
    public Task<XamlExtractPlan> PlanXamlExtractAsync(XamlExtractRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.PlanXamlExtractAsync(request, cancellationToken), cancellationToken);
    public Task<XamlRefactoringResult> ExtractXamlAsync(XamlExtractRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.ExtractXamlAsync(request, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<XamlRefactoringOffer>> GetXamlRefactoringsAsync(XamlRefactoringRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetXamlRefactoringsAsync(request, cancellationToken), cancellationToken);
    public Task<TypeFileOffer> GetTypeFileOfferAsync(TypeFileRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetTypeFileOfferAsync(request, cancellationToken), cancellationToken);
    public Task<TypeFileEditResult> MoveTypeToFileAsync(TypeFileRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.MoveTypeToFileAsync(request, cancellationToken), cancellationToken);
    public Task<TypeFileEditResult> RenameFileToTypeAsync(TypeFileRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.RenameFileToTypeAsync(request, cancellationToken), cancellationToken);
    public Task<TypeFileEditResult> SyncNamespacesAsync(TypeFileSyncRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.SyncNamespacesAsync(request, cancellationToken), cancellationToken);
    public Task<XamlRefactoringResult> ApplyXamlRefactoringAsync(XamlRefactoringRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.ApplyXamlRefactoringAsync(request, cancellationToken), cancellationToken);
    public Task<TextEdit?> GetCompletionEditAsync(CompletionEditRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetCompletionEditAsync(request, cancellationToken), cancellationToken);
    public Task<StructuralSearchResult> FindStructuralAsync(StructuralSearchRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindStructuralAsync(request, cancellationToken), cancellationToken);
    public Task<StructuralSearchReplaceResult> ReplaceStructuralAsync(StructuralSearchReplaceRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.ReplaceStructuralAsync(request, cancellationToken), cancellationToken);
    public Task<QuickInfoResult?> GetCompletionDetailsAsync(CompletionEditRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetCompletionDetailsAsync(request, cancellationToken), cancellationToken);
    public Task<SignatureHelpResult> GetSignatureHelpAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetSignatureHelpAsync(request, cancellationToken), cancellationToken);
    public Task<SymbolUsesResult?> GetSymbolUsesAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetSymbolUsesAsync(request, cancellationToken), cancellationToken);
    public Task<string?> GetQualifiedNameAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetQualifiedNameAsync(request, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<TextEdit>> FormatTypedAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FormatTypedAsync(request, cancellationToken), cancellationToken);
    public Task<QuickInfoResult?> GetQuickInfoAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetQuickInfoAsync(request, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<SourceLocation>> GetDefinitionAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetDefinitionAsync(request, cancellationToken), cancellationToken);
    public Task<DefinitionResult> FindDefinitionAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindDefinitionAsync(request, cancellationToken), cancellationToken);
    public Task<DecompiledSourceResult> GetDecompiledSourceAsync(DecompiledSourceRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetDecompiledSourceAsync(request, cancellationToken), cancellationToken);
    public Task<IntermediateLanguageResult> GetIntermediateLanguageAsync(IntermediateLanguageRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetIntermediateLanguageAsync(request, cancellationToken), cancellationToken);
    public Task<TypeMembersResult> GetTypeMembersAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetTypeMembersAsync(request, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<SourceLocation>> FindReferencesAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindReferencesAsync(request, cancellationToken), cancellationToken);
    public Task<HttpCallSearchResult> FindHttpCallsAsync(HttpCallSearchRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindHttpCallsAsync(request, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<SourceLocation>> FindImplementationsAsync(DocumentPositionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindImplementationsAsync(request, cancellationToken), cancellationToken);
    public Task<CallHierarchyResult> FindCallersAsync(CallHierarchyRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindCallersAsync(request, cancellationToken), cancellationToken);
    public Task<CallHierarchyResult> FindCallsFromAsync(CallHierarchyRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindCallsFromAsync(request, cancellationToken), cancellationToken);
    public Task<TypeHierarchyResult> GetTypeHierarchyAsync(TypeHierarchyRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetTypeHierarchyAsync(request, cancellationToken), cancellationToken);
    public Task<BaseTargetsResult> FindBasesAsync(TypeHierarchyRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindBasesAsync(request, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolsAsync(SymbolSearchRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.SearchSymbolsAsync(request, cancellationToken), cancellationToken);
    public Task<SymbolReferenceResult> FindSymbolReferencesAsync(SymbolReferenceRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FindSymbolReferencesAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> FormatDocumentAsync(DocumentRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FormatDocumentAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> FormatRangeAsync(FormatRangeRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FormatRangeAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> FormatXamlAsync(XamlFormattingRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.FormatXamlAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> CleanupDocumentAsync(CodeCleanupRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.CleanupDocumentAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> CleanupScopeAsync(CodeCleanupScopeRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.CleanupScopeAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> RenameAsync(RenameRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.RenameAsync(request, cancellationToken), cancellationToken);
    public Task<ChangeSignatureInfo> GetChangeSignatureAsync(ChangeSignatureRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetChangeSignatureAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> ChangeSignatureAsync(ChangeSignatureApplyRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.ChangeSignatureAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> RefactorMemberAsync(BodyRefactoringRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.RefactorMemberAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> RefactorAsync(RefactorRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.RefactorAsync(request, cancellationToken), cancellationToken);
    public Task<MemberRefactoringsResult> GetMemberRefactoringsAsync(MemberRefactoringsRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetMemberRefactoringsAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> ApplyMemberRefactoringAsync(ApplyMemberRefactoringRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.ApplyMemberRefactoringAsync(request, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<string>> GetUsedNamespacesAsync(SyntaxRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetUsedNamespacesAsync(request, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<string>> GetMissingUsingsAsync(MissingUsingsRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetMissingUsingsAsync(request, cancellationToken), cancellationToken);
    // These two read only the text they are sent, so they need not wait for a model.
    public Task<IReadOnlyList<SourceRange>> GetSelectionRangesAsync(SyntaxRequest request, CancellationToken cancellationToken = default) => Timed(PerfMonitor.Now, Proxy.GetSelectionRangesAsync(request, cancellationToken));
    public Task<IReadOnlyList<OutlineEntry>> GetOutlineAsync(SyntaxRequest request, CancellationToken cancellationToken = default) => Timed(PerfMonitor.Now, Proxy.GetOutlineAsync(request, cancellationToken));
    public Task<CodeMetricsResult> GetCodeMetricsAsync(CodeMetricsRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetCodeMetricsAsync(request, cancellationToken), cancellationToken);
    public Task<EditorDecorationsResult> GetEditorDecorationsAsync(DocumentRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetEditorDecorationsAsync(request, cancellationToken), cancellationToken);
    public Task<CodeLensResult> GetCodeLensAsync(DocumentRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetCodeLensAsync(request, cancellationToken), cancellationToken);
    public Task<ProjectErrorsResult> GetProjectErrorsAsync(CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetProjectErrorsAsync(cancellationToken), cancellationToken);
    public Task<IReadOnlyList<TestMethodEntry>> GetTestsAsync(CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetTestsAsync(cancellationToken), cancellationToken);
    public Task<AffectedTestsResult> GetAffectedTestsAsync(AffectedTestsRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetAffectedTestsAsync(request, cancellationToken), cancellationToken);
    public Task<BenchmarkCatalog> GetBenchmarksAsync(CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetBenchmarksAsync(cancellationToken), cancellationToken);
    public Task<CodeActionsResult> GetCodeActionsAsync(CodeActionsRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.GetCodeActionsAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> ApplyCodeActionAsync(ApplyCodeActionRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.ApplyCodeActionAsync(request, cancellationToken), cancellationToken);
    public Task<WorkspaceEditResult> SuppressDiagnosticAsync(SuppressDiagnosticRequest request, CancellationToken cancellationToken = default) => AskAsync(proxy => proxy.SuppressDiagnosticAsync(request, cancellationToken), cancellationToken);

    private IWorkspaceRpc Proxy => _proxy ?? throw new InvalidOperationException($"Workspace worker is not connected. Reopen or restart the workspace. {WorkerError}");

    // The clock is read before the proxy is called, so the time it takes to write and send the request is counted.
    private Task<T> Timed<T>(long started, Task<T> call, [CallerMemberName] string operation = "") => _perf.TimeAsync(PerfAreas.WorkerCall, operation, started, call);

    // A request waits while a load or a refresh brings a model, and is asked again when a refresh replaced the model under it: its
    // answer is then empty, or names entries the worker no longer has, or is an error about a version the editor did send. A load
    // that started since is for another workspace or another configuration, and what was asked of the old one ends with it.
    private async Task<T> AskAsync<T>(Func<IWorkspaceRpc, Task<T>> ask, CancellationToken cancellationToken, [CallerMemberName] string operation = "")
    {
        int loads = Volatile.Read(ref _loadsStarted);
        while (true)
        {
            var model = _modelReady;
            if (!model.IsCompleted)
            {
                long started = PerfMonitor.Now;
                await model.WaitAsync(cancellationToken).ConfigureAwait(false);
                _perf.RecordSince(PerfAreas.Wait, operation + ", for the project model", started);
            }
            try
            {
                var answer = await Timed(PerfMonitor.Now, ask(Proxy), operation).ConfigureAwait(false);
                if (ReferenceEquals(model, _modelReady) || loads != Volatile.Read(ref _loadsStarted)) return answer;
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested && !ReferenceEquals(model, _modelReady) && loads == Volatile.Read(ref _loadsStarted)) { }
        }
    }

    // Edits, closes and reloads reach the worker one at a time. A request that finds another in its way waits here, where
    // neither its own timing nor the worker's shows it, so a wait that was not immediate is measured and names what held it.
    private async Task EnterLifecycleAsync(CancellationToken cancellationToken, [CallerMemberName] string operation = "")
    {
        var entered = _lifecycle.WaitAsync(cancellationToken);
        if (!entered.IsCompletedSuccessfully)
        {
            long started = PerfMonitor.Now;
            string holder = _lifecycleHolder;
            await entered.ConfigureAwait(false);
            _perf.RecordSince(PerfAreas.Wait, operation + ", for the worker connection", started, "held by " + holder);
        }
        _lifecycleHolder = operation;
    }

    // What the worker measured as slow is reported here, in the same log as what the IDE measured. The language service
    // does not depend on it: a worker that cannot be asked about its performance is still a worker.
    private void AttachDiagnostics(JsonRpc rpc)
    {
        try
        {
            _diagnostics = rpc.Attach<IWorkerDiagnosticsRpc>();
            _diagnostics.SlowOperationReported += (_, operation) => _perf.Publish(operation);
        }
        catch (Exception) { _diagnostics = null; }
    }

    /// <summary>The worker's own measurements as a table, or null when no worker is connected or it does not answer.</summary>
    /// <param name="timeout">How long to wait for the answer before taking it as none: 5 seconds unless given.</param>
    public async Task<string?> GetWorkerPerformanceReportAsync(bool reset = false, CancellationToken cancellationToken = default, TimeSpan? timeout = null)
    {
        if (_diagnostics is not { } diagnostics || !IsWorkerRunning) return null;
        try { return await diagnostics.GetPerformanceReportAsync(reset, cancellationToken).WaitAsync(timeout ?? TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested) { return null; }
    }

    private async Task StartWorkerAsync(string workspacePath, CancellationToken cancellationToken)
    {
        var hostPath = _hostPath ?? FindHost();
        if (!File.Exists(hostPath)) throw new FileNotFoundException("WorkspaceHost is missing. Build and package the WorkspaceHost output directory with the application.", hostPath);
        var worker = new WorkerProcessHost(new(hostPath, $"wpfstudio-{Environment.ProcessId}-{Guid.NewGuid():N}", ConnectTimeout)
        {
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(workspacePath))!,
            Arguments = ["--workspace", Path.GetFullPath(workspacePath)],
            KillProcessTree = true,
            ConfigureStart = ProcessRunner.ClearInheritedToolchain,
            // Launched through whatever dotnet is on PATH, which may be a shim that starts the real host as a child.
            VerifyServerProcess = false
        });
        worker.Exited += () =>
        {
            if (ReferenceEquals(_worker, worker) && !_disposed)
            {
                SemanticStateChanged?.Invoke(this, EventArgs.Empty);
                NotifyNameProjectionChanged();
                ProjectErrorsChanged?.Invoke(this, EventArgs.Empty);
                WorkerExited?.Invoke(this, worker.ExitReason);
            }
        };
        _stoppedWorkerError = "";
        _worker = worker;
        try
        {
            worker.Start();
            await worker.ConnectAsync(cancellationToken).ConfigureAwait(false);
            _rpc = new JsonRpc(worker.Pipe);
            _proxy = _rpc.Attach<IWorkspaceRpc>();
            AttachDiagnostics(_rpc);
            var rpc = _rpc;
            _proxy.SemanticStateChanged += (_, _) =>
            {
                if (ReferenceEquals(_rpc, rpc) && ReferenceEquals(_worker, worker) && !_disposed)
                {
                    SemanticStateChanged?.Invoke(this, EventArgs.Empty);
                    NotifyNameProjectionChanged();
                }
            };
            _proxy.ProjectDiagnosticsChanged += (_, _) =>
            {
                if (ReferenceEquals(_rpc, rpc) && ReferenceEquals(_worker, worker) && !_disposed)
                    ProjectDiagnosticsChanged?.Invoke(this, EventArgs.Empty);
            };
            _proxy.ProjectErrorsChanged += (_, _) =>
            {
                if (ReferenceEquals(_rpc, rpc) && ReferenceEquals(_worker, worker) && !_disposed)
                    ProjectErrorsChanged?.Invoke(this, EventArgs.Empty);
            };
            _rpc.StartListening();
            if (_extensionAnalyzers.Paths.Count > 0)
            {
                await _proxy.SetExtensionAnalyzersAsync(_extensionAnalyzers, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            // A refused or failed connection says why itself; anything else is explained by what the worker wrote, if by anything.
            var error = exception is WorkerConnectionException ? exception.Message : $"{exception.Message} {WorkerError}";
            StopWorker();
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException($"Workspace worker failed to connect. {error}", exception);
        }
    }

    private static string FindHost()
    {
        // Development and test launches can locate the separately-built worker without changing runtime packaging.
        var current = typeof(WorkspaceClient).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";
        return WorkerHostLocator.Find("WpfStudio.WorkspaceHost", "WorkspaceHost", "net10.0", [current, "Debug", "Release"], [".dll"], []);
    }

    // Kills the worker and goes on. A solution can be closed while one stopped before it is still ending, a load that was
    // cancelled say, so what is still ending is kept for that wait.
    private void StopWorker()
    {
        if (DetachWorker() is not { } worker) return;
        var stopped = worker.StopAsync(TimeSpan.Zero);
        _stopping = _stopping.IsCompleted ? stopped : Task.WhenAll(_stopping, stopped);
    }

    // The worker's working directory is the workspace, and a killed process takes a moment to exit, longer with Server GC.
    // Waiting for it means the folder is free once a solution is closed.
    private Task StopWorkerAndWaitAsync()
    {
        StopWorker();
        return _stopping;
    }

    private WorkerProcessHost? DetachWorker()
    {
        var worker = _worker;
        if (worker is not null) _stoppedWorkerError = worker.ErrorTail;
        _worker = null;
        _hasModel = false;
        _proxy = null;
        _diagnostics = null;
        _rpc?.Dispose(); _rpc = null;
        lock (_bufferGate) { _acceptedDocumentTexts.Clear(); _unansweredDocuments.Clear(); }
        if (worker is not null)
        {
            SemanticStateChanged?.Invoke(this, EventArgs.Empty);
            NotifyNameProjectionChanged();
            ProjectErrorsChanged?.Invoke(this, EventArgs.Empty);
        }
        return worker;
    }

    public async ValueTask DisposeAsync()
    {
        _shutdown.Cancel();
        // Cancelling the shutdown token ends every bounded call. A caller that still holds the lock after that is
        // stuck in the worker; killing the worker is what releases it, so do not wait forever to do so.
        bool acquired = await _lifecycle.WaitAsync(_disposeTimeout).ConfigureAwait(false);
        try { if (_disposed) return; _disposed = true; await StopWorkerAndWaitAsync().ConfigureAwait(false); }
        finally { if (acquired) _lifecycle.Release(); }
    }
}
