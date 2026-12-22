using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Diagnostics.NETCore.Client;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Profiling.Tracing;

/// <summary>
/// Records and analyzes traces in this process. Recordings run side by side; analysis of every open trace goes through
/// one gate, so a long question never runs next to another one on the same data.
/// </summary>
public sealed class TraceProfilerEngine : ITraceProfiler, IAsyncDisposable
{
    /// <summary>A trace is held in memory whole. This many is enough to compare a few runs without exhausting the worker.</summary>
    public const int MaxOpenTraces = 8;
    /// <summary>The runtime hint of a process that is recorded with Windows event tracing.</summary>
    public const string FrameworkHint = ".NET Framework";
    /// <summary>Appended to the hint when this process may not start an event tracing session, so a list can say so before anyone tries.</summary>
    public const string NeedsAdministratorHint = " (run WpfStudio as administrator to record)";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, ITraceRecording> _recordings = new(StringComparer.Ordinal);
    /// <summary>Processes a recording is connecting to: not in <see cref="_recordings"/> yet, and not free either.</summary>
    private readonly HashSet<int> _starting = [];
    private readonly Dictionary<string, TraceAnalysis> _sessions = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];
    private bool _disposed;

    public Task<IReadOnlyList<ProfileProcess>> GetTraceableProcessesAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<ProfileProcess>>(() =>
    {
        var result = new List<ProfileProcess>();
        var modern = DiagnosticsClient.GetPublishedProcesses().ToHashSet();
        foreach (int id in modern)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (id == Environment.ProcessId) continue;
            try
            {
                using var process = Process.GetProcessById(id);
                result.Add(new(id, process.ProcessName, process.StartTime.ToUniversalTime().Ticks, process.WorkingSet64, ".NET"));
            }
            // It ended between the listing and the lookup, or belongs to someone else.
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }
        // The desktop runtime announces itself nowhere, so its processes are found by the runtime library they loaded.
        if (OperatingSystem.IsWindows())
        {
            string hint = EtwTraceRecorder.CanRecord ? FrameworkHint : FrameworkHint + NeedsAdministratorHint;
            foreach (var process in Process.GetProcesses())
                using (process)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (process.Id == Environment.ProcessId || modern.Contains(process.Id) || !EtwTraceRecorder.IsFrameworkProcess(process)) continue;
                    try
                    {
                        result.Add(new(process.Id, process.ProcessName, process.StartTime.ToUniversalTime().Ticks, process.WorkingSet64, hint));
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
                }
        }
        return result.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id).ToArray();
    }, cancellationToken);

    public async Task<TraceRecordingStatus> StartRecordingAsync(TraceRecordingRequest request, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Connecting takes a while, and the workbench and an agent can both ask meanwhile. The process is taken before
        // the connection starts, so the second request is refused instead of both finding nothing recording yet.
        if (request.ProcessId is int id)
            lock (_starting)
            {
                if (_starting.Contains(id) || _recordings.Values.Any(r => r.ProcessId == id && !r.TargetExited))
                    throw new InvalidOperationException($"Process {id} is already being recorded. Stop that recording first.");
                _starting.Add(id);
            }
        try
        {
            ITraceRecording recorder = UsesEventTracing(request)
                ? await Task.Run(() => EtwTraceRecorder.Start(request), cancellationToken).ConfigureAwait(false)
                : await TraceRecorder.StartAsync(request, cancellationToken).ConfigureAwait(false);
            _recordings[recorder.Id] = recorder;
            return recorder.Status();
        }
        finally
        {
            if (request.ProcessId is int started) lock (_starting) _starting.Remove(started);
        }
    }

    public Task<TraceRecordingStatus> GetRecordingStatusAsync(string recordingId, CancellationToken cancellationToken = default) => Task.FromResult(Recording(recordingId).Status());

    public async Task<TraceSummary> StopRecordingAsync(string recordingId, CancellationToken cancellationToken = default)
    {
        if (!_recordings.TryRemove(recordingId, out var recorder)) throw Unknown("recording", recordingId);
        string path = await recorder.StopAsync(cancellationToken).ConfigureAwait(false);
        if (new FileInfo(path).Length == 0)
        {
            File.Delete(path);
            throw new InvalidOperationException("Nothing was recorded: the process ended before it sent any data.");
        }
        return await OpenAsync(path, recorded: true, recorder.ProcessId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A .NET Framework process is recorded with Windows event tracing; everything else through the diagnostics
    /// connection of its runtime. A process that has both runtimes in it is recorded as modern .NET.
    /// </summary>
    private static bool UsesEventTracing(TraceRecordingRequest request)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (request.Launch is { } launch) return !string.IsNullOrWhiteSpace(launch.FileName) && EtwTraceRecorder.IsFrameworkExecutable(launch.FileName);
        return request.ProcessId is int id && !DiagnosticsClient.GetPublishedProcesses().Contains(id) && EtwTraceRecorder.IsFrameworkProcess(id);
    }

    public async Task CancelRecordingAsync(string recordingId, CancellationToken cancellationToken = default)
    {
        if (!_recordings.TryRemove(recordingId, out var recorder)) return;
        await recorder.DisposeAsync().ConfigureAwait(false);
        foreach (string file in recorder.Files)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public Task<IReadOnlyList<TraceRecordingStatus>> GetRecordingsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<TraceRecordingStatus>>([.. _recordings.Values.OrderBy(r => r.StartedAt).Select(r => r.Status())]);

    public Task<IReadOnlyList<TraceSessionInfo>> GetOpenTracesAsync(CancellationToken cancellationToken = default) => Run<IReadOnlyList<TraceSessionInfo>>(() =>
        [.. _order.Select(id => _sessions[id].Model).Zip(_order, (m, id) => new TraceSessionInfo(id, m.Source, m.ProcessName, m.ProcessId, m.StartedAt, m.DurationMs, m.SampleTime.Length))], cancellationToken);

    public Task<TraceSummary> OpenTraceAsync(string path, CancellationToken cancellationToken = default) => OpenAsync(path, recorded: false, null, cancellationToken);

    private Task<TraceSummary> OpenAsync(string path, bool recorded, int? processId, CancellationToken cancellationToken) => Run(() =>
    {
        // A recording that was just stopped is over and its file is whole. With no room to show it, the answer says where it is.
        if (_sessions.Count >= MaxOpenTraces)
            throw new InvalidOperationException(recorded
                ? $"{MaxOpenTraces} traces are open, so this one was not opened. The recording is saved as {path}: close a trace, then open that file."
                : $"{MaxOpenTraces} traces are open. Close one before opening another.");
        var model = TraceFileReader.Read(path, cancellationToken, processId);
        string id = Guid.NewGuid().ToString("N")[..12];
        var analysis = new TraceAnalysis(model, id);
        var summary = analysis.GetSummary(cancellationToken);
        _sessions[id] = analysis;
        _order.Add(id);
        return summary;
    }, cancellationToken);

    public Task<TraceSummary> GetSummaryAsync(string sessionId, CancellationToken cancellationToken = default) => Run(() => Session(sessionId).GetSummary(cancellationToken), cancellationToken);

    public Task CloseTraceAsync(string sessionId, CancellationToken cancellationToken = default) => Run(() =>
    {
        if (!_sessions.Remove(sessionId)) return false;
        _order.Remove(sessionId);
        // A trace is hundreds of megabytes of arrays that nothing refers to any more. This process exists to hold
        // traces, so it gives the memory back now rather than whenever the next collection happens to run.
        GC.Collect();
        return true;
    }, cancellationToken);

    public Task<TraceCallTree> GetCallTreeAsync(TraceCallTreeRequest request, CancellationToken cancellationToken = default) =>
        Run(() => Session(request.SessionId).GetCallTree(request, cancellationToken), cancellationToken);

    public Task<TraceHotSpots> GetHotSpotsAsync(TraceHotSpotRequest request, CancellationToken cancellationToken = default) =>
        Run(() => Session(request.SessionId).GetHotSpots(request, cancellationToken), cancellationToken);

    public Task<TraceMethodDetails> GetMethodAsync(TraceMethodRequest request, CancellationToken cancellationToken = default) =>
        Run(() => Session(request.SessionId).GetMethod(request, cancellationToken), cancellationToken);

    public Task<TraceFlameGraph> GetFlameGraphAsync(TraceFlameRequest request, CancellationToken cancellationToken = default) =>
        Run(() => Session(request.SessionId).GetFlameGraph(request, cancellationToken), cancellationToken);

    public Task<TraceTimeline> GetTimelineAsync(TraceTimelineRequest request, CancellationToken cancellationToken = default) =>
        Run(() => Session(request.SessionId).GetTimeline(request, cancellationToken), cancellationToken);

    public Task<TraceEventPage> GetEventsAsync(TraceEventQuery query, CancellationToken cancellationToken = default) =>
        Run(() => Session(query.SessionId).GetEvents(query, cancellationToken), cancellationToken);

    public Task<TraceEventGroups> GetEventGroupsAsync(TraceEventQuery query, CancellationToken cancellationToken = default) =>
        Run(() => Session(query.SessionId).GetEventGroups(query, cancellationToken), cancellationToken);

    public Task<TraceEventDetails> GetEventAsync(TraceEventRequest request, CancellationToken cancellationToken = default) =>
        Run(() => Session(request.SessionId).GetEvent(request.EventId), cancellationToken);

    public Task<TraceComparison> CompareAsync(TraceCompareRequest request, CancellationToken cancellationToken = default) =>
        Run(() => Session(request.SessionId).Compare(Session(request.BaselineSessionId), request, cancellationToken), cancellationToken);

    public Task<string> ExportAsync(TraceExportRequest request, CancellationToken cancellationToken = default) => Run(() =>
    {
        var model = Session(request.SessionId).Model;
        if (string.IsNullOrWhiteSpace(request.Path)) throw new ArgumentException("Choose a file to export to.");
        string path = Path.GetFullPath(request.Path);
        if (Path.GetDirectoryName(path) is { Length: > 0 } directory) Directory.CreateDirectory(directory);
        string format = request.Format.ToLowerInvariant();
        bool windows = TraceFileReader.IsEventTrace(model.Source);
        switch (format)
        {
            // The recording itself, in the format it was made in. Either name asks for it, so a caller need not know which runtime the process had.
            case "nettrace" or "etl" or "recording":
                if (format == "nettrace" && windows) throw new ArgumentException("This trace is a Windows event trace of a .NET Framework process, not an EventPipe recording. Export it as etl, or as speedscope.");
                if (format == "etl" && !windows) throw new ArgumentException("This trace is an EventPipe recording, not a Windows event trace. Export it as nettrace, or as speedscope.");
                if (string.Equals(path, model.Source, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) break;
                File.Copy(model.Source, path, overwrite: true);
                // A recording whose two parts could not be made one file keeps the runtime's part beside it.
                if (windows && EtwTraceRecorder.RundownPath(model.Source) is var rundown && File.Exists(rundown)) File.Copy(rundown, EtwTraceRecorder.RundownPath(path), overwrite: true);
                break;
            case "speedscope":
                SpeedscopeExport.Write(model, path, cancellationToken);
                break;
            default:
                throw new ArgumentException($"'{request.Format}' is not an export format. Use recording (a copy of the recorded file), nettrace, etl or speedscope.");
        }
        return path;
    }, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            _sessions.Clear();
            _order.Clear();
        }
        finally
        {
            _gate.Release();
        }
        foreach (var recorder in _recordings.Values) await recorder.DisposeAsync().ConfigureAwait(false);
        _recordings.Clear();
    }

    private ITraceRecording Recording(string id) => _recordings.TryGetValue(id, out var recorder) ? recorder : throw Unknown("recording", id);

    private TraceAnalysis Session(string id) => _sessions.TryGetValue(id, out var session) ? session : throw Unknown("trace", id);

    private static InvalidOperationException Unknown(string kind, string id) => new($"There is no open {kind} '{id}'. It was closed, or the profiler restarted.");

    private async Task<T> Run<T>(Func<T> action, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return await Task.Run(action, token).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}
