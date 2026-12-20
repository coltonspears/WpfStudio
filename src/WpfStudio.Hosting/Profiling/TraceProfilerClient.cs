using StreamJsonRpc;
using StreamJsonRpc.Protocol;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Hosting.Profiling;

/// <summary>
/// The application's one performance profiler. The engine runs in a worker process that starts with the first call and
/// lives as long as this client, so everything that goes through it works on the same recordings and open traces.
/// A worker that is lost takes those with it; the next call starts a new one, and <see cref="Changed"/> says so.
/// </summary>
public sealed class TraceProfilerClient(string? hostPath = null) : ISharedTraceProfiler, IAsyncDisposable
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromMinutes(2);
    /// <summary>Stopping waits for the runtime to describe its methods, and opening reads a whole trace: both scale with the recording.</summary>
    private static readonly TimeSpan LongTimeout = TimeSpan.FromMinutes(20);
    private readonly SemaphoreSlim _start = new(1, 1);
    private Worker? _worker;
    private bool _disposed;

    public event EventHandler<TraceChange>? Changed;

    /// <summary>The worker's process id while one is running: what a process list leaves out, and what a diagnostic names.</summary>
    public int? WorkerProcessId => Volatile.Read(ref _worker) is { IsConnected: true } worker ? worker.ProcessId : null;

    public Task<IReadOnlyList<ProfileProcess>> GetTraceableProcessesAsync(CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetTraceableProcessesAsync(t), cancellationToken);

    public async Task<TraceRecordingStatus> StartRecordingAsync(TraceRecordingRequest request, CancellationToken cancellationToken = default)
    {
        var status = await CallAsync((p, t) => p.StartRecordingAsync(request, t), cancellationToken).ConfigureAwait(false);
        Raise(new(TraceChangeKind.RecordingStarted, status.RecordingId, Recording: status));
        return status;
    }

    public Task<TraceRecordingStatus> GetRecordingStatusAsync(string recordingId, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetRecordingStatusAsync(recordingId, t), cancellationToken);

    public async Task<TraceSummary> StopRecordingAsync(string recordingId, CancellationToken cancellationToken = default)
    {
        TraceSummary summary;
        // The engine forgets a recording the moment it is asked to stop it, whether or not a trace comes out.
        try
        {
            summary = await CallAsync((p, t) => p.StopRecordingAsync(recordingId, t), cancellationToken, LongTimeout).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not ObjectDisposedException)
        {
            Raise(new(TraceChangeKind.RecordingEnded, recordingId));
            throw;
        }
        Raise(new(TraceChangeKind.RecordingEnded, recordingId));
        Raise(new(TraceChangeKind.TraceOpened, summary.SessionId, Trace: summary));
        return summary;
    }

    public async Task CancelRecordingAsync(string recordingId, CancellationToken cancellationToken = default)
    {
        await CallAsync(async (p, t) =>
        {
            await p.CancelRecordingAsync(recordingId, t).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
        Raise(new(TraceChangeKind.RecordingEnded, recordingId));
    }

    public Task<IReadOnlyList<TraceRecordingStatus>> GetRecordingsAsync(CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetRecordingsAsync(t), cancellationToken);
    public Task<IReadOnlyList<TraceSessionInfo>> GetOpenTracesAsync(CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetOpenTracesAsync(t), cancellationToken);

    public async Task<TraceSummary> OpenTraceAsync(string path, CancellationToken cancellationToken = default)
    {
        var summary = await CallAsync((p, t) => p.OpenTraceAsync(path, t), cancellationToken, LongTimeout).ConfigureAwait(false);
        Raise(new(TraceChangeKind.TraceOpened, summary.SessionId, Trace: summary));
        return summary;
    }

    public Task<TraceSummary> GetSummaryAsync(string sessionId, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetSummaryAsync(sessionId, t), cancellationToken);

    public async Task CloseTraceAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        await CallAsync(async (p, t) =>
        {
            await p.CloseTraceAsync(sessionId, t).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
        Raise(new(TraceChangeKind.TraceClosed, sessionId));
    }

    public Task<TraceCallTree> GetCallTreeAsync(TraceCallTreeRequest request, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetCallTreeAsync(request, t), cancellationToken);
    public Task<TraceHotSpots> GetHotSpotsAsync(TraceHotSpotRequest request, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetHotSpotsAsync(request, t), cancellationToken);
    public Task<TraceMethodDetails> GetMethodAsync(TraceMethodRequest request, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetMethodAsync(request, t), cancellationToken);
    public Task<TraceFlameGraph> GetFlameGraphAsync(TraceFlameRequest request, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetFlameGraphAsync(request, t), cancellationToken);
    public Task<TraceTimeline> GetTimelineAsync(TraceTimelineRequest request, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetTimelineAsync(request, t), cancellationToken);
    public Task<TraceEventPage> GetEventsAsync(TraceEventQuery query, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetEventsAsync(query, t), cancellationToken);
    public Task<TraceEventGroups> GetEventGroupsAsync(TraceEventQuery query, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetEventGroupsAsync(query, t), cancellationToken);
    public Task<TraceEventDetails> GetEventAsync(TraceEventRequest request, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.GetEventAsync(request, t), cancellationToken);
    public Task<TraceComparison> CompareAsync(TraceCompareRequest request, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.CompareAsync(request, t), cancellationToken);
    public Task<string> ExportAsync(TraceExportRequest request, CancellationToken cancellationToken = default) => CallAsync((p, t) => p.ExportAsync(request, t), cancellationToken, LongTimeout);

    /// <summary>Ends the worker, and with it every recording. The recorded processes keep running.</summary>
    public async ValueTask DisposeAsync()
    {
        Worker? worker;
        await _start.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            (worker, _worker) = (_worker, null);
        }
        finally
        {
            _start.Release();
        }
        if (worker is not null)
        {
            worker.DetachLost();
            await worker.StopAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> CallAsync<T>(Func<ITraceProfiler, CancellationToken, Task<T>> call, CancellationToken token, TimeSpan? timeout = null)
    {
        var worker = await WorkerAsync(token).ConfigureAwait(false);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(timeout ?? CallTimeout);
        try
        {
            return await call(worker.Proxy, budget.Token).ConfigureAwait(false);
        }
        // The worker honours cancellation, so a call that ran out of time has stopped there too: the worker and
        // everything else it holds stay usable.
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException($"The profiler did not answer within {(timeout ?? CallTimeout).TotalMinutes:0} minutes.");
        }
        catch (RemoteInvocationException ex)
        {
            throw Translate(ex);
        }
        catch (Exception ex) when (ex is ConnectionLostException or ObjectDisposedException)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await DropAsync(worker).ConfigureAwait(false);
            throw new InvalidOperationException("The profiling worker stopped. Its recordings and open traces are gone; trace files already written are still on disk and can be opened again. " + worker.ErrorTail, ex);
        }
    }

    /// <summary>
    /// The engine reports a wrong argument and a wrong state differently, and callers tell their users different things
    /// for each. The error's type name crosses the pipe; the exception itself does not.
    /// </summary>
    private static Exception Translate(RemoteInvocationException ex)
    {
        string? type = (ex.DeserializedErrorData as CommonErrorData)?.TypeName;
        if (type is null) return new InvalidOperationException(ex.Message, ex);
        if (type.EndsWith(nameof(ArgumentException), StringComparison.Ordinal) || type.EndsWith(nameof(ArgumentOutOfRangeException), StringComparison.Ordinal)) return new ArgumentException(ex.Message, ex);
        if (type.EndsWith(nameof(FileNotFoundException), StringComparison.Ordinal) || type.EndsWith(nameof(DirectoryNotFoundException), StringComparison.Ordinal)) return new FileNotFoundException(ex.Message, ex);
        if (type.EndsWith(nameof(InvalidDataException), StringComparison.Ordinal)) return new InvalidDataException(ex.Message, ex);
        if (type.EndsWith(nameof(UnauthorizedAccessException), StringComparison.Ordinal)) return new UnauthorizedAccessException(ex.Message, ex);
        return new InvalidOperationException(ex.Message, ex);
    }

    private async Task<Worker> WorkerAsync(CancellationToken token)
    {
        await _start.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_worker is { IsConnected: true } running) return running;
            var lost = _worker;
            _worker = null;
            if (lost is not null)
            {
                lost.DetachLost();
                await lost.StopAsync().ConfigureAwait(false);
            }
            var path = hostPath ?? Path.Combine(AppContext.BaseDirectory, "ProfilingHost", "WpfStudio.ProfilingHost.dll");
            var worker = await Worker.StartAsync(path, token).ConfigureAwait(false);
            worker.AttachLost(() => _ = DropAsync(worker));
            return _worker = worker;
        }
        finally
        {
            _start.Release();
        }
    }

    /// <summary>Forgets a worker that stopped by itself, once, however many calls noticed.</summary>
    private async Task DropAsync(Worker worker)
    {
        await _start.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(_worker, worker)) return;
            _worker = null;
        }
        finally
        {
            _start.Release();
        }
        worker.DetachLost();
        await worker.StopAsync().ConfigureAwait(false);
        Raise(new(TraceChangeKind.Reset, ""));
    }

    private void Raise(TraceChange change)
    {
        // A listener that fails must not turn a finished call into a failed one.
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((EventHandler<TraceChange>)handler)(this, change);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                System.Diagnostics.Trace.TraceError("A trace profiler listener failed: " + ex);
            }
        }
    }

    private sealed class Worker
    {
        private readonly WorkerProcessHost _process;
        private readonly JsonRpc _rpc;
        private Action? _lostHandler;
        private int _stopped;

        private Worker(WorkerProcessHost process, JsonRpc rpc, ITraceProfiler proxy)
        {
            (_process, _rpc, Proxy) = (process, rpc, proxy);
            rpc.Disconnected += OnDisconnected;
        }

        private void OnDisconnected(object? sender, JsonRpcDisconnectedEventArgs args)
        {
            if (Volatile.Read(ref _stopped) == 0) Lost?.Invoke();
        }

        public void AttachLost(Action handler)
        {
            DetachLost();
            _lostHandler = handler;
            Lost += handler;
        }

        public void DetachLost()
        {
            if (Interlocked.Exchange(ref _lostHandler, null) is { } handler)
            {
                Lost -= handler;
            }
        }

        public event Action? Lost;
        public ITraceProfiler Proxy { get; }
        public bool IsConnected => Volatile.Read(ref _stopped) == 0 && !_rpc.IsDisposed && !_rpc.Completion.IsCompleted;
        public string ErrorTail => _process.ErrorTail;
        public int ProcessId => _process.ProcessId;

        public static async Task<Worker> StartAsync(string path, CancellationToken token)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("The profiling worker is missing. Build WpfStudio or reinstall the portable package.", path);
            // Prefer the apphost so a self-contained portable worker does not depend on dotnet on PATH.
            if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.ChangeExtension(path, ".exe"))) path = Path.ChangeExtension(path, ".exe");
            // Who serves the pipe is a question for Windows, where the application runs. The suites that run this client
            // elsewhere get a pipe that is a socket only this user can open, without that second check.
            var process = new WorkerProcessHost(new(path, "WpfStudio-Tracing-" + Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(20))
            { Arguments = ["--mode", "trace"], VerifyServerProcess = OperatingSystem.IsWindows() });
            try
            {
                process.Start();
                await process.ConnectAsync(token).ConfigureAwait(false);
                // Must match the worker's formatter (WpfStudio.ProfilingHost).
                var rpc = new JsonRpc(new HeaderDelimitedMessageHandler(process.Pipe, process.Pipe, new SystemTextJsonFormatter()));
                var proxy = rpc.Attach<ITraceProfiler>();
                var worker = new Worker(process, rpc, proxy);
                rpc.StartListening();
                return worker;
            }
            catch (WorkerConnectionException ex)
            {
                await process.StopAsync(TimeSpan.Zero).ConfigureAwait(false);
                throw new InvalidOperationException(ex.ExitCode is { } code ? $"The profiling worker exited with code {code} before connecting. {ex.ErrorTail}" : "The profiling worker did not connect. " + ex.ErrorTail, ex);
            }
            catch
            {
                await process.StopAsync(TimeSpan.Zero).ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>Closing the pipe lets the worker stop its recordings and finish their files before it exits.</summary>
        public async Task StopAsync()
        {
            if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
            DetachLost();
            _rpc.Disconnected -= OnDisconnected;
            _rpc.Dispose();
            await _process.StopAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        }
    }
}
