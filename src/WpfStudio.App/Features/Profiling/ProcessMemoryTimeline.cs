using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.App.Features.Profiling;

/// <summary>The selected process's memory over time, sampled once a second while the profiler is on screen.</summary>
public sealed partial class ProcessMemoryTimeline(IProcessMemorySampler sampler, IMemorySessionHost host, Action samplesChanged) : ObservableObject
{
    private const int MaxSamples = 3600;
    private readonly List<ProcessMemorySample> _samples = [];
    private CancellationTokenSource? _monitor;
    public IReadOnlyList<string> Windows { get; } = ["1 min", "5 min", "15 min", "1 hour"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial ProfileProcess? Process { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLiveSamples))]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial IReadOnlyList<ProcessMemorySample> LiveSamples { get; private set; } = [];

    [ObservableProperty]
    public partial string LiveMemoryText { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowSeconds))]
    public partial string Window { get; set; } = "5 min";

    /// <summary>Set by the pane while it is visible; sampling stops when nobody is looking.</summary>
    [ObservableProperty]
    public partial bool IsMonitorActive { get; set; }

    [ObservableProperty]
    public partial bool MonitorMemory { get; set; } = true;

    /// <summary>Time between samples after the first. Tests that count the samples each start takes set it long.</summary>
    internal TimeSpan SampleInterval { get; set; } = TimeSpan.FromSeconds(1);
    public double WindowSeconds => Window switch { "1 min" => 60, "15 min" => 900, "1 hour" => 3600, _ => 300 };
    public bool HasLiveSamples => LiveSamples.Count > 0;
    public string Title => HasLiveSamples ? $"Process memory · {Process?.Name} (PID {Process?.Id})" : "Managed heap across snapshots";

    partial void OnIsMonitorActiveChanged(bool value) => UpdateMonitor();
    partial void OnMonitorMemoryChanged(bool value) => UpdateMonitor();

    [RelayCommand]
    private void SetWindow(string? window)
    {
        if (window is not null && Windows.Contains(window)) Window = window;
    }

    /// <summary>Starts over for another process; its samples say nothing about this one.</summary>
    internal void Watch(ProfileProcess? process)
    {
        Stop();
        Process = process;
        _samples.Clear();
        LiveSamples = [];
        LiveMemoryText = "";
        samplesChanged();
        UpdateMonitor();
    }

    private void UpdateMonitor()
    {
        var run = IsMonitorActive && MonitorMemory && Process is not null && !host.IsDisposed;
        if (!run)
        {
            Stop();
            return;
        }
        if (_monitor is not null) return;
        var monitor = CancellationTokenSource.CreateLinkedTokenSource(host.Lifetime);
        _monitor = monitor;
        MonitorAsync(monitor).Forget(host.ReportFault);
    }

    private async Task<bool> SampleOnceAsync(CancellationToken token)
    {
        if (host.IsDisposed || Process is not { } process) return true;
        // Off the UI thread: refreshing a process's counters asks the system about every process, once a second.
        var sample = await Task.Run(() => sampler.Sample(process.Id, process.StartTimeUtcTicks), token);
        if (host.IsDisposed || token.IsCancellationRequested || !ReferenceEquals(process, Process)) return true;
        return Apply(sample);
    }

    private async Task MonitorAsync(CancellationTokenSource monitor)
    {
        var token = monitor.Token;
        try
        {
            // The first sample is taken at once (off the UI thread), so the title names the process as monitoring starts.
            // The loop ends with the process: it used to go on asking for a process that was gone, for as long as the pane was open.
            if (!await SampleOnceAsync(token)) return;
            // The interval counts from the first sample. A timer started before it had already ticked whenever that sample was
            // slow to come back, as the thread pool is at busy moments, and a second sample followed at once.
            using var timer = new PeriodicTimer(SampleInterval);
            while (await timer.WaitForNextTickAsync(token))
            {
                if (!await SampleOnceAsync(token)) break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!host.IsDisposed) LiveMemoryText = "Memory sampling stopped: " + ex.Message;
        }
        finally
        {
            // A loop that ended for any reason must not leave its source registered, or monitoring could never restart.
            if (ReferenceEquals(_monitor, monitor))
            {
                monitor.Dispose();
                _monitor = null;
            }
        }
    }

    /// <summary>Takes one process-memory sample for the timeline. Public so tests can drive the timeline without a timer.</summary>
    public void SampleMemory() => TakeSample();

    private bool TakeSample() => host.IsDisposed || Process is not { } process || Apply(sampler.Sample(process.Id, process.StartTimeUtcTicks));

    /// <summary>Adds a sample to the timeline. False when there is none, which means the process is gone for good.</summary>
    private bool Apply(ProcessMemorySample? sample)
    {
        if (sample is null)
        {
            LiveMemoryText = "Process has exited";
            return false;
        }
        var first = _samples.Count == 0;
        _samples.Add(sample);
        if (_samples.Count > MaxSamples) _samples.RemoveRange(0, _samples.Count - MaxSamples);
        LiveSamples = _samples.ToArray();
        LiveMemoryText = $"Private {MemorySize.Format(sample.PrivateBytes)} · working set {MemorySize.Format(sample.WorkingSetBytes)}";
        if (first) samplesChanged();
        return true;
    }

    internal void Stop()
    {
        _monitor?.Cancel();
        _monitor?.Dispose();
        _monitor = null;
    }
}
