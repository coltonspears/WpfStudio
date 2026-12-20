using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Options;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Core;
using WpfStudio.Core.ChoiceInputs;

namespace WpfStudio.App.Features.Performance;

/// <summary>What the performance workbench asks of the shell.</summary>
public interface IPerformanceHost
{
    /// <summary>Opens the source of a method named as a trace names it, or says in the status bar why it cannot.</summary>
    Task GoToMethodAsync(string method);
}

/// <summary>A program of the open solution that can be started and recorded from its first instruction.</summary>
public sealed record TraceLaunchTarget(string Name, string Path);

/// <summary>
/// The performance workbench: records .NET processes and reads the traces. It shares one profiler with the tools
/// offered to agents, so a recording an agent starts appears here and a trace opened here is one an agent can read.
/// This file owns recordings and open traces; the Views partial owns what is shown of the selected trace.
/// </summary>
public sealed partial class PerformanceProfilerViewModel : ObservableObject, IAsyncDisposable
{
    public const int OverviewView = 0, FlameView = 1, CallTreeView = 2, HotSpotsView = 3, EventsView = 4, CompareView = 5;
    private readonly ISharedTraceProfiler _profiler;
    private readonly IFileDialogService _files;
    private readonly IClipboardService _clipboard;
    private readonly IUiDispatcher _dispatcher;
    private readonly IMessenger _messenger;
    private readonly string _traceDirectory;
    private readonly CancellationTokenSource _lifetime = new();
    private IPerformanceHost? _host;
    private Task? _polling;
    private bool _initialized, _disposed;
    /// <summary>The session to show as soon as its tab exists: the one this workbench just recorded or opened.</summary>
    private string? _pendingSession;

    public PerformanceProfilerViewModel(ISharedTraceProfiler profiler, IFileDialogService files, IClipboardService clipboard, IUiDispatcher dispatcher, IMessenger messenger, IOptions<StudioPaths> paths)
    {
        _profiler = profiler;
        _files = files;
        _clipboard = clipboard;
        _dispatcher = dispatcher;
        _messenger = messenger;
        _traceDirectory = Path.Combine(paths.Value.DataDirectory, "traces");
        profiler.Changed += ProfilerChanged;
        messenger.Register<PerformanceProfilerViewModel, WorkspaceChangedMessage>(this, static (model, message) => model.SetWorkspace(message.Workspace));
    }

    public void AttachHost(IPerformanceHost host) => _host = host;

    public ObservableCollection<ProfileProcess> Processes { get; } = [];
    public ObservableCollection<TraceLaunchTarget> LaunchTargets { get; } = [];
    public ObservableCollection<RecordingItem> Recordings { get; } = [];
    public ObservableCollection<TraceTab> Traces { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial ProfileProcess? SelectedProcess { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTrace))]
    public partial TraceTab? SelectedTrace { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Record a running .NET process, start a program under the profiler, or open a trace file.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(LaunchCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenTraceCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string BusyMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowOptions { get; set; }

    /// <summary>Allocation samples with their stacks: what allocates, at a small cost while recording.</summary>
    [ObservableProperty]
    public partial bool RecordAllocations { get; set; } = true;

    /// <summary>Activities of every ActivitySource. The target then creates activities it would otherwise skip.</summary>
    [ObservableProperty]
    public partial bool RecordSpans { get; set; } = true;

    /// <summary>More EventSource providers, in dotnet-trace syntax, separated by commas or spaces.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProvidersProblem))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(LaunchCommand))]
    public partial string ExtraProviders { get; set; } = "";

    /// <summary>The first provider entry the recorder could not read, said while it is typed; recording waits until it is fixed.</summary>
    public string? ProvidersProblem => ChoiceInputProviders.Problem(ExtraProviders);
    public bool IsIdle => !IsBusy;
    public bool HasTrace => SelectedTrace is not null;
    public bool HasRecordings => Recordings.Count > 0;
    public bool HasLaunchTargets => LaunchTargets.Count > 0;
    public bool HasSeveralTraces => Traces.Count > 1;
    public string TraceDirectory => _traceDirectory;

    partial void OnSelectedTraceChanged(TraceTab? value) => ShowTrace(value);

    /// <summary>Called when the workbench is first shown: lists processes, and picks up what agents already recorded or opened.</summary>
    public async Task InitializeAsync()
    {
        if (_initialized || _disposed) return;
        _initialized = true;
        try
        {
            await RefreshProcessesAsync();
            foreach (var recording in await _profiler.GetRecordingsAsync(_lifetime.Token)) AddRecording(recording);
            foreach (var trace in await _profiler.GetOpenTracesAsync(_lifetime.Token)) AddTrace(Tab(trace));
            SelectedTrace ??= Traces.LastOrDefault();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            _initialized = false;
            Status = ex.Message;
        }
    }

    private bool CanRecord() => !_disposed && !IsBusy;
    private bool CanStart() => CanRecord() && SelectedProcess is not null && ProvidersProblem is null;
    // Opening a saved trace reads no providers, so only a new recording waits for them.
    private bool CanLaunch() => CanRecord() && ProvidersProblem is null;

    [RelayCommand]
    private async Task RefreshProcessesAsync()
    {
        try
        {
            var processes = await _profiler.GetTraceableProcessesAsync(_lifetime.Token);
            // Read after the answer: the list of the first refresh arrives while the reader may already have picked a process.
            var selected = SelectedProcess?.Id;
            Processes.Clear();
            foreach (var process in processes) Processes.Add(process);
            SelectedProcess = Processes.FirstOrDefault(process => process.Id == selected);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            Status = ex.Message;
        }
    }

    /// <summary>Records the selected running process.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartAsync() => SelectedProcess is { } process ? RecordAsync(new(_traceDirectory, ProcessId: process.Id, Options: Options()), "Connecting to " + process.Name + "…") : Task.CompletedTask;

    /// <summary>Starts a program and records it from its first instruction: a project of the solution, or a file the user picks.</summary>
    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private async Task LaunchAsync(TraceLaunchTarget? target)
    {
        string? path = target?.Path ?? await _files.OpenFileAsync("Start a .NET program under the profiler", "Programs|*.exe;*.dll|All files|*.*", LaunchTargets.Select(t => Path.GetDirectoryName(t.Path)).FirstOrDefault(Directory.Exists));
        if (path is null) return;
        if (!File.Exists(path))
        {
            Status = $"{Path.GetFileName(path)} has not been built yet. Build the project, then start it here.";
            return;
        }
        await RecordAsync(new(_traceDirectory, Launch: LaunchRequest(path), Options: Options()), "Starting " + Path.GetFileName(path) + "…");
    }

    /// <summary>An apphost next to a managed assembly is the program; an assembly without one runs under the dotnet host.</summary>
    internal static TraceLaunchRequest LaunchRequest(string path)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return new(path, WorkingDirectory: directory);
        string host = Path.ChangeExtension(path, ".exe");
        return File.Exists(host) ? new(host, WorkingDirectory: directory) : new("dotnet", [path], directory);
    }

    private TraceRecordingOptions Options() => new(SampleCpu: true, Allocations: RecordAllocations, Spans: RecordSpans,
        Providers: ExtraProviders.Split([',', ' ', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is { Length: > 0 } providers ? providers : null);

    private async Task RecordAsync(TraceRecordingRequest request, string message)
    {
        IsBusy = true;
        BusyMessage = message;
        try
        {
            Directory.CreateDirectory(_traceDirectory);
            var status = await _profiler.StartRecordingAsync(request, _lifetime.Token);
            AddRecording(status);
            Status = $"Recording {status.ProcessName}. Use the application, then stop to see where the time went.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            Status = "Recording could not start: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
            BusyMessage = "";
        }
    }

    /// <summary>Stops a recording and opens what it recorded.</summary>
    [RelayCommand]
    private async Task StopAsync(RecordingItem? recording)
    {
        if (recording is null || recording.IsStopping) return;
        recording.IsStopping = true;
        Status = "Reading the trace of " + recording.Title + "…";
        try
        {
            var summary = await _profiler.StopRecordingAsync(recording.Id, _lifetime.Token);
            RemoveRecording(recording.Id);
            Select(summary);
            Status = Describe(summary);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            // The engine drops a recording it could not turn into a trace.
            RemoveRecording(recording.Id);
            Status = "The recording could not be read: " + ex.Message;
        }
    }

    /// <summary>Stops a recording and deletes its file.</summary>
    [RelayCommand]
    private async Task DiscardAsync(RecordingItem? recording)
    {
        if (recording is null || recording.IsStopping) return;
        recording.IsStopping = true;
        try
        {
            await _profiler.CancelRecordingAsync(recording.Id, _lifetime.Token);
            Status = "Recording discarded.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            Status = ex.Message;
        }
        RemoveRecording(recording.Id);
    }

    [RelayCommand(CanExecute = nameof(CanRecord))]
    private async Task OpenTraceAsync()
    {
        string? path = await _files.OpenFileAsync("Open a performance trace", "Performance traces|*.nettrace;*.etl|EventPipe traces (modern .NET)|*.nettrace|Windows event traces (.NET Framework)|*.etl|All files|*.*", Directory.Exists(_traceDirectory) ? _traceDirectory : null);
        if (path is not null) await OpenAsync(path);
    }

    /// <summary>Opens a trace file; a file that is already open is shown again instead.</summary>
    public async Task OpenAsync(string path)
    {
        if (Traces.FirstOrDefault(trace => trace.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } open)
        {
            SelectedTrace = open;
            return;
        }
        IsBusy = true;
        BusyMessage = "Reading " + Path.GetFileName(path) + "…";
        try
        {
            var summary = await _profiler.OpenTraceAsync(path, _lifetime.Token);
            Select(summary);
            Status = Describe(summary);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            Status = "The trace could not be opened: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
            BusyMessage = "";
        }
    }

    [RelayCommand]
    private async Task CloseTraceAsync(TraceTab? trace)
    {
        trace ??= SelectedTrace;
        if (trace is null) return;
        try
        {
            await _profiler.CloseTraceAsync(trace.SessionId, _lifetime.Token);
        }
        catch (OperationCanceledException) { }
        // Closed already, by an agent or with the worker: the tab goes either way.
        catch (Exception ex) when (IsExpected(ex)) { }
        RemoveTrace(trace.SessionId);
    }

    /// <summary>Writes the selected trace as a speedscope file, or copies the recording itself.</summary>
    [RelayCommand]
    private async Task ExportAsync(string? format)
    {
        if (SelectedTrace is not { } trace) return;
        bool speedscope = format == "speedscope";
        string name = Path.GetFileNameWithoutExtension(trace.Path);
        // A copy of the recording keeps its format: a Windows event trace for .NET Framework, an EventPipe trace for modern .NET.
        bool windows = trace.Path.EndsWith(".etl", StringComparison.OrdinalIgnoreCase);
        string? path = await _files.SaveFileAsync(speedscope ? "Export for speedscope" : "Save the trace", speedscope ? "speedscope JSON|*.speedscope.json" : windows ? "Windows event trace|*.etl" : "EventPipe trace|*.nettrace",
            name + (speedscope ? ".speedscope.json" : windows ? ".etl" : ".nettrace"));
        if (path is null) return;
        try
        {
            string written = await _profiler.ExportAsync(new(trace.SessionId, path, speedscope ? "speedscope" : "recording"), _lifetime.Token);
            Status = speedscope ? $"Exported to {written}. Open it at speedscope.app or in any viewer that reads the format." : "Saved to " + written;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            Status = "Export failed: " + ex.Message;
        }
    }

    [RelayCommand]
    private void ToggleOptions() => ShowOptions = !ShowOptions;

    // ------------------------------------------------------------------ What the shared profiler reports
    private void ProfilerChanged(object? sender, TraceChange change) => _dispatcher.Post(() =>
    {
        if (_disposed) return;
        switch (change.Kind)
        {
            case TraceChangeKind.RecordingStarted when change.Recording is { } recording:
                AddRecording(recording);
                break;
            case TraceChangeKind.RecordingEnded:
                RemoveRecording(change.Id);
            break;
            case TraceChangeKind.TraceOpened when change.Trace is { } trace:
                AddTrace(Tab(trace));
                if (_pendingSession == trace.SessionId || SelectedTrace is null) Select(trace);
                break;
            case TraceChangeKind.TraceClosed:
                RemoveTrace(change.Id);
            break;
            case TraceChangeKind.Reset:
                Recordings.Clear();
                Traces.Clear();
                SelectedTrace = null;
                NotifyLists();
                Status = "The profiling worker stopped, and its recordings and open traces went with it. Trace files that were saved are still on disk.";
                break;
        }
    });

    private void AddRecording(TraceRecordingStatus status)
    {
        if (Recordings.Any(recording => recording.Id == status.RecordingId)) return;
        var item = new RecordingItem(status);
        item.Update(status);
        Recordings.Add(item);
        NotifyLists();
        if (_polling is null or { IsCompleted: true }) _polling = PollAsync();
    }

    private void RemoveRecording(string id)
    {
        if (Recordings.FirstOrDefault(recording => recording.Id == id) is { } item) Recordings.Remove(item);
        NotifyLists();
    }

    private void AddTrace(TraceTab tab)
    {
        if (Traces.Any(trace => trace.SessionId == tab.SessionId)) return;
        Traces.Add(tab);
        NotifyLists();
    }

    private void RemoveTrace(string sessionId)
    {
        if (Traces.FirstOrDefault(trace => trace.SessionId == sessionId) is not { } tab) return;
        int index = Traces.IndexOf(tab);
        bool selected = ReferenceEquals(SelectedTrace, tab);
        Traces.Remove(tab);
        if (Baseline is { } baseline && baseline.SessionId == sessionId) Baseline = null;
        if (selected) SelectedTrace = Traces.Count == 0 ? null : Traces[Math.Min(index, Traces.Count - 1)];
        NotifyLists();
    }

    private void Select(TraceSummary summary)
    {
        _pendingSession = summary.SessionId;
        AddTrace(Tab(summary));
        SelectedTrace = Traces.First(trace => trace.SessionId == summary.SessionId);
        _pendingSession = null;
    }

    private void NotifyLists()
    {
        OnPropertyChanged(nameof(HasRecordings));
        OnPropertyChanged(nameof(HasSeveralTraces));
        OnPropertyChanged(nameof(BaselineChoices));
    }

    private static TraceTab Tab(TraceSummary summary) => new(summary.SessionId, summary.ProcessName, $"{summary.StartedAt.LocalDateTime:t} · {TraceFormat.Ms(summary.DurationMs)}", summary.Source);
    private static TraceTab Tab(TraceSessionInfo info) => new(info.SessionId, info.ProcessName, $"{info.StartedAt.LocalDateTime:t} · {TraceFormat.Ms(info.DurationMs)}", info.Source);

    private static string Describe(TraceSummary summary) => $"{TraceFormat.Ms(summary.DurationMs)} of {summary.ProcessName}: {summary.SampleCount:N0} samples on {summary.Threads.Count} threads" +
        (summary.Findings.Count(finding => finding.Severity is "High" or "Medium") is > 0 and var count ? $", {count} finding{(count == 1 ? "" : "s")} to review." : ".");

    /// <summary>While something records, its elapsed time, size and counters are read once a second.</summary>
    private async Task PollAsync()
    {
        try
        {
            while (Recordings.Count > 0 && !_disposed)
            {
                await Task.Delay(1000, _lifetime.Token);
                foreach (var recording in Recordings.Where(recording => !recording.IsStopping).ToArray())
                {
                    try
                    {
                        recording.Update(await _profiler.GetRecordingStatusAsync(recording.Id, _lifetime.Token));
                    }
                    // Stopped by an agent between the listing and the question; its end is reported separately.
                    catch (Exception ex) when (IsExpected(ex)) { }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void SetWorkspace(WorkspaceSnapshot? workspace)
    {
        LaunchTargets.Clear();
        // Modern .NET and .NET Framework programs are both recorded, each in its runtime's way; the profiler tells them apart.
        foreach (var project in workspace?.Projects ?? [])
            if (project is { IsExecutable: true, OutputPath: { Length: > 0 } output })
                LaunchTargets.Add(new(project.Name, output));
        OnPropertyChanged(nameof(HasLaunchTargets));
    }

    /// <summary>Failures the profiler reports in words meant for the user: nothing here is a defect to crash on.</summary>
    private static bool IsExpected(Exception ex) => ex is InvalidOperationException or ArgumentException or IOException or InvalidDataException or TimeoutException or UnauthorizedAccessException or NotSupportedException;

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        _profiler.Changed -= ProfilerChanged;
        _messenger.UnregisterAll(this);
        _lifetime.Cancel();
        _viewLoad?.Cancel();
        // The profiler itself belongs to the container: its recordings and traces end with the worker.
        return ValueTask.CompletedTask;
    }
}
