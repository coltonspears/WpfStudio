using WpfStudio.Contracts.Profiling;
using WpfStudio.Profiling.Tracing;

namespace WpfStudio.Profiling.Tests.Tracing;

/// <summary>
/// Analysis over a trace built by hand, one sample a millisecond, so every expected number can be read off the test.
/// </summary>
public sealed class TraceAnalysisTests
{
    private const int Ui = 10, Pool = 20, Worker = 30;
    private static readonly string[] Loop = ["Shop.App.Main(class System.String[])", "System.Windows.Application.Run()", "System.Windows.Threading.Dispatcher.PushFrameImpl(class System.Windows.Threading.DispatcherFrame)"];
    private static readonly string[] PoolRoot = ["System.Threading.PortableThreadPool+WorkerThread.WorkerThreadStart()", "System.Threading.ThreadPoolWorkQueue.Dispatch()"];

    /// <summary>
    /// UI thread: idle 0-100, in OnClick 100-400 (Load 200 ms of which Parse 150 ms, Paint 100 ms), idle 400-500.
    /// Pool worker: Walk recursing three deep into Leaf 0-200, blocked on a task 200-350, parked 350-500.
    /// Plain thread: sleeping 0-100, waiting for a lock 100-160, reading 160-200.
    /// </summary>
    private static TraceAnalysis Shop(Action<TraceModelBuilder>? more = null, int parseMs = 150)
    {
        var builder = new TraceModelBuilder { ProcessName = "Shop", ProcessId = 4242, Runtime = ".NET 10.0.1", ProcessorCount = 8, DurationMs = 500 };
        int idle = builder.Stack("Shop", [.. Loop, "System.Windows.Threading.Dispatcher.GetMessage(value class MSG&,int,int32,int32)", "MS.Win32.UnsafeNativeMethods.GetMessageW(value class MSG&,value class HandleRef,int32,int32)"]);
        int click = builder.Stack("Shop", [.. Loop, "Shop.MainWindow.OnClick(class System.Object,class System.Windows.RoutedEventArgs)"]);
        int load = builder.Stack("Shop", [.. Loop, "Shop.MainWindow.OnClick(class System.Object,class System.Windows.RoutedEventArgs)", "Shop.Orders.Load(int32)"]);
        int parse = builder.Stack("Shop", [.. Loop, "Shop.MainWindow.OnClick(class System.Object,class System.Windows.RoutedEventArgs)", "Shop.Orders.Load(int32)", "Shop.Orders.Parse(class System.String)"]);
        int paint = builder.Stack("Shop", [.. Loop, "Shop.MainWindow.OnClick(class System.Object,class System.Windows.RoutedEventArgs)", "Shop.MainWindow.Paint()"]);
        for (int t = 0; t < 500; t++)
        {
            if (t is < 100 or >= 400) builder.AddSample(t, Ui, idle, managed: false);
            else if (t < 100 + parseMs) builder.AddSample(t, Ui, parse, managed: true);
            else if (t < 300) builder.AddSample(t, Ui, load, managed: true);
            else builder.AddSample(t, Ui, t < 399 ? paint : click, managed: true);
        }
        int leaf = builder.Stack("Shop", [.. PoolRoot, "Shop.Tree.Walk(int32)", "Shop.Tree.Walk(int32)", "Shop.Tree.Walk(int32)", "Shop.Tree.Leaf()"]);
        int walk = builder.Stack("Shop", [.. PoolRoot, "Shop.Tree.Walk(int32)", "Shop.Tree.Walk(int32)"]);
        int blocked = builder.Stack("Shop", [.. PoolRoot, "Shop.Sync.Run()", "System.Threading.Tasks.Task.Wait()", "System.Threading.Tasks.Task.InternalWait(int32,value class System.Threading.CancellationToken)",
            "System.Threading.Tasks.Task.SpinThenBlockingWait(int32,value class System.Threading.CancellationToken)", "System.Threading.ManualResetEventSlim.Wait(int32,value class System.Threading.CancellationToken)", "System.Threading.Monitor.Wait(class System.Object,int32)"]);
        int parked = builder.Stack("Shop", ["System.Threading.PortableThreadPool+WorkerThread.WorkerThreadStart()", "System.Threading.LowLevelLifoSemaphore.WaitForSignal(int32)", "System.Threading.LowLevelLifoSemaphore.WaitNative(class SafeWaitHandle,int32)"]);
        for (int t = 0; t < 500; t++)
            builder.AddSample(t + 0.5, Pool, t < 150 ? leaf : t < 200 ? walk : t < 350 ? blocked : parked, managed: t < 200);
        string[] thread = ["System.Threading.Thread.StartCallback()", "Shop.Importer.Run()"];
        int sleep = builder.Stack("Shop", [.. thread, "System.Threading.Thread.Sleep(int32)"]);
        int locked = builder.Stack("Shop", [.. thread, "Shop.Importer.Save()", "System.Threading.Monitor.Enter(class System.Object,bool&)", "System.Threading.Monitor.Enter_Slowpath(class System.Object)"]);
        int read = builder.Stack("Shop", [.. thread, "System.IO.FileStream.Read(unsigned int8[],int32,int32)", "Interop+Sys.Read(class SafeHandle,unsigned int8*,int32)"]);
        for (int t = 0; t < 200; t++) builder.AddSample(t + 0.25, Worker, t < 100 ? sleep : t < 160 ? locked : read, managed: false);
        builder.AddEvent(new(TraceEventKind.Contention, 100.25, 60, Worker, locked, "Lock taken in Importer.Save", "Held by thread 20."));
        for (int i = 0; i < 30; i++)
            builder.AddEvent(new(TraceEventKind.Exception, 110 + i, 0, Ui, parse, i < 20 ? "System.FormatException" : "System.IO.IOException", "Bad line " + i));
        builder.AddEvent(new(TraceEventKind.Allocation, 120, 0, Ui, parse, "System.String", "Small object heap") { Value = 300_000 });
        builder.AddEvent(new(TraceEventKind.Allocation, 310, 0, Ui, paint, "System.Byte[]", "Large object heap") { Value = 100_000 });
        builder.AddEvent(new(TraceEventKind.GarbageCollection, 250, 30, 0, 0, "Gen 2 blocking collection", "Induced") { Value = 2 });
        builder.AddEvent(new(TraceEventKind.Span, 100, 200, Ui, load, "LoadOrders", "Shop · db.table=Orders") { Key = "t/1" });
        builder.AddEvent(new(TraceEventKind.Span, 110, 80, Ui, load, "Query", "Shop") { Key = "t/2", ParentKey = "t/1" });
        builder.AddEvent(new(TraceEventKind.Span, 200, 40, Ui, load, "Query", "Shop") { Key = "t/3", ParentKey = "t/1" });
        builder.AddCounter("cpu-usage", "CPU Usage", "%", 100, 12);
        builder.AddCounter("cpu-usage", "CPU Usage", "%", 300, 48);
        more?.Invoke(builder);
        return new(builder.Build(), "s1");
    }

    [Fact]
    public void ThreadsAreNamedAndTheirStatesComeFromTheInnermostFrames()
    {
        var summary = Shop().GetSummary(default);
        var ui = Assert.Single(summary.Threads, t => t.ThreadId == Ui);
        Assert.Equal(("Main thread (UI)", "UI"), (ui.Name, ui.Kind));
        Assert.Equal(300, ui.RunningMs, 3);
        Assert.Equal(200, ui.IdleMs, 3);
        var pool = Assert.Single(summary.Threads, t => t.ThreadId == Pool);
        Assert.Equal(("Pool worker 1", "Pool"), (pool.Name, pool.Kind));
        Assert.Equal(200, pool.RunningMs, 3);
        Assert.Equal(150, pool.BlockedMs, 3);
        Assert.Equal(150, pool.IdleMs, 3);
        var worker = Assert.Single(summary.Threads, t => t.ThreadId == Worker);
        Assert.Equal(("Thread: Importer.Run", "Thread"), (worker.Name, worker.Kind));
        Assert.Equal(1, summary.SampleIntervalMs, 3);
        double State(TraceThreadState state) => summary.States.Single(s => s.State == state).Ms;
        Assert.Equal(500, State(TraceThreadState.Running), 3);
        Assert.Equal(150, State(TraceThreadState.BlockedOnTask), 3);
        Assert.Equal(100, State(TraceThreadState.Sleep), 3);
        Assert.Equal(60, State(TraceThreadState.Lock), 3);
        Assert.Equal(40, State(TraceThreadState.Io), 3);
        Assert.Equal(350, State(TraceThreadState.Idle), 3);
        Assert.Equal(0, State(TraceThreadState.Native), 3);
    }

    [Fact]
    public void CallTreeGivesInclusiveAndSelfTimeAndFollowsTheRequestedDepth()
    {
        var analysis = Shop();
        var tree = analysis.GetCallTree(new("s1", Depth: 8), default);
        Assert.Equal(500, tree.Total, 3);
        Assert.Equal("ms", tree.Unit);
        TraceCallTreeNode Find(string method) => Assert.Single(tree.Nodes, n => n.Method.StartsWith(method, StringComparison.Ordinal) && n.Depth == tree.Nodes.Where(m => m.Method.StartsWith(method, StringComparison.Ordinal)).Min(m => m.Depth));
        var click = Find("Shop.MainWindow.OnClick");
        Assert.Equal((300d, 1d, 2), (Math.Round(click.Inclusive, 3), Math.Round(click.Self, 3), click.ChildCount));
        Assert.Equal(0.6, click.Share, 3);
        var load = Find("Shop.Orders.Load");
        Assert.Equal((200d, 50d), (Math.Round(load.Inclusive, 3), Math.Round(load.Self, 3)));
        Assert.Equal(click.NodeId, load.ParentNodeId);
        Assert.Equal(150, Find("Shop.Orders.Parse").Self, 3);
        Assert.Equal(99, Find("Shop.MainWindow.Paint").Self, 3);
        // Children come heaviest first, and a second request continues from a node of the first.
        var top = analysis.GetCallTree(new("s1"), default);
        Assert.Equal(["Shop.App.Main(string[])", "System.Threading.PortableThreadPool.WorkerThread.WorkerThreadStart()"], top.Nodes.Select(n => n.Method));
        var below = analysis.GetCallTree(new("s1", ParentNodeId: click.NodeId), default);
        Assert.Equal(["Shop.Orders.Load(int)", "Shop.MainWindow.Paint()"], below.Nodes.Select(n => n.Method));
        Assert.All(below.Nodes, n => Assert.Equal(0, n.Depth));
        Assert.True(analysis.GetCallTree(new("s1", Depth: 8, MaxNodes: 3), default) is { Truncated: true, Nodes.Count: 3 });
        Assert.Contains("no node", Assert.Throws<ArgumentException>(() => analysis.GetCallTree(new("s1", ParentNodeId: 100_000), default)).Message);
    }

    [Fact]
    public void UserCodeOnlyFoldsFrameworkFramesIntoTheirCallers()
    {
        var analysis = Shop();
        var tree = analysis.GetCallTree(new("s1", new(UserCodeOnly: true), Depth: 4), default);
        Assert.Equal(500, tree.Total, 3);
        var main = Assert.Single(tree.Nodes, n => n.Method == "Shop.App.Main(string[])");
        var click = Assert.Single(tree.Nodes, n => n.Method.StartsWith("Shop.MainWindow.OnClick", StringComparison.Ordinal));
        Assert.Equal(main.NodeId, click.ParentNodeId);
        Assert.DoesNotContain(tree.Nodes, n => n.Method.StartsWith("System.", StringComparison.Ordinal));
        // The pool worker's recursion has no framework frame between its user frames; its root does.
        Assert.Contains(tree.Nodes, n => n.Method == "Shop.Tree.Walk(int)" && n.ParentNodeId == 0);
        // Waits fold into the method that waited.
        var wall = analysis.GetCallTree(new("s1", new(States: TraceStates.Wall, UserCodeOnly: true), Depth: 3), default);
        Assert.Equal(150, Assert.Single(wall.Nodes, n => n.Method == "Shop.Sync.Run()").Self, 3);
        Assert.Equal(60, Assert.Single(wall.Nodes, n => n.Method == "Shop.Importer.Save()").Self, 3);
        Assert.Equal(140, Assert.Single(wall.Nodes, n => n.Method == "Shop.Importer.Run()").Self, 3);
    }

    [Fact]
    public void TimeRangeThreadAndStateFiltersLimitEveryStackView()
    {
        var analysis = Shop();
        Assert.Equal(300, analysis.GetCallTree(new("s1", new(ThreadIds: [Ui])), default).Total, 3);
        Assert.Equal(100, analysis.GetCallTree(new("s1", new(StartMs: 100, EndMs: 200, ThreadIds: [Ui])), default).Total, 3);
        Assert.Equal(200, analysis.GetCallTree(new("s1", new(StartMs: 100, EndMs: 200)), default).Total, 3);
        Assert.Equal(150, analysis.GetCallTree(new("s1", new(States: TraceStates.BlockedOnTask)), default).Total, 3);
        Assert.Equal(850, analysis.GetCallTree(new("s1", new(States: TraceStates.Wall)), default).Total, 3);
        Assert.Equal(1200, analysis.GetCallTree(new("s1", new(States: TraceStates.All)), default).Total, 3);
        Assert.Equal(0, analysis.GetCallTree(new("s1", new(ThreadIds: [999])), default).Total, 3);
    }

    [Fact]
    public void HotSpotsCountARecursiveMethodOnce()
    {
        var spots = Shop().GetHotSpots(new("s1"), default);
        var walk = Assert.Single(spots.Items, s => s.Method == "Shop.Tree.Walk(int)");
        Assert.Equal(50, walk.Self, 3);
        Assert.Equal(200, walk.Inclusive, 3);
        Assert.Equal(0.4, walk.InclusiveShare, 3);
        Assert.Equal(["Shop.Orders.Parse(string)", "Shop.Tree.Leaf()", "Shop.MainWindow.Paint()"], spots.Items.Take(3).Select(s => s.Method));
        Assert.True(spots.Items[0].IsUserCode);
        var byInclusive = Shop().GetHotSpots(new("s1", Sort: "inclusive", Take: 2), default);
        Assert.Equal(2, byInclusive.Items.Count);
        Assert.True(byInclusive.Items[0].Inclusive >= byInclusive.Items[1].Inclusive);
        Assert.Equal(["Shop.Orders.Parse(string)"], Shop().GetHotSpots(new("s1", Search: "parse"), default).Items.Select(s => s.Method));
        Assert.Equal(spots.MethodCount, Shop().GetHotSpots(new("s1", Search: "parse"), default).MethodCount);
    }

    [Fact]
    public void MethodDetailsListCallersCalleesAndThreads()
    {
        var analysis = Shop();
        int load = analysis.GetHotSpots(new("s1", Search: "Orders.Load"), default).Items.Single().FrameId;
        var details = analysis.GetMethod(new("s1", load), default);
        Assert.Equal((50d, 200d), (Math.Round(details.Self, 3), Math.Round(details.Inclusive, 3)));
        Assert.Equal("Shop.MainWindow.OnClick(object, RoutedEventArgs)", Assert.Single(details.Callers).Method);
        Assert.Equal(1, details.Callers[0].Share, 3);
        Assert.Equal(("Shop.Orders.Parse(string)", 150d), (Assert.Single(details.Callees).Method, Math.Round(details.Callees[0].Value, 3)));
        Assert.Equal((Ui, 200d), (Assert.Single(details.Threads).ThreadId, Math.Round(details.Threads[0].Value, 3)));
        int walk = analysis.GetHotSpots(new("s1", Search: "Tree.Walk"), default).Items.Single().FrameId;
        var recursive = analysis.GetMethod(new("s1", walk), default);
        Assert.Equal(200, recursive.Inclusive, 3);
        Assert.Equal("System.Threading.ThreadPoolWorkQueue.Dispatch()", Assert.Single(recursive.Callers).Method);
        Assert.Equal(["Shop.Tree.Leaf()"], recursive.Callees.Select(c => c.Method));
    }

    [Fact]
    public void FlameGraphPlacesEachBoxInsideItsCallerAndKeepsTheWidestWhenCut()
    {
        var analysis = Shop();
        var graph = analysis.GetFlameGraph(new("s1"), default);
        Assert.Equal(500, graph.Total, 3);
        Assert.False(graph.Truncated);
        var byNode = graph.Nodes.ToDictionary(n => n.NodeId);
        Assert.Equal(2, graph.Nodes.Count(n => n.Depth == 0));
        Assert.Equal([0d, 300d], graph.Nodes.Where(n => n.Depth == 0).Select(n => Math.Round(n.Start, 3)));
        var tree = analysis.GetCallTree(new("s1", Depth: 16, MaxNodes: 1000), default);
        foreach (var node in tree.Nodes.Where(n => n.ParentNodeId > 0))
        {
            var box = byNode[node.NodeId];
            var parent = byNode[node.ParentNodeId];
            Assert.Equal(parent.Depth + 1, box.Depth);
            Assert.True(box.Start >= parent.Start - 1e-6 && box.Start + box.Value <= parent.Start + parent.Value + 1e-6);
        }
        Assert.Equal(graph.Nodes.Max(n => n.Depth) + 1, graph.MaxDepth);
        Assert.All(graph.Nodes, n => Assert.Contains(graph.Frames, f => f.FrameId == n.FrameId));
        var cut = analysis.GetFlameGraph(new("s1", MaxNodes: 4), default);
        Assert.True(cut.Truncated);
        Assert.Equal(4, cut.Nodes.Count);
        Assert.All(cut.Nodes.Where(n => n.Depth > 0), n => Assert.Contains(cut.Nodes, p => p.Depth == n.Depth - 1 && p.Start <= n.Start + 1e-6 && p.Start + p.Value >= n.Start + n.Value - 1e-6));
        // A subtree drawn on its own starts at its root.
        int click = tree.Nodes.Single(n => n.Method.StartsWith("Shop.MainWindow.OnClick", StringComparison.Ordinal)).NodeId;
        var zoomed = analysis.GetFlameGraph(new("s1", RootNodeId: click), default);
        Assert.Equal(300, zoomed.Total, 3);
        Assert.Equal(["Shop.Orders.Load(int)", "Shop.MainWindow.Paint()"], zoomed.Nodes.Where(n => n.Depth == 0).Select(n => zoomed.Frames.Single(f => f.FrameId == n.FrameId).Method));
        var wide = analysis.GetFlameGraph(new("s1", MinShare: 0.25), default);
        Assert.Equal(12, wide.Nodes.Count);
        Assert.All(wide.Nodes, n => Assert.True(n.Value >= 125));
    }

    [Fact]
    public void OtherMetricsWeighStacksByBytesWaitsAndThrows()
    {
        var analysis = Shop();
        var allocations = analysis.GetHotSpots(new("s1", new(Metric: TraceMetric.Allocations)), default);
        Assert.Equal((400_000d, "bytes"), (allocations.Total, allocations.Unit));
        Assert.Equal(("Shop.Orders.Parse(string)", 300_000d), (allocations.Items[0].Method, allocations.Items[0].Self));
        var contention = analysis.GetCallTree(new("s1", new(Metric: TraceMetric.Contention, UserCodeOnly: true), Depth: 3), default);
        Assert.Equal(60, contention.Total, 3);
        Assert.Equal(60, Assert.Single(contention.Nodes, n => n.Method == "Shop.Importer.Save()").Self, 3);
        var exceptions = analysis.GetHotSpots(new("s1", new(Metric: TraceMetric.Exceptions, StartMs: 110, EndMs: 120)), default);
        Assert.Equal((10d, "count"), (exceptions.Total, exceptions.Unit));
    }

    [Fact]
    public void AUiThreadAwayFromItsMessageLoopIsAFreezeWithItsCause()
    {
        var analysis = Shop();
        var summary = analysis.GetSummary(default);
        Assert.Equal((1, 300d), (summary.Totals.UiFreezeCount, Math.Round(summary.Totals.LongestUiFreezeMs, 3)));
        var finding = Assert.Single(summary.Findings, f => f.Id == "ui-freeze");
        Assert.Equal(("Responsiveness", "Low"), (finding.Category, finding.Severity));
        var item = Assert.Single(finding.Items);
        Assert.Equal((100d, 400d, Ui), (item.StartMs, item.EndMs, item.ThreadId!.Value));
        var freeze = analysis.GetEvent(item.EventId!.Value);
        Assert.Equal("UI thread busy for 300 ms", freeze.Event.Title);
        Assert.Contains("Mostly in Shop.Orders.Parse(string) (50", freeze.Event.Detail);
        Assert.Equal("Shop.Orders.Parse(string)", freeze.Stack[0].Method);
        // A handler that returns to the loop in time is not reported.
        var brief = Shop(parseMs: 150, more: null).Model.Events.Count(e => e.Kind == TraceEventKind.UiFreeze);
        Assert.Equal(1, brief);
        var builder = new TraceModelBuilder();
        int idle = builder.Stack("Shop", [.. Loop, "MS.Win32.UnsafeNativeMethods.GetMessageW(value class MSG&,value class HandleRef,int32,int32)"]);
        int busy = builder.Stack("Shop", [.. Loop, "Shop.MainWindow.OnClick()"]);
        for (int t = 0; t < 400; t++) builder.AddSample(t, Ui, t % 100 < 80 ? busy : idle, managed: t % 100 < 80);
        Assert.DoesNotContain(builder.Build().Events, e => e.Kind == TraceEventKind.UiFreeze);
    }

    [Fact]
    public void FindingsNameWhatIsWorthLookingAt()
    {
        var summary = Shop().GetSummary(default);
        Assert.Equal(["lock-contention", "gc-pauses", "sync-over-async", "ui-freeze", "exceptions", "hot-method"], summary.Findings.Select(f => f.Id));
        Assert.Equal(["High", "Medium", "Medium", "Low", "Low", "Info"], summary.Findings.Select(f => f.Severity));
        var blocked = summary.Findings.Single(f => f.Id == "sync-over-async");
        Assert.Equal(("Threads blocked 150 ms waiting for tasks", "Medium"), (blocked.Title, blocked.Severity));
        Assert.Equal(("Shop.Sync.Run()", "On Pool worker 1", 150d), (blocked.Items[0].Label, blocked.Items[0].Detail, Math.Round(blocked.Items[0].Value, 3)));
        var locks = summary.Findings.Single(f => f.Id == "lock-contention");
        Assert.Equal("Lock taken in Importer.Save", Assert.Single(locks.Items).Label);
        var thrown = summary.Findings.Single(f => f.Id == "exceptions");
        Assert.Equal(["System.FormatException", "System.IO.IOException"], thrown.Items.Select(i => i.Label));
        Assert.Equal([20d, 10d], thrown.Items.Select(i => i.Value));
        Assert.StartsWith("Orders.Parse is 30", summary.Findings.Single(f => f.Id == "hot-method").Title, StringComparison.Ordinal);
        Assert.Equal((1, 30d, 1, 30, 1, 60d, 400_000L, 3), (summary.Totals.GcCount, summary.Totals.GcPauseMs, summary.Totals.Gen2Count, summary.Totals.ExceptionCount,
            summary.Totals.ContentionCount, summary.Totals.ContentionMs, summary.Totals.AllocatedBytes, summary.Totals.SpanCount));
        // The hot path stops where the time forks.
        Assert.Equal(["Shop.App.Main(string[])", "System.Windows.Application.Run()", "System.Windows.Threading.Dispatcher.PushFrameImpl(DispatcherFrame)",
            "Shop.MainWindow.OnClick(object, RoutedEventArgs)", "Shop.Orders.Load(int)", "Shop.Orders.Parse(string)"], summary.HotPath.Select(s => s.Method));
        Assert.Equal(("Shop", true), (summary.Modules[0].Module, summary.Modules[0].IsUserCode));
        Assert.Contains(summary.Limits, l => l.Contains("sampled about every 1 ms", StringComparison.Ordinal));
        Assert.Equal(["cpu-usage"], summary.CounterNames);
    }

    [Fact]
    public void ABlockedUiThreadMakesSyncOverAsyncSevere()
    {
        var analysis = Shop(builder =>
        {
            int wait = builder.Stack("Shop", [.. Loop, "Shop.MainWindow.OnSave()", "System.Threading.Tasks.Task`1[System.Int32].get_Result()", "System.Threading.Tasks.Task.InternalWait(int32,value class System.Threading.CancellationToken)", "System.Threading.Monitor.Wait(class System.Object,int32)"]);
            for (int t = 500; t < 900; t++) builder.AddSample(t, Ui, wait, managed: false);
        });
        var finding = analysis.GetSummary(default).Findings.First();
        Assert.Equal(("sync-over-async", "High"), (finding.Id, finding.Severity));
        Assert.Equal(("Shop.MainWindow.OnSave()", "On Main thread (UI)"), (finding.Items[0].Label, finding.Items[0].Detail));
        // Blocking the UI thread is also time away from the message loop.
        Assert.Contains(analysis.Model.Events, e => e.Kind == TraceEventKind.UiFreeze && e.TimeMs == 500);
    }

    [Fact]
    public void TimelineBucketsEachThreadsDominantStateAndCarriesMarkersAndCounters()
    {
        var timeline = Shop().GetTimeline(new("s1", EndMs: 500, Buckets: 5), default);
        Assert.Equal((0d, 500d, 100d), (timeline.StartMs, timeline.EndMs, timeline.BucketMs));
        Assert.Equal([Ui, Pool, Worker], timeline.Lanes.Select(l => l.ThreadId));
        byte idle = (byte)TraceThreadState.Idle, running = (byte)TraceThreadState.Running;
        Assert.Equal([idle, running, running, running, idle], timeline.Lanes[0].States);
        Assert.Equal<byte>([0, 255, 255, 255, 0], timeline.Lanes[0].Activity);
        Assert.Equal<byte>([running, running, (byte)TraceThreadState.BlockedOnTask, (byte)TraceThreadState.BlockedOnTask, idle], timeline.Lanes[1].States);
        Assert.Equal<byte>([(byte)TraceThreadState.Sleep, (byte)TraceThreadState.Lock, byte.MaxValue, byte.MaxValue, byte.MaxValue], timeline.Lanes[2].States);
        Assert.Equal([1f, 2f, 1f, 1f, 0f], timeline.Cpu.Select(c => MathF.Round(c, 2)));
        Assert.Contains(timeline.Markers, m => m.Kind == TraceEventKind.UiFreeze && m.TimeMs == 100 && m.DurationMs == 300);
        Assert.Contains(timeline.Markers, m => m.Kind == TraceEventKind.GarbageCollection);
        Assert.DoesNotContain(timeline.Markers, m => m.Kind == TraceEventKind.Allocation);
        Assert.Equal(2, Assert.Single(timeline.Counters).Points.Count);
        // Zoomed in below the sampling interval, a sample still fills the buckets it covers.
        var zoomed = Shop().GetTimeline(new("s1", StartMs: 150, EndMs: 152, Buckets: 8, MaxThreads: 1), default);
        Assert.Equal(2, zoomed.HiddenThreads);
        Assert.All(Assert.Single(zoomed.Lanes).States, state => Assert.Equal(running, state));
        // One counter point either side of the window, so a line through it reaches both edges.
        Assert.Equal([100d, 300d], Assert.Single(zoomed.Counters).Points.Select(p => p.TimeMs));
    }

    [Fact]
    public void EventsArePagedSortedSearchedAndGrouped()
    {
        var analysis = Shop();
        var all = analysis.GetEvents(new("s1", Take: 1000), default);
        Assert.Equal(38, all.Total);
        Assert.True(all.Items.Zip(all.Items.Skip(1)).All(pair => pair.First.TimeMs <= pair.Second.TimeMs));
        var page = analysis.GetEvents(new("s1", TraceEventKind.Exception, Skip: 25, Take: 10), default);
        Assert.Equal((30, 5), (page.Total, page.Items.Count));
        Assert.Equal("Bad line 25", page.Items[0].Detail);
        var spans = analysis.GetEvents(new("s1", TraceEventKind.Span, Sort: "duration"), default);
        Assert.Equal(["LoadOrders", "Query", "Query"], spans.Items.Select(e => e.Title));
        Assert.Equal(320, spans.TotalDurationMs, 3);
        Assert.Equal(spans.Items[0].EventId, spans.Items[1].ParentEventId);
        Assert.Equal(-1, spans.Items[0].ParentEventId);
        // A window keeps the events that overlap it.
        Assert.Equal(["LoadOrders", "Query"], analysis.GetEvents(new("s1", TraceEventKind.Span, StartMs: 195, EndMs: 260), default).Items.Select(e => e.Title));
        Assert.Equal(10, analysis.GetEvents(new("s1", Search: "ioexception"), default).Total);
        Assert.Equal(1, analysis.GetEvents(new("s1", ThreadIds: [Worker]), default).Total);
        var groups = analysis.GetEventGroups(new("s1", TraceEventKind.Span), default);
        Assert.Equal(2, groups.Total);
        Assert.Equal(("LoadOrders", 1, 200d), (groups.Items[0].Title, groups.Items[0].Count, groups.Items[0].TotalMs));
        var query = groups.Items[1];
        Assert.Equal(("Query", 2, 120d, 60d, 80d), (query.Title, query.Count, query.TotalMs, query.AverageMs, query.MaxMs));
        Assert.Equal("Query", analysis.GetEvent(query.LongestEventId).Event.Title);
        Assert.Equal(80, analysis.GetEvent(query.LongestEventId).Event.DurationMs);
        Assert.Equal("System.String", analysis.GetEventGroups(new("s1", TraceEventKind.Allocation, Sort: "value"), default).Items[0].Title);
        var details = analysis.GetEvent(analysis.GetEvents(new("s1", TraceEventKind.Contention), default).Items.Single().EventId);
        Assert.Equal(["System.Threading.Monitor.Enter_Slowpath(object)", "System.Threading.Monitor.Enter(object, bool&)", "Shop.Importer.Save()", "Shop.Importer.Run()", "System.Threading.Thread.StartCallback()"], details.Stack.Select(f => f.Method));
        Assert.Contains("no event", Assert.Throws<ArgumentException>(() => analysis.GetEvent(5000)).Message);
    }

    [Fact]
    public void ComparisonMatchesMethodsByNameAndOrdersByChange()
    {
        var before = Shop(parseMs: 150);
        var after = Shop(parseMs: 50);
        var comparison = after.Compare(before, new("s0", "s1"), default);
        Assert.Equal((500d, 500d, "ms"), (Math.Round(comparison.BaselineTotal, 3), Math.Round(comparison.Total, 3), comparison.Unit));
        Assert.Equal(["Shop.Orders.Parse(string)", "Shop.Orders.Load(int)"], comparison.Methods.Take(2).Select(m => m.Method));
        var parse = comparison.Methods[0];
        Assert.Equal((150d, 50d), (Math.Round(parse.BaselineSelf, 3), Math.Round(parse.Self, 3)));
        var load = comparison.Methods[1];
        Assert.Equal((50d, 150d, 200d, 200d), (Math.Round(load.BaselineSelf, 3), Math.Round(load.Self, 3), Math.Round(load.BaselineInclusive, 3), Math.Round(load.Inclusive, 3)));
        Assert.NotNull(parse.FrameId);
        Assert.NotNull(parse.BaselineFrameId);
    }

    [Fact]
    public void ASampleNeverStandsForMoreThanTwentyIntervals()
    {
        var builder = new TraceModelBuilder();
        int work = builder.Stack("Shop", "Shop.App.Main()", "Shop.Orders.Load()");
        for (int t = 0; t < 100; t++) builder.AddSample(t, 1, work, managed: true);
        // The sampler stalled for half a second: those samples are missing, not a 500 ms method.
        for (int t = 600; t < 700; t++) builder.AddSample(t, 1, work, managed: true);
        var model = builder.Build();
        Assert.Equal(1, model.SampleIntervalMs, 3);
        Assert.Equal(20, model.SampleWeight[99], 3);
        Assert.Equal(1, model.SampleWeight[^1], 3);
        Assert.Equal(99 + 20 + 100, model.Threads[0].StateMs[0], 3);
    }

    [Fact]
    public void AnEmptyTraceAnswersEveryQuestionWithNothing()
    {
        var analysis = new TraceAnalysis(new TraceModelBuilder { ProcessName = "Empty" }.Build(), "s1");
        var summary = analysis.GetSummary(default);
        Assert.Empty(summary.Threads);
        Assert.Empty(summary.HotPath);
        Assert.Contains(summary.Limits, l => l.Contains("no CPU samples", StringComparison.Ordinal));
        Assert.Empty(analysis.GetCallTree(new("s1"), default).Nodes);
        Assert.Empty(analysis.GetHotSpots(new("s1"), default).Items);
        Assert.Empty(analysis.GetFlameGraph(new("s1"), default).Nodes);
        Assert.Empty(analysis.GetTimeline(new("s1"), default).Lanes);
        Assert.Equal(0, analysis.GetEvents(new("s1"), default).Total);
        // Results cross a pipe as JSON, which has no way to write the outcome of dividing by an empty total.
        object[] results = [summary, analysis.GetCallTree(new("s1"), default), analysis.GetHotSpots(new("s1"), default), analysis.GetFlameGraph(new("s1"), default),
            analysis.GetTimeline(new("s1"), default), analysis.GetEventGroups(new("s1"), default), analysis.Compare(analysis, new("s1", "s1"), default)];
        foreach (object result in results) Assert.NotEmpty(System.Text.Json.JsonSerializer.Serialize(result));
    }
}
