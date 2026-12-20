using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Profiling.Visuals;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.App.Features.Performance;

/// <summary>
/// What is shown of the selected trace. One filter (metric, thread states, thread, time range, user code only) applies
/// to the flame graph, the call tree, the hot spots and the method inspector alike; the timeline above them sets its
/// thread and time range. A view is read when it is first shown after the filter changed, not before.
/// </summary>
public sealed partial class PerformanceProfilerViewModel
{
    private const int ViewCount = 6, AllThreads = -1;

    private static readonly TraceChoice<TraceMetric>[] MetricChoices =
    [
        new("Time", TraceMetric.Time, "Sampled time, by what the threads were doing"),
        new("Allocations", TraceMetric.Allocations, "Bytes allocated, by the code that allocated them"),
        new("Lock waits", TraceMetric.Contention, "Time spent waiting for contended locks"),
        new("Exceptions", TraceMetric.Exceptions, "Exceptions thrown, by the code that threw them"),
    ];

    private static readonly TraceChoice<TraceStates>[] ScopeChoices =
    [
        new("CPU", TraceStates.Cpu, "Running managed code"),
        new("Active", TraceStates.Active, "Managed and native code, without recognized waits"),
        new("Blocked", TraceStates.Wall & ~TraceStates.Active, "Locks, sleeps, I/O, waits and blocking on tasks"),
        new("Wall clock", TraceStates.Wall, "Work and every wait, but not idling"),
    ];

    private static readonly TraceChoice<TraceEventKind?>[] EventKindChoices =
    [
        new("All events", null), new("Spans", TraceEventKind.Span), new("Garbage collections", TraceEventKind.GarbageCollection), new("Exceptions", TraceEventKind.Exception),
        new("Lock waits", TraceEventKind.Contention), new("UI freezes", TraceEventKind.UiFreeze), new("JIT compilation", TraceEventKind.Jit), new("Allocation samples", TraceEventKind.Allocation),
        new("Thread pool", TraceEventKind.ThreadPool), new("Custom events", TraceEventKind.Custom),
    ];

    private static readonly TraceChoice<string>[] EventSortChoices = [new("In order", "time"), new("Longest first", "duration"), new("Largest first", "value")];

    private readonly bool[] _loaded = new bool[ViewCount];
    private CancellationTokenSource? _viewLoad;
    private Dictionary<int, string> _threadNames = [];
    private string? _session;
    private bool _reloadPending, _resetting;

    public IReadOnlyList<TraceChoice<TraceMetric>> Metrics => MetricChoices;
    public IReadOnlyList<TraceChoice<TraceStates>> Scopes => ScopeChoices;
    public IReadOnlyList<TraceChoice<TraceEventKind?>> EventKinds => EventKindChoices;
    public IReadOnlyList<TraceChoice<string>> EventSorts => EventSortChoices;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceDescription))]
    [NotifyPropertyChangedFor(nameof(IsIncomplete))]
    [NotifyPropertyChangedFor(nameof(LimitsText))]
    public partial TraceSummary? Summary { get; set; }

    /// <summary>Overview, flame graph, call tree, hot spots, events or compare.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInspectorVisible))]
    [NotifyPropertyChangedFor(nameof(IsStackView))]
    [NotifyPropertyChangedFor(nameof(ShowFilterBar))]
    [NotifyPropertyChangedFor(nameof(SelectionNote))]
    public partial int SelectedView { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimeMetric))]
    [NotifyPropertyChangedFor(nameof(FilterDescription))]
    public partial TraceChoice<TraceMetric> Metric { get; set; } = MetricChoices[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterDescription))]
    public partial TraceChoice<TraceStates> Scope { get; set; } = ScopeChoices[1];

    /// <summary>On to begin with, as it is for the trace tools an agent uses: the first answer is about the application's own methods.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterDescription))]
    public partial bool UserCodeOnly { get; set; } = true;

    /// <summary>The selected part of the trace, in ms from its start. Both zero is the whole trace.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRange))]
    [NotifyPropertyChangedFor(nameof(RangeText))]
    [NotifyPropertyChangedFor(nameof(FilterDescription))]
    [NotifyPropertyChangedFor(nameof(ShowFilterBar))]
    [NotifyPropertyChangedFor(nameof(SelectionNote))]
    [NotifyCanExecuteChangedFor(nameof(ZoomToRangeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearRangeCommand))]
    public partial double RangeStartMs { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRange))]
    [NotifyPropertyChangedFor(nameof(RangeText))]
    [NotifyPropertyChangedFor(nameof(FilterDescription))]
    [NotifyPropertyChangedFor(nameof(ShowFilterBar))]
    [NotifyPropertyChangedFor(nameof(SelectionNote))]
    [NotifyCanExecuteChangedFor(nameof(ZoomToRangeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearRangeCommand))]
    public partial double RangeEndMs { get; set; }

    /// <summary>The one thread the stack views are limited to, or -1 for every thread.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThread))]
    [NotifyPropertyChangedFor(nameof(ThreadText))]
    [NotifyPropertyChangedFor(nameof(FilterDescription))]
    [NotifyPropertyChangedFor(nameof(ShowFilterBar))]
    [NotifyPropertyChangedFor(nameof(SelectionNote))]
    [NotifyCanExecuteChangedFor(nameof(ClearThreadCommand))]
    public partial int SelectedThreadId { get; set; } = AllThreads;

    [ObservableProperty]
    public partial TraceTimeline? Timeline { get; set; }

    /// <summary>The part of the trace the timeline draws. Both zero is all of it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZoomed))]
    [NotifyCanExecuteChangedFor(nameof(ResetZoomCommand))]
    public partial double ViewStartMs { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZoomed))]
    [NotifyCanExecuteChangedFor(nameof(ResetZoomCommand))]
    public partial double ViewEndMs { get; set; }

    [ObservableProperty]
    public partial bool ShowTimeline { get; set; } = true;

    [ObservableProperty]
    public partial string TotalText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsLoadingView { get; set; }

    public bool IsTimeMetric => Metric.Value == TraceMetric.Time;
    /// <summary>The views the stack filter applies to: every one but the overview, which describes the whole trace.</summary>
    /// <summary>The views that count stacks, where the metric, the thread states and "my code" apply.</summary>
    public bool IsStackView => SelectedView is FlameView or CallTreeView or HotSpotsView or CompareView;
    public bool ShowFilterBar => IsStackView || HasRange || HasThread;

    /// <summary>Said next to the selection where it does not change what is shown.</summary>
    public string SelectionNote => !(HasRange || HasThread) ? "" : SelectedView switch
    {
        OverviewView => "The overview describes the whole recording. The other views count only this selection.",
        CompareView => "A comparison is always of whole recordings.",
        _ => "",
    };

    public bool IsInspectorVisible => ShowInspector && SelectedView is FlameView or CallTreeView or HotSpotsView or CompareView;
    public bool HasRange => RangeEndMs > RangeStartMs;
    public bool HasThread => SelectedThreadId != AllThreads;
    public bool IsZoomed => ViewEndMs > ViewStartMs;
    public bool IsIncomplete => Summary is { IsComplete: false } or { LostEvents: > 0 };
    public string RangeText => HasRange ? $"{TraceFormat.Time(RangeStartMs)} – {TraceFormat.Time(RangeEndMs)}  ({TraceFormat.Ms(RangeEndMs - RangeStartMs)})" : "";
    public string ThreadText => HasThread ? _threadNames.GetValueOrDefault(SelectedThreadId, "Thread " + SelectedThreadId) : "";
    public string SourceDescription => Summary is { } s ? $"{s.Runtime} · {s.ProcessorCount} processors · {s.StartedAt.LocalDateTime:g}" : "";
    public string LimitsText => Summary is { } s ? string.Join(Environment.NewLine, s.Limits) : "";
    /// <summary>The filter in words, above the stack views.</summary>
    public string FilterDescription => (IsTimeMetric ? Scope.Label + " time" : Metric.Label) + (UserCodeOnly ? " in your code" : "") + (HasThread ? " on " + ThreadText : " on all threads") + (HasRange ? " in the selected " + TraceFormat.Ms(RangeEndMs - RangeStartMs) : "");

    private TraceQueryFilter Filter => new(HasRange ? RangeStartMs : 0, HasRange ? RangeEndMs : 0, HasThread ? [SelectedThreadId] : null, Metric.Value, Scope.Value, UserCodeOnly);

    partial void OnMetricChanged(TraceChoice<TraceMetric> value)
    {
        FlameRoot = 0;
        ScheduleReload();
    }

    partial void OnScopeChanged(TraceChoice<TraceStates> value) => ScheduleReload();

    partial void OnUserCodeOnlyChanged(bool value)
    {
        FlameRoot = 0;
        ScheduleReload();
    }

    partial void OnRangeStartMsChanged(double value) => ScheduleReload();
    partial void OnRangeEndMsChanged(double value) => ScheduleReload();
    partial void OnSelectedThreadIdChanged(int value) => ScheduleReload();
    partial void OnViewStartMsChanged(double value) => ScheduleTimeline();
    partial void OnViewEndMsChanged(double value) => ScheduleTimeline();
    partial void OnSelectedViewChanged(int value) => LoadSelectedView();

    [RelayCommand]
    private void ShowView(string? view)
    {
        if (int.TryParse(view, out int index) && index is >= 0 and < ViewCount) SelectedView = index;
    }

    [RelayCommand(CanExecute = nameof(HasRange))]
    private void ZoomToRange()
    {
        ViewStartMs = RangeStartMs;
        ViewEndMs = RangeEndMs;
    }

    [RelayCommand(CanExecute = nameof(IsZoomed))]
    private void ResetZoom()
    {
        ViewStartMs = 0;
        ViewEndMs = 0;
    }

    [RelayCommand(CanExecute = nameof(HasRange))]
    private void ClearRange()
    {
        RangeStartMs = 0;
        RangeEndMs = 0;
    }

    [RelayCommand(CanExecute = nameof(HasThread))]
    private void ClearThread() => SelectedThreadId = AllThreads;

    [RelayCommand]
    private void ToggleTimeline() => ShowTimeline = !ShowTimeline;

    /// <summary>Limits the stack views to one thread; choosing the selected thread again shows every thread.</summary>
    [RelayCommand]
    private void SelectThread(ThreadRow? thread)
    {
        if (thread is not null) SelectedThreadId = SelectedThreadId == thread.ThreadId ? AllThreads : thread.ThreadId;
    }

    // ------------------------------------------------------------------ Showing a trace
    private void ShowTrace(TraceTab? trace)
    {
        _viewLoad?.Cancel();
        _session = trace?.SessionId;
        _resetting = true;
        try
        {
            RangeStartMs = 0;
            RangeEndMs = 0;
            SelectedThreadId = AllThreads;
            ViewStartMs = 0;
            ViewEndMs = 0;
            FlameRoot = 0;
            Summary = null;
            Timeline = null;
            Flame = null;
            Method = null;
            SelectedFrameId = -1;
            EventDetails = null;
            Comparison = null;
            CallTree.Clear();
            HotSpots = [];
            Events = [];
            EventGroups = [];
            Deltas = [];
            Kpis = [];
            Findings = [];
            Threads = [];
            Modules = [];
            HotPath = [];
            StateSegments = [];
            Callers = [];
            Callees = [];
            MethodThreads = "";
            TotalText = "";
            FlameNote = "";
            EventStack = [];
            EventProperties = [];
            HotSpotSummary = "";
            EventSummary = "";
            CompareSummary = "";
            if (Baseline is { } baseline && baseline.SessionId == _session) Baseline = null;
        }
        finally
        {
            _resetting = false;
        }
        OnPropertyChanged(nameof(BaselineChoices));
        OnPropertyChanged(nameof(HasMethod));
        if (trace is null) return;
        LoadTraceAsync(trace.SessionId).Forget(Report);
    }

    private async Task LoadTraceAsync(string session)
    {
        var token = NewLoad();
        try
        {
            var summary = await _profiler.GetSummaryAsync(session, token);
            if (_session != session) return;
            _threadNames = summary.Threads.ToDictionary(thread => thread.ThreadId, thread => thread.Name);
            Summary = summary;
            BuildOverview(summary);
            Array.Clear(_loaded);
            _loaded[OverviewView] = true;
            await LoadTimelineAsync(session, token);
            LoadSelectedView();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (_session == session) Status = ex.Message;
        }
    }

    private CancellationToken NewLoad()
    {
        _viewLoad?.Cancel();
        _viewLoad = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        return _viewLoad.Token;
    }

    // Several filter properties often change together (a dragged range sets two); the views are read once, after all of them.
    private void ScheduleReload()
    {
        if (_resetting || _session is null || _reloadPending) return;
        _reloadPending = true;
        _dispatcher.Post(() =>
        {
            _reloadPending = false;
            if (_disposed || _session is null || Summary is null) return;
            NewLoad();
            Array.Clear(_loaded);
            _loaded[OverviewView] = true;
            LoadSelectedView();
            if (SelectedFrameId >= 0) LoadMethodAsync(SelectedFrameId).Forget(Report);
        });
    }

    private bool _timelinePending;

    private void ScheduleTimeline()
    {
        if (_resetting || _session is null || _timelinePending) return;
        _timelinePending = true;
        _dispatcher.Post(() =>
        {
            _timelinePending = false;
            if (_disposed || _session is not { } session || Summary is null) return;
            LoadTimelineAsync(session, _viewLoad?.Token ?? _lifetime.Token).Forget(Report);
        });
    }

    private async Task LoadTimelineAsync(string session, CancellationToken token)
    {
        var timeline = await _profiler.GetTimelineAsync(new(session, ViewStartMs, IsZoomed ? ViewEndMs : 0, Buckets: 800, MaxThreads: 32), token);
        if (_session == session) Timeline = timeline;
    }

    private void LoadSelectedView()
    {
        if (_session is not { } session || Summary is null) return;
        int view = SelectedView;
        if (_loaded[view]) return;
        _loaded[view] = true;
        var token = _viewLoad?.Token ?? _lifetime.Token;
        LoadViewAsync(view, session, token).Forget(Report);
    }

    private async Task LoadViewAsync(int view, string session, CancellationToken token)
    {
        IsLoadingView = true;
        try
        {
            switch (view)
            {
                case FlameView:
                    await LoadFlameAsync(session, token);
                break;
                case CallTreeView:
                    await LoadCallTreeAsync(session, token);
                break;
                case HotSpotsView:
                    await LoadHotSpotsAsync(session, token);
                break;
                case EventsView:
                    await LoadEventsAsync(session, token);
                break;
                case CompareView:
                    await LoadComparisonAsync(session, token);
                break;
            }
        }
        catch (OperationCanceledException)
        {
            _loaded[view] = false;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (_session == session) Status = ex.Message;
        }
        finally
        {
            IsLoadingView = false;
        }
    }

    private void Report(Exception ex)
    {
        if (ex is OperationCanceledException || _disposed) return;
        _dispatcher.Post(() => Status = ex.Message);
    }

    // ------------------------------------------------------------------ Overview

    [ObservableProperty]
    public partial IReadOnlyList<TraceKpi> Kpis { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFindings))]
    public partial IReadOnlyList<TraceFindingRow> Findings { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<BarSegment> StateSegments { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ThreadRow> Threads { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ModuleRow> Modules { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<HotPathRow> HotPath { get; set; } = [];

    public bool HasFindings => Findings.Count > 0;

    private void BuildOverview(TraceSummary summary)
    {
        double State(TraceThreadState state) => summary.States.FirstOrDefault(total => total.State == state)?.Ms ?? 0;
        double running = State(TraceThreadState.Running), native = State(TraceThreadState.Native);
        var waits = new[] { TraceThreadState.Waiting, TraceThreadState.Lock, TraceThreadState.Sleep, TraceThreadState.Io, TraceThreadState.BlockedOnTask };
        double blocked = waits.Sum(State);
        var worst = waits.MaxBy(State);
        var totals = summary.Totals;
        double seconds = Math.Max(0.001, summary.DurationMs / 1000);
        var kpis = new List<TraceKpi>
        {
            new("DURATION", TraceFormat.Ms(summary.DurationMs), $"{summary.SampleCount:N0} samples · {summary.Threads.Count} threads"),
            new("CPU", TraceFormat.Ms(running), $"{running / Math.Max(1, summary.DurationMs):0.00} cores on average" + (native > 0 ? $" · {TraceFormat.Ms(native)} native" : ""), "Accent"),
            new("BLOCKED", TraceFormat.Ms(blocked), blocked > 0 ? $"mostly {TraceFormat.State(worst).ToLowerInvariant()} ({TraceFormat.Ms(State(worst))})" : "no waits recorded", blocked > running && blocked > 0 ? "Warning" : ""),
            new("GC PAUSES", TraceFormat.Ms(totals.GcPauseMs), $"{totals.GcCount:N0} collections · {totals.Gen2Count:N0} gen 2 · longest {TraceFormat.Ms(totals.LongestGcPauseMs)}", totals.GcPauseMs > summary.DurationMs * 0.05 ? "Warning" : ""),
            new("ALLOCATED", Profiling.MemorySize.Format(totals.AllocatedBytes), totals.AllocatedBytes > 0 ? $"{Profiling.MemorySize.Format((long)(totals.AllocatedBytes / seconds))} per second" : "no allocation samples"),
            new("LOCK WAITS", TraceFormat.Ms(totals.ContentionMs), $"{totals.ContentionCount:N0} contended", totals.ContentionMs > summary.DurationMs * 0.05 ? "Warning" : ""),
            new("EXCEPTIONS", TraceFormat.Count(totals.ExceptionCount), totals.ExceptionCount > 0 ? $"{totals.ExceptionCount / seconds:0.#} per second" : "none thrown", totals.ExceptionCount > 100 ? "Warning" : ""),
        };
        if (totals.UiFreezeCount > 0 || summary.Threads.Any(thread => thread.Kind == "UI"))
            kpis.Add(new("UI FREEZES", TraceFormat.Count(totals.UiFreezeCount), totals.UiFreezeCount > 0 ? $"longest {TraceFormat.Ms(totals.LongestUiFreezeMs)}" : "the UI thread stayed responsive", totals.UiFreezeCount > 0 ? "Danger" : "Success"));
        Kpis = kpis;
        Findings = [.. summary.Findings.Select(finding => new TraceFindingRow(finding, [.. finding.Items.Select(item => new TraceFindingItemRow(item, FindingValue(finding, item)))]))];
        StateSegments = [.. summary.States.Where(total => total.State != TraceThreadState.Idle && total.Ms > 0)
            .Select(total => new BarSegment(TraceFormat.State(total.State), total.Ms, TraceColors.StateIndex(total.State), TraceFormat.Ms(total.Ms)))];
        double longest = summary.Threads.Count == 0 ? 0 : summary.Threads.Max(thread => thread.RunningMs + thread.NativeMs + thread.BlockedMs);
        Threads = [.. summary.Threads.Select(thread => new ThreadRow(thread, longest))];
        double top = summary.Modules.Count == 0 ? 0 : summary.Modules.Max(module => module.SelfMs);
        Modules = [.. summary.Modules.Take(10).Select(module => new ModuleRow(module.Module.Length == 0 ? "[no module]" : module.Module, TraceFormat.Ms(module.SelfMs), top <= 0 ? 0 : module.SelfMs / top, module.IsUserCode))];
        HotPath = [.. summary.HotPath.Select((step, index) => new HotPathRow(step, index))];
    }

    private static string FindingValue(TraceFinding finding, TraceFindingItem item) => finding.Id switch
    {
        "exceptions" or "pool-starvation" => TraceFormat.Count((long)item.Value),
        "allocation-rate" => Profiling.MemorySize.Format((long)item.Value),
        _ => item.Value > 0 ? TraceFormat.Ms(item.Value) : "",
    };

    /// <summary>Takes the views to a finding's evidence: its time range, its thread, and its method or event.</summary>
    [RelayCommand]
    private void ShowEvidence(TraceFindingItemRow? row)
    {
        if (row is null) return;
        var item = row.Item;
        if (item.EndMs > item.StartMs)
        {
            RangeStartMs = item.StartMs;
            RangeEndMs = item.EndMs;
        }
        if (item.ThreadId is int thread && _threadNames.ContainsKey(thread)) SelectedThreadId = thread;
        if (item.EventId is int id)
        {
            SelectedView = EventsView;
            LoadEventDetailsAsync(id).Forget(Report);
        }
        else if (item.FrameId is int frame)
        {
            SelectedView = HotSpotsView;
            SelectFrame(frame);
        }
        else if (item.EndMs > item.StartMs) SelectedView = CallTreeView;
    }

    [RelayCommand]
    private void ShowHotPathStep(HotPathRow? step)
    {
        if (step is not null) SelectFrame(step.FrameId);
    }

    // ------------------------------------------------------------------ Flame graph

    [ObservableProperty]
    public partial TraceFlameGraph? Flame { get; set; }

    /// <summary>The call tree node the flame graph starts from; zero is the whole trace.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFlameZoomed))]
    [NotifyCanExecuteChangedFor(nameof(ResetFlameCommand))]
    public partial int FlameRoot { get; set; }

    [ObservableProperty]
    public partial string FlameSearch { get; set; } = "";

    public bool IsFlameZoomed => FlameRoot != 0;

    [ObservableProperty]
    public partial string FlameNote { get; set; } = "";

    private string _flameRootName = "";

    partial void OnFlameRootChanged(int value) => ReloadView(FlameView);

    private async Task LoadFlameAsync(string session, CancellationToken token)
    {
        var flame = await _profiler.GetFlameGraphAsync(new(session, Filter, FlameRoot, MaxNodes: 6000, MinShare: 0.0004), token);
        if (_session != session) return;
        Flame = flame;
        TotalText = TraceFormat.Value(flame.Total, flame.Unit);
        FlameNote = (FlameRoot != 0 ? $"Zoomed into {_flameRootName}: {TraceFormat.Value(flame.Total, flame.Unit)}. " : "") + (flame.Truncated ? "Only the widest boxes are drawn; zoom into one to see more of what it calls." : "");
    }

    /// <summary>Redraws the flame graph from one of its boxes, so a narrow subtree gets the whole width.</summary>
    [RelayCommand]
    private void ZoomFlame(TraceFlameNode? node)
    {
        if (node is null) return;
        string method = Flame?.Frames.FirstOrDefault(frame => frame.FrameId == node.FrameId)?.Method ?? "";
        _flameRootName = TraceFormat.Name(method).Short;
        FlameRoot = node.NodeId;
    }

    [RelayCommand(CanExecute = nameof(IsFlameZoomed))]
    private void ResetFlame() => FlameRoot = 0;

    [RelayCommand]
    private void SelectFlameFrame(TraceFlameNode? node)
    {
        if (node is not null) SelectFrame(node.FrameId);
    }

    // ------------------------------------------------------------------ Call tree
    public ObservableCollection<CallTreeRow> CallTree { get; } = [];

    [ObservableProperty]
    public partial CallTreeRow? SelectedCallTreeRow { get; set; }

    partial void OnSelectedCallTreeRowChanged(CallTreeRow? value)
    {
        if (value is { FrameId: >= 0 }) SelectFrame(value.FrameId);
    }

    private async Task LoadCallTreeAsync(string session, CancellationToken token)
    {
        var filter = Filter;
        var tree = await _profiler.GetCallTreeAsync(new(session, filter, ParentNodeId: 0, Depth: 1, MaxChildren: 80), token);
        if (_session != session) return;
        CallTree.Clear();
        foreach (var node in tree.Nodes) CallTree.Add(new(node, 0, tree.Unit));
        TotalText = TraceFormat.Value(tree.Total, tree.Unit);
        // Open the heaviest path, as far as one callee still carries most of its caller's value: usually that is the answer.
        var row = CallTree.FirstOrDefault(candidate => candidate.HasChildren && candidate.NodeId > 0);
        for (int depth = 0; row is not null && depth < 48; depth++)
        {
            await ExpandAsync(row, session, filter, token);
            int index = CallTree.IndexOf(row);
            var child = index >= 0 && index + 1 < CallTree.Count && CallTree[index + 1].Depth == row.Depth + 1 ? CallTree[index + 1] : null;
            row = child is { HasChildren: true } && child.Node.Inclusive >= row.Node.Inclusive * 0.4 ? child : null;
        }
    }

    [RelayCommand]
    private Task ToggleCallTreeRowAsync(CallTreeRow? row)
    {
        if (row is null || !row.HasChildren || _session is not { } session) return Task.CompletedTask;
        if (!row.IsExpanded) return ExpandGuardedAsync(row, session);
        int index = CallTree.IndexOf(row);
        while (index >= 0 && index + 1 < CallTree.Count && CallTree[index + 1].Depth > row.Depth) CallTree.RemoveAt(index + 1);
        row.IsExpanded = false;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ExpandCallTreeRowAsync(CallTreeRow? row) => row is { IsExpanded: false } ? ToggleCallTreeRowAsync(row) : Task.CompletedTask;

    [RelayCommand]
    private Task CollapseCallTreeRowAsync(CallTreeRow? row) => row is { IsExpanded: true } ? ToggleCallTreeRowAsync(row) : Task.CompletedTask;

    private async Task ExpandGuardedAsync(CallTreeRow row, string session)
    {
        try
        {
            await ExpandAsync(row, session, Filter, _viewLoad?.Token ?? _lifetime.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            Status = ex.Message;
        }
    }

    private async Task ExpandAsync(CallTreeRow row, string session, TraceQueryFilter filter, CancellationToken token)
    {
        if (row.IsExpanded || row.IsLoading || row.NodeId <= 0) return;
        row.IsLoading = true;
        try
        {
            var children = await _profiler.GetCallTreeAsync(new(session, filter, row.NodeId, Depth: 1, MaxChildren: 200), token);
            int index = CallTree.IndexOf(row);
            if (_session != session || index < 0) return;
            foreach (var node in children.Nodes) CallTree.Insert(++index, new(node, row.Depth + 1, children.Unit));
            row.IsExpanded = true;
        }
        finally
        {
            row.IsLoading = false;
        }
    }

    // ------------------------------------------------------------------ Hot spots

    [ObservableProperty]
    public partial IReadOnlyList<MethodRow> HotSpots { get; set; } = [];

    [ObservableProperty]
    public partial MethodRow? SelectedHotSpot { get; set; }

    [ObservableProperty]
    public partial string HotSpotSearch { get; set; } = "";

    /// <summary>Order by total time (the method and everything it calls) instead of the method's own time.</summary>
    [ObservableProperty]
    public partial bool SortByTotal { get; set; }

    [ObservableProperty]
    public partial string HotSpotSummary { get; set; } = "";

    partial void OnSelectedHotSpotChanged(MethodRow? value)
    {
        if (value is not null) SelectFrame(value.FrameId);
    }

    partial void OnHotSpotSearchChanged(string value) => ReloadView(HotSpotsView);
    partial void OnSortByTotalChanged(bool value) => ReloadView(HotSpotsView);

    private void ReloadView(int view)
    {
        if (_resetting || _session is not { } session || Summary is null) return;
        if (SelectedView != view)
        {
            _loaded[view] = false;
            return;
        }
        _loaded[view] = true;
        LoadViewAsync(view, session, _viewLoad?.Token ?? _lifetime.Token).Forget(Report);
    }

    private async Task LoadHotSpotsAsync(string session, CancellationToken token)
    {
        string search = HotSpotSearch.Trim();
        var spots = await _profiler.GetHotSpotsAsync(new(session, Filter, Take: 300, Sort: SortByTotal ? "inclusive" : "self", Search: search.Length == 0 ? null : search), token);
        if (_session != session) return;
        HotSpots = [.. spots.Items.Select(spot => new MethodRow(spot.FrameId, spot.Method, spot.Module, spot.Self, spot.Inclusive, spot.SelfShare, spot.InclusiveShare, spot.IsUserCode, spots.Unit))];
        TotalText = TraceFormat.Value(spots.Total, spots.Unit);
        HotSpotSummary = spots.Items.Count < spots.MethodCount ? $"The {spots.Items.Count:N0} heaviest of {spots.MethodCount:N0} methods" : $"{spots.MethodCount:N0} methods";
    }

    // ------------------------------------------------------------------ Method inspector

    /// <summary>The method the inspector shows, whichever view it was chosen in; -1 for none.</summary>
    [ObservableProperty]
    public partial int SelectedFrameId { get; set; } = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMethod))]
    [NotifyPropertyChangedFor(nameof(MethodName))]
    [NotifyPropertyChangedFor(nameof(MethodDetail))]
    [NotifyPropertyChangedFor(nameof(MethodSelf))]
    [NotifyPropertyChangedFor(nameof(MethodTotal))]
    [NotifyPropertyChangedFor(nameof(MethodShare))]
    [NotifyCanExecuteChangedFor(nameof(GoToSourceCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyMethodCommand))]
    public partial TraceMethodDetails? Method { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<MethodRow> Callers { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<MethodRow> Callees { get; set; } = [];

    [ObservableProperty]
    public partial string MethodThreads { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInspectorVisible))]
    public partial bool ShowInspector { get; set; } = true;

    public bool HasMethod => Method is not null;
    public string MethodName => Method is { } m ? TraceFormat.Name(m.Frame.Method).Short : "";
    public string MethodDetail => Method is { } m ? m.Frame.Method + Environment.NewLine + m.Frame.Module : "";
    public string MethodSelf => Method is { } m ? TraceFormat.Value(m.Self, m.Unit) : "";
    public string MethodTotal => Method is { } m ? TraceFormat.Value(m.Inclusive, m.Unit) : "";
    public string MethodShare => Method is { Total: > 0 } m ? TraceFormat.Percent(m.Inclusive / m.Total) + " of " + FilterDescription.ToLowerInvariant() : "";

    /// <summary>Shows a method in the inspector: its own and total value, who calls it, and what it calls.</summary>
    public void SelectFrame(int frameId)
    {
        if (frameId < 0 || frameId == SelectedFrameId && Method is not null) return;
        SelectedFrameId = frameId;
        LoadMethodAsync(frameId).Forget(Report);
    }

    private async Task LoadMethodAsync(int frameId)
    {
        if (_session is not { } session) return;
        try
        {
            var details = await _profiler.GetMethodAsync(new(session, frameId, Filter, Take: 30), _viewLoad?.Token ?? _lifetime.Token);
            if (_session != session || SelectedFrameId != frameId) return;
            Method = details;
            Callers = [.. details.Callers.Select(edge => Edge(edge, details))];
            Callees = [.. details.Callees.Select(edge => Edge(edge, details))];
            MethodThreads = string.Join(" · ", details.Threads.Take(4).Select(thread => $"{thread.Name} {TraceFormat.Value(thread.Value, details.Unit)}"));
        }
        catch (OperationCanceledException) { }
        // The frame has no samples under this filter: an empty inspector says that better than an error.
        catch (Exception ex) when (IsExpected(ex))
        {
            if (_session == session && SelectedFrameId == frameId)
            {
                Method = null;
                Callers = [];
                Callees = [];
                MethodThreads = "";
            }
        }
    }

    private static MethodRow Edge(TraceMethodEdge edge, TraceMethodDetails details) =>
        new(edge.FrameId, edge.Method, edge.Module, 0, edge.Value, 0, edge.Share, edge.IsUserCode, details.Unit);

    [RelayCommand]
    private void InspectMethod(MethodRow? row)
    {
        if (row is { FrameId: >= 0 }) SelectFrame(row.FrameId);
    }

    [RelayCommand]
    private void ToggleInspector() => ShowInspector = !ShowInspector;

    [RelayCommand(CanExecute = nameof(HasMethod))]
    private Task GoToSourceAsync() => Method is { } method && _host is { } host ? host.GoToMethodAsync(method.Frame.Method) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(HasMethod))]
    private void CopyMethod()
    {
        if (Method is { } method) Status = _clipboard.TrySetText(method.Frame.Method) ? "Method name copied" : "Another application is using the clipboard. Try again.";
    }

    // ------------------------------------------------------------------ Events

    [ObservableProperty]
    public partial IReadOnlyList<TraceEventItem> Events { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<TraceEventGroupItem> EventGroups { get; set; } = [];

    [ObservableProperty]
    public partial TraceChoice<TraceEventKind?> EventKind { get; set; } = EventKindChoices[0];

    [ObservableProperty]
    public partial TraceChoice<string> EventSort { get; set; } = EventSortChoices[1];

    [ObservableProperty]
    public partial string EventSearch { get; set; } = "";

    /// <summary>One row per title (every span of one name, every exception of one type) instead of one per event.</summary>
    [ObservableProperty]
    public partial bool GroupEvents { get; set; }

    [ObservableProperty]
    public partial string EventSummary { get; set; } = "";

    [ObservableProperty]
    public partial TraceEventItem? SelectedEvent { get; set; }

    [ObservableProperty]
    public partial TraceEventGroupItem? SelectedEventGroup { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEventDetails))]
    [NotifyPropertyChangedFor(nameof(EventTitle))]
    [NotifyPropertyChangedFor(nameof(EventSubtitle))]
    [NotifyCanExecuteChangedFor(nameof(SelectEventRangeCommand))]
    public partial TraceEventDetails? EventDetails { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<MethodRow> EventStack { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<TracePropertyRow> EventProperties { get; set; } = [];

    public bool HasEventDetails => EventDetails is not null;
    public string EventTitle => EventDetails?.Event.Title ?? "";
    public string EventSubtitle => EventDetails is { } d ? $"{TraceFormat.Kind(d.Event.Kind)} at {TraceFormat.Time(d.Event.TimeMs)}" + (d.Event.DurationMs > 0 ? " for " + TraceFormat.Ms(d.Event.DurationMs) : "") + " on " + _threadNames.GetValueOrDefault(d.Event.ThreadId, "thread " + d.Event.ThreadId) : "";

    partial void OnEventKindChanged(TraceChoice<TraceEventKind?> value) => ReloadView(EventsView);
    partial void OnEventSortChanged(TraceChoice<string> value) => ReloadView(EventsView);
    partial void OnEventSearchChanged(string value) => ReloadView(EventsView);
    partial void OnGroupEventsChanged(bool value) => ReloadView(EventsView);

    partial void OnSelectedEventChanged(TraceEventItem? value)
    {
        if (value is not null) LoadEventDetailsAsync(value.EventId).Forget(Report);
    }

    partial void OnSelectedEventGroupChanged(TraceEventGroupItem? value)
    {
        if (value is not null) LoadEventDetailsAsync(value.Group.LongestEventId).Forget(Report);
    }

    private async Task LoadEventsAsync(string session, CancellationToken token)
    {
        string search = EventSearch.Trim();
        var query = new TraceEventQuery(session, EventKind.Value, HasRange ? RangeStartMs : 0, HasRange ? RangeEndMs : 0, HasThread ? [SelectedThreadId] : null, search.Length == 0 ? null : search, EventSort.Value, 0, 500);
        if (GroupEvents)
        {
            var groups = await _profiler.GetEventGroupsAsync(query with { Sort = EventSort.Value == "value" ? "value" : "duration" }, token);
            if (_session != session) return;
            // Durations are drawn against the longest duration and sizes against the largest size: the two are not comparable.
            double longest = groups.Items.Count == 0 ? 0 : groups.Items.Max(group => group.TotalMs), largest = groups.Items.Where(group => group.TotalMs <= 0).Select(group => group.Value).DefaultIfEmpty().Max();
            EventGroups = [.. groups.Items.Select(group => new TraceEventGroupItem(group, group.TotalMs > 0 ? longest : largest))];
            EventSummary = groups.Items.Count < groups.Total ? $"The first {groups.Items.Count:N0} of {groups.Total:N0} groups" : $"{groups.Total:N0} groups";
            return;
        }
        var page = await _profiler.GetEventsAsync(query, token);
        if (_session != session) return;
        Events = [.. page.Items.Select(row => new TraceEventItem(row, _threadNames.GetValueOrDefault(row.ThreadId, row.ThreadId.ToString(System.Globalization.CultureInfo.InvariantCulture))))];
        EventSummary = (page.Items.Count < page.Total ? $"The first {page.Items.Count:N0} of {page.Total:N0} events" : $"{page.Total:N0} events") + (page.TotalDurationMs > 0 ? " · " + TraceFormat.Ms(page.TotalDurationMs) + " in total" : "");
    }

    private async Task LoadEventDetailsAsync(int eventId)
    {
        if (_session is not { } session) return;
        try
        {
            var details = await _profiler.GetEventAsync(new(session, eventId), _lifetime.Token);
            if (_session != session) return;
            EventDetails = details;
            EventStack = [.. details.Stack.Select(frame => new MethodRow(frame.FrameId, frame.Method, frame.Module, 0, 0, 0, 0, frame.IsUserCode, "ms"))];
            EventProperties = [.. details.Properties.Select(property => new TracePropertyRow(property.Name, property.Value))];
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (_session == session) Status = ex.Message;
        }
    }

    /// <summary>Opens an event chosen on the timeline.</summary>
    [RelayCommand]
    private void ShowMarker(TraceMarker? marker)
    {
        if (marker is null) return;
        SelectedView = EventsView;
        LoadEventDetailsAsync(marker.EventId).Forget(Report);
    }

    /// <summary>Limits every view to the time the shown event took, so the stacks say what ran during it.</summary>
    [RelayCommand(CanExecute = nameof(HasEventDetails))]
    private void SelectEventRange()
    {
        if (EventDetails is not { } details) return;
        double start = details.Event.TimeMs, end = start + Math.Max(details.Event.DurationMs, 1);
        RangeStartMs = start;
        RangeEndMs = end;
        if (_threadNames.ContainsKey(details.Event.ThreadId) && details.Event.Kind is TraceEventKind.Span or TraceEventKind.UiFreeze or TraceEventKind.Contention) SelectedThreadId = details.Event.ThreadId;
    }

    // ------------------------------------------------------------------ Compare

    /// <summary>The other open trace the selected one is measured against.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBaseline))]
    public partial TraceTab? Baseline { get; set; }

    [ObservableProperty]
    public partial TraceComparison? Comparison { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<TraceDeltaRow> Deltas { get; set; } = [];

    [ObservableProperty]
    public partial string CompareSummary { get; set; } = "";

    public bool HasBaseline => Baseline is not null;
    public IReadOnlyList<TraceTab> BaselineChoices => [.. Traces.Where(trace => trace.SessionId != _session)];
    partial void OnBaselineChanged(TraceTab? value) => ReloadView(CompareView);

    private async Task LoadComparisonAsync(string session, CancellationToken token)
    {
        if (Baseline is not { } baseline)
        {
            Comparison = null;
            Deltas = [];
            CompareSummary = "";
            return;
        }
        var comparison = await _profiler.CompareAsync(new(baseline.SessionId, session, Filter with { StartMs = 0, EndMs = 0, ThreadIds = null }, Take: 200), token);
        if (_session != session) return;
        Comparison = comparison;
        double largest = comparison.Methods.Count == 0 ? 0 : comparison.Methods.Max(method => Math.Abs(method.Self - method.BaselineSelf));
        Deltas = [.. comparison.Methods.Select(method => new TraceDeltaRow(method, comparison.Unit, largest))];
        CompareSummary = $"{TraceFormat.Value(comparison.BaselineTotal, comparison.Unit)} in {baseline.Title} ({baseline.Detail}) became {TraceFormat.Value(comparison.Total, comparison.Unit)}: {TraceFormat.Signed(comparison.Total - comparison.BaselineTotal, comparison.Unit)}. Time ranges and thread choices do not apply to a comparison.";
    }

    [RelayCommand]
    private void InspectDelta(TraceDeltaRow? row)
    {
        if (row?.Delta.FrameId is int frame) SelectFrame(frame);
    }

    // ------------------------------------------------------------------ Asked for from outside
    /// <summary>
    /// Shows one open trace the way a caller describes it: a view, optionally a time range and a method selected by
    /// name. Throws <see cref="InvalidOperationException"/> when the trace is not open.
    /// </summary>
    public async Task ShowAsync(string sessionId, int view, string? method, double? startMs, double? endMs, CancellationToken token = default)
    {
        await InitializeAsync();
        if (Traces.FirstOrDefault(trace => trace.SessionId == sessionId) is not { } tab)
        {
            // Opened a moment ago by an agent: the notice of it may still be on its way here.
            var open = await _profiler.GetOpenTracesAsync(token);
            if (open.FirstOrDefault(trace => trace.SessionId == sessionId) is not { } info) throw new InvalidOperationException($"There is no open trace '{sessionId}'. trace_list shows the open traces.");
            AddTrace(Tab(info));
            tab = Traces.First(trace => trace.SessionId == sessionId);
        }
        SelectedTrace = tab;
        if (startMs is double start && endMs is double end && end > start)
        {
            RangeStartMs = start;
            RangeEndMs = end;
        }
        SelectedView = Math.Clamp(view, 0, ViewCount - 1);
        if (string.IsNullOrWhiteSpace(method)) return;
        var spots = await _profiler.GetHotSpotsAsync(new(sessionId, new(Metric: Metric.Value, States: TraceStates.All), Take: 1, Sort: "inclusive", Search: method), token);
        if (spots.Items.Count == 0) throw new InvalidOperationException($"No method in this trace is named like '{method}'. trace_hot_spots with a search finds the exact name.");
        // "My code" folds a framework method into its caller, and there would be nothing of it to show.
        if (!spots.Items[0].IsUserCode) UserCodeOnly = false;
        SelectFrame(spots.Items[0].FrameId);
    }
}
