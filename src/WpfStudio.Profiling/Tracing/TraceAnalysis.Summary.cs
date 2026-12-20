using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Profiling.Tracing;

internal sealed partial class TraceAnalysis
{
    public TraceSummary GetSummary(CancellationToken token) => _summary ??= BuildSummary(token);

    private TraceSummary BuildSummary(CancellationToken token)
    {
        var states = new double[8];
        foreach (var thread in _model.Threads) for (int state = 0; state < 8; state++) states[state] += thread.StateMs[state];
        var active = Aggregate(new(), token);
        var (frameSelf, _) = FrameTotals(active, token);
        var modules = new Dictionary<string, (double Self, bool User)>(StringComparer.OrdinalIgnoreCase);
        for (int frame = 0; frame < frameSelf.Length; frame++)
        {
            if (frameSelf[frame] <= 0) continue;
            var info = _model.Frames[frame];
            string module = info.Module.Length == 0 ? "(unknown module)" : info.Module;
            modules[module] = (modules.GetValueOrDefault(module).Self + frameSelf[frame], info.IsUserCode);
        }
        var totals = Totals();
        var hotPath = HotPath(active);
        return new(SessionId, _model.Source, _model.ProcessName, _model.ProcessId, _model.CommandLine, _model.Runtime, _model.ProcessorCount, _model.StartedAt,
            _model.DurationMs, _model.SampleCount, _model.SampleIntervalMs, _model.EventCount, _model.LostEvents, _model.IsComplete,
            [.. states.Select((ms, state) => new TraceStateTotal((TraceThreadState)state, ms))],
            [.. _model.Threads.OrderByDescending(t => t.ActiveMs + t.BlockedMs).Select(t => new TraceThreadSummary(t.Id, t.Name, t.Kind, t.Samples == 0 ? 0 : t.FirstMs, t.LastMs, t.Samples,
                t.StateMs[(int)TraceThreadState.Running], t.StateMs[(int)TraceThreadState.Native], t.BlockedMs, t.StateMs[(int)TraceThreadState.Idle]))],
            totals, [.. modules.OrderByDescending(m => m.Value.Self).Take(40).Select(m => new TraceModuleTotal(m.Key, m.Value.Self, m.Value.User))],
            hotPath, Findings(totals, states, active, token), Limits(), [.. _model.Counters.Select(c => c.Name)]);
    }

    private TraceRuntimeTotals Totals()
    {
        int gcs = 0, gen2 = 0, exceptions = 0, contentions = 0, jits = 0, allocations = 0, spans = 0, custom = 0, freezes = 0;
        double pause = 0, longestPause = 0, contentionMs = 0, jitMs = 0, longestFreeze = 0;
        double bytes = 0;
        foreach (var record in _model.Events)
        {
            switch (record.Kind)
            {
                case TraceEventKind.GarbageCollection:
                    gcs++;
                    pause += record.DurationMs;
                    longestPause = Math.Max(longestPause, record.DurationMs);
                    if (record.Value >= 2) gen2++;
                    break;
                case TraceEventKind.Exception:
                    exceptions++;
                    break;
                case TraceEventKind.Contention:
                    contentions++;
                    contentionMs += record.DurationMs;
                    break;
                case TraceEventKind.Jit:
                    jits++;
                    jitMs += record.DurationMs;
                    break;
                case TraceEventKind.Allocation:
                    allocations++;
                    bytes += record.Value;
                    break;
                case TraceEventKind.Span:
                    spans++;
                    break;
                case TraceEventKind.Custom:
                    custom++;
                    break;
                case TraceEventKind.UiFreeze:
                    freezes++;
                    longestFreeze = Math.Max(longestFreeze, record.DurationMs);
                    break;
            }
        }
        return new(gcs, pause, longestPause, gen2, exceptions, contentions, contentionMs, jits, jitMs, (long)bytes, allocations, spans, custom, freezes, longestFreeze);
    }

    /// <summary>Follows the heaviest callee from the root until the time spreads out or is spent in the method itself.</summary>
    private List<TraceHotPathStep> HotPath(Aggregation aggregation)
    {
        var steps = new List<TraceHotPathStep>();
        if (aggregation.Total <= 0) return steps;
        int node = 0;
        while (steps.Count < 40)
        {
            var children = SortedChildren(aggregation, node);
            if (children.Count == 0) break;
            int next = children[0];
            // A callee below half of its caller is a fork, not a path. The first step always counts: threads fork at the root.
            if (node != 0 && aggregation.Inclusive[next] < aggregation.Inclusive[node] * 0.5) break;
            var frame = _model.Frames[aggregation.View.Frame[next]];
            steps.Add(new(next, aggregation.View.Frame[next], frame.Method, frame.Module, aggregation.Inclusive[next], aggregation.Self[next], Share(aggregation.Inclusive[next], aggregation.Total)));
            node = next;
        }
        return steps;
    }

    private List<string> Limits()
    {
        var limits = new List<string>
        {
            $"Time is sampled about every {_model.SampleIntervalMs:0.##} ms: a method that ran for less than that may not appear, and its time is an estimate that gets better with more samples.",
        };
        if (_model.Measured)
        {
            limits.Add("Windows recorded this trace: Running and Native are time a thread had a processor, in managed code and in native code, and each wait is as long as the thread was off the processor. What a wait was for is inferred from the frames it was in.");
            limits.Add("Native code appears as the module it is in ([native code in clr.dll]), not as a function: no symbol files are read.");
            limits.Add("A wait that had not ended when the recording stopped is not counted, so a thread that was blocked the whole time does not appear: Windows reports where a thread waited when it runs again.");
        }
        else
        {
            limits.Add("Only threads that run managed code are sampled, and only their managed frames: native code shows up as time in the managed method that called it.");
            limits.Add("Running means the runtime saw the thread inside managed code. Waiting states are inferred from the innermost frames; a thread in native code may be working or blocked.");
        }
        limits.Add("Async methods appear under the thread that ran each part of them, not under the method that awaited them.");
        if (!_model.IsComplete) limits.Add("The process ended, or recording was cut off, before the runtime described its methods: some frames have no name.");
        if (_model.LostEvents > 0) limits.Add($"{_model.LostEvents:N0} events were lost because the recording buffer was full; totals are lower bounds.");
        if (_model.SampleCount == 0) limits.Add("The trace has no CPU samples, so the call tree, hot spots and flame graph by time are empty.");
        return limits;
    }

    private List<TraceFinding> Findings(TraceRuntimeTotals totals, double[] states, Aggregation active, CancellationToken token)
    {
        var findings = new List<TraceFinding>();
        double duration = Math.Max(1, _model.DurationMs);
        var events = _model.Events;
        TraceFindingItem Item(int index, string? label = null) => new(label ?? events[index].Title, events[index].Detail, events[index].DurationMs, events[index].TimeMs, events[index].EndMs, events[index].ThreadId, null, index);
        List<int> Of(TraceEventKind kind) => [.. Enumerable.Range(0, events.Length).Where(i => events[i].Kind == kind)];

        var freezes = Of(TraceEventKind.UiFreeze);
        if (freezes.Count > 0)
        {
            double total = freezes.Sum(i => events[i].DurationMs);
            findings.Add(new("ui-freeze", "Responsiveness", totals.LongestUiFreezeMs >= 1000 ? "High" : totals.LongestUiFreezeMs >= 400 ? "Medium" : "Low",
                freezes.Count == 1 ? $"The UI thread was busy for {totals.LongestUiFreezeMs:N0} ms" : $"The UI thread was busy {freezes.Count} times, {totals.LongestUiFreezeMs:N0} ms at worst",
                $"For {total:N0} ms in total the UI thread did not return to its message loop, so input and rendering waited.",
                "Open the longest stretch in the call tree to see what ran. Move the work off the UI thread, or break it up so the message loop runs in between.",
                total, [.. freezes.OrderByDescending(i => events[i].DurationMs).Take(8).Select(i => Item(i))]));
        }

        if (totals.GcCount > 0 && (totals.GcPauseMs >= duration * 0.03 || totals.LongestGcPauseMs >= 50))
        {
            var gcs = Of(TraceEventKind.GarbageCollection);
            double share = totals.GcPauseMs / duration;
            findings.Add(new("gc-pauses", "Memory", share >= 0.15 || totals.LongestGcPauseMs >= 200 ? "High" : share >= 0.05 || totals.LongestGcPauseMs >= 100 ? "Medium" : "Low",
                $"Garbage collection paused the process for {totals.GcPauseMs:N0} ms ({share:P1})",
                $"{totals.GcCount} collections, {totals.Gen2Count} of them generation 2; the longest pause was {totals.LongestGcPauseMs:N1} ms.",
                totals.AllocationSamples > 0 ? "Switch the call tree to Allocations to see which code allocates the most, and reduce allocation on those paths." : "Record with allocation sampling to see which code allocates the most.",
                totals.GcPauseMs, [.. gcs.OrderByDescending(i => events[i].DurationMs).Take(8).Select(i => Item(i))]));
        }

        if (totals.ContentionMs >= Math.Max(50, duration * 0.01))
        {
            var groups = GetEventGroups(new(SessionId, TraceEventKind.Contention, Take: 6), token).Items;
            findings.Add(new("lock-contention", "Threading", totals.ContentionMs >= duration * 0.1 ? "High" : "Medium",
                $"Threads waited {totals.ContentionMs:N0} ms for locks",
                $"{totals.ContentionCount} contended lock acquisitions. Each row is one place that had to wait.",
                "Shorten what runs while the lock is held, or stop sharing the state the lock protects. The Contention metric shows the waiting stacks; the lock's owner is in the event details.",
                totals.ContentionMs, [.. groups.Select(g => new TraceFindingItem(g.Title, $"{g.Count} waits, {g.MaxMs:N0} ms at worst", g.TotalMs, events[g.LongestEventId].TimeMs, events[g.LongestEventId].EndMs, events[g.LongestEventId].ThreadId, null, g.LongestEventId))]));
        }

        double blocked = states[(int)TraceThreadState.BlockedOnTask];
        if (blocked >= Math.Max(100, duration * 0.02))
        {
            var sites = BlockedSites(TraceStates.BlockedOnTask, token);
            findings.Add(new("sync-over-async", "Threading", sites.Any(s => s.Ui) ? "High" : "Medium",
                $"Threads blocked {blocked:N0} ms waiting for tasks",
                "Wait, Result or GetAwaiter().GetResult() held a thread while the task ran elsewhere. On a UI thread this freezes the window; on pool threads it starves the pool.",
                "Await the task instead, all the way up to an async event handler or entry point.",
                blocked, [.. sites.Take(6).Select(s => s.Item)]));
        }

        if (totals.ExceptionCount >= 20)
        {
            var groups = GetEventGroups(new(SessionId, TraceEventKind.Exception, Sort: "count", Take: 6), token).Items;
            findings.Add(new("exceptions", "Cpu", totals.ExceptionCount >= 1000 ? "Medium" : "Low",
                $"{totals.ExceptionCount:N0} exceptions were thrown",
                "Throwing and catching is slow next to a returned value, and each exception here was handled somewhere.",
                "The Exceptions metric shows which code throws. Where an exception is an expected outcome, return a result instead (TryParse, TryGetValue).",
                totals.ExceptionCount, [.. groups.Select(g => new TraceFindingItem(g.Title, events[g.LongestEventId].Detail, g.Count, events[g.LongestEventId].TimeMs, events[g.LongestEventId].TimeMs, events[g.LongestEventId].ThreadId, null, g.LongestEventId))]));
        }

        if (totals.JitMs >= Math.Max(200, duration * 0.05))
        {
            var slowest = Of(TraceEventKind.Jit).OrderByDescending(i => events[i].DurationMs).Take(6);
            findings.Add(new("jit", "Startup", totals.JitMs >= duration * 0.2 ? "Medium" : "Low",
                $"Compiling {totals.JitCount:N0} methods took {totals.JitMs:N0} ms",
                "Methods are compiled the first time they run, which is why first use and startup are slower than steady state.",
                "If startup matters, publish with ReadyToRun so most methods arrive compiled.",
                totals.JitMs, [.. slowest.Select(i => Item(i))]));
        }

        var starvation = Of(TraceEventKind.ThreadPool);
        if (starvation.Count > 0)
            findings.Add(new("pool-starvation", "Threading", starvation.Count >= 5 ? "High" : "Medium",
                $"The thread pool ran out of free workers {starvation.Count} times",
                "Queued work waited while every worker was busy or blocked, and the pool added threads slowly to recover.",
                "Find what blocks pool threads: the call tree in Wall mode, limited to pool workers, shows the waits.",
                starvation.Count, [.. starvation.Take(6).Select(i => Item(i))]));

        if (totals.AllocationSamples > 0 && totals.AllocatedBytes / (duration / 1000) >= 50 * 1024 * 1024)
        {
            var groups = GetEventGroups(new(SessionId, TraceEventKind.Allocation, Sort: "value", Take: 6), token).Items;
            findings.Add(new("allocation-rate", "Memory", "Low",
                $"About {totals.AllocatedBytes / 1048576.0 / (duration / 1000):N0} MB allocated per second",
                $"{totals.AllocatedBytes / 1048576.0:N0} MB over the trace, estimated from {totals.AllocationSamples:N0} allocation samples. Each row is a type.",
                "Switch the call tree to Allocations to see where these are created.",
                totals.AllocatedBytes, [.. groups.Select(g => new TraceFindingItem(g.Title, $"{g.Value / 1048576.0:N1} MB in {g.Count:N0} samples", g.Value, EventId: g.LongestEventId))]));
        }

        if (active.Total > 0)
        {
            var (self, _) = FrameTotals(active, token);
            var top = Enumerable.Range(0, self.Length).Where(f => self[f] > 0).OrderByDescending(f => self[f]).Take(5).ToArray();
            if (top.Length > 0 && self[top[0]] >= active.Total * 0.2)
                findings.Add(new("hot-method", "Cpu", "Info",
                    $"{TraceModelBuilder.ShortName(_model.Frames[top[0]].Method)} is {self[top[0]] / active.Total:P0} of the active time",
                    "Time spent in a method's own code, not in what it calls. One method this far ahead is the first place to look.",
                    "Open it in Hot spots to see who calls it.",
                    self[top[0]], [.. top.Select(f => new TraceFindingItem(_model.Frames[f].Method, _model.Frames[f].Module, self[f], FrameId: f))]));
        }

        if (!_model.IsComplete || _model.LostEvents > 0)
            findings.Add(new("incomplete", "Trace", "Info", "This trace is incomplete",
                _model.LostEvents > 0 ? $"{_model.LostEvents:N0} events were lost: the buffer filled faster than it was read." : "The process ended before the runtime described its methods, so some frames have no name.",
                _model.LostEvents > 0 ? "Record for a shorter time, raise the buffer size, or turn off allocation sampling." : "Stop recording before closing the application.",
                _model.LostEvents, []));

        string[] severity = ["High", "Medium", "Low", "Info"];
        return [.. findings.OrderBy(f => Array.IndexOf(severity, f.Severity))];
    }

    /// <summary>Where threads spent a waiting state: grouped by the innermost frame that is the application's own.</summary>
    private List<(TraceFindingItem Item, bool Ui)> BlockedSites(TraceStates state, CancellationToken token)
    {
        var bySite = new Dictionary<int, (double Ms, double First, double Last, int Thread)>();
        var time = _model.SampleTime;
        int bit = (int)state;
        for (int i = 0; i < time.Length; i++)
        {
            if ((i & 0xFFFF) == 0) token.ThrowIfCancellationRequested();
            if ((bit & (1 << _model.SampleState[i])) == 0) continue;
            int node = _model.SampleStack[i];
            while (node > 0 && !_model.Frames[_model.Stacks.Frame(node)].IsUserCode) node = _model.Stacks.Parent(node);
            if (node == 0) continue;
            int frame = _model.Stacks.Frame(node);
            var site = bySite.TryGetValue(frame, out var existing) ? existing : (Ms: 0, First: time[i], Last: time[i], Thread: _model.SampleThread[i]);
            bySite[frame] = (site.Ms + _model.SampleWeight[i], site.First, time[i] + _model.SampleWeight[i], site.Thread);
        }
        return [.. bySite.OrderByDescending(p => p.Value.Ms).Select(p =>
        {
            var thread = _model.Threads[p.Value.Thread];
            return (new TraceFindingItem(_model.Frames[p.Key].Method, "On " + thread.Name, p.Value.Ms, p.Value.First, p.Value.Last, thread.Id, p.Key), thread.Kind == "UI");
        })];
    }
}
