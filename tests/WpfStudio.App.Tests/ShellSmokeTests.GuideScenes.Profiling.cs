using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AvalonDock;
using AvalonDock.Layout;
using ICSharpCode.AvalonEdit;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.BuildInsights;
using WpfStudio.App.Features.DebugThreads;
using WpfStudio.App.Features.Performance;
using WpfStudio.App.Features.Profiling;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.App.Tests;

/// <summary>
/// The user guide's memory, performance and thread scenes; see ShellSmokeTests.GuideScenes.cs for the shared helpers. Each scene builds
/// a small practice app into the practice folder, runs it off camera and ends it when the scene is over.
/// </summary>
public sealed partial class ShellSmokeTests
{
    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> ProfilingGuideScenes() => new()
    {
        ["memory"] = RecordMemoryAsync,
        ["memory-diff"] = RecordMemoryDiffAsync,
        ["performance"] = RecordPerformanceAsync,
        ["performance-diff"] = RecordPerformanceDiffAsync,
        ["threads"] = RecordThreadsAsync,
        ["timing"] = RecordTimingAsync,
    };

    // ------------------------------------------------------------------ Memory

    private static async Task RecordMemoryAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var exe = await GuideDeskAsync(stage);
        using var desk = await GuideDeskStartAsync(exe);
        // Someone looked at three customers: each page was closed, and each is still in memory.
        await desk.SendAsync("open 3");
        var model = stage.Shell.MemoryProfiler;
        GuideMemoryReset(model);
        using var layout = GuideProfilingLayout(stage);
        recorder.Focus((Rect?)null);

        recorder.Beat("Find what keeps an object alive",
            "Find what keeps an object alive. The memory profiler takes a snapshot of a running app's managed heap, and shows why each object is still there.");
        await recorder.Hold(2.5);

        recorder.Beat("Choose Tools › Memory profiler, pick the running app, and choose Capture.",
            "Choose Tools, then Memory profiler. Pick the running app, here a practice app that opened and closed a few customer pages, and choose Capture. The app keeps running.");
        await GuideMenuPathAsync(recorder, "_Tools", "Memory profiler…");
        var pane = recorder.Find<MemoryProfilerPane>();
        await GuideMemoryCaptureAsync(stage, recorder, model, pane, desk);

        recorder.Beat("Start with Findings: each one is a pattern to check, not a verdict.",
            "Start with Findings. Here, some objects are kept alive only by event handlers. That is a common leak: a page that subscribed to an event that lives longer, and never unsubscribed.");
        var findings = Descendants<Border>(pane).First(border => border.Name == "FindingsPanel" && border.IsVisible);
        var card = GuideFindingCard(findings, "event-handlers");
        recorder.Focus(GuideAgentsArea(stage, 16, findings));
        await recorder.Hold(1);
        recorder.Focus(GuideAgentsArea(stage, 24, card));
        await recorder.PointAt(Descendants<TextBlock>(card).First(text => text.DataContext is FindingRow && text.Text == ((FindingRow)text.DataContext).Title), 2);

        recorder.Beat("Open Details and next steps, then choose the type to open one of its objects.",
            "Open Details and next steps. It says what to check, and lists the types involved. Choose one to open an instance in the object browser.");
        var expander = Descendants<Expander>(card).First();
        await recorder.Click(Descendants<ToggleButton>(expander).First(), () => expander.IsExpanded = true, 0.8);
        recorder.Focus(GuideAgentsArea(stage, 20, card));
        await recorder.Hold(1.2);
        var page = Descendants<Button>(card).First(button => button.IsVisible && button.DataContext is FindingItemRow row && row.Label.Contains("CustomerPage", StringComparison.Ordinal));
        await recorder.Click(page, 0.4);
        await GuideWaitAsync(() => model.Browser.Details?.Object.Type.EndsWith("CustomerPageViewModel", StringComparison.Ordinal) == true && !model.Browser.IsInspecting, "the page to open", 60);

        recorder.Beat("Compare Own with Retained: a small object can keep a large graph alive.",
            "Compare its own size with what it retains. The page itself is small, but it keeps its whole list of orders alive with it.");
        var browser = recorder.Find<MemoryObjectBrowser>();
        var own = Descendants<TextBlock>(browser).First(text => text.IsVisible && text.Text == "Own");
        var header = (FrameworkElement)GuideAncestor<Grid>(own).Parent;
        recorder.Focus(GuideAgentsArea(stage, 16, header));
        await recorder.Hold(1.2);
        await recorder.PointAt(Descendants<TextBlock>(browser).First(text => text.IsVisible && text.Text == "Retained"), 2);

        recorder.Beat("Open Why alive: each path runs from a root down to this object.",
            "Open Why alive. Each path runs from a root down to this object: here a static event, its list of handlers, and the handler that points at this page.");
        var whyAlive = Descendants<TabItem>(browser).First(tab => tab.Header as string == "Why alive");
        recorder.Focus(GuideAgentsArea(stage, 12, header, GuideAncestor<TabControl>(whyAlive)));
        await recorder.Click(whyAlive, () => whyAlive.IsSelected = true, 0.3);
        await GuideWaitAsync(() => model.Browser.RootPaths.Count > 0 && !model.Browser.IsInspecting, "the root paths");
        await Idle();
        // The object's header down to the end of its first root path, which takes about the height of the header again.
        var column = GuideAgentsArea(stage, 12, header, GuideAncestor<TabControl>(whyAlive));
        var tabsBottom = GuideAgentsArea(stage, 0, whyAlive).Bottom;
        recorder.Focus(new Rect(column.X, column.Y, column.Width, Math.Min(column.Height, tabsBottom + 260 - column.Y)));
        await recorder.Hold(3);

        recorder.Beat("Choose Graph to follow the references back to the root.",
            "Choose Graph to see the same owners drawn as a graph, with the roots at the top, and follow each reference back to where it starts.");
        var graphTab = GuideRecorder.Named<RadioButton>(pane, "Graph");
        recorder.Focus(GuideAgentsArea(stage, 40, graphTab));
        await recorder.Click(graphTab, () => model.ShowViewCommand.Execute(MemoryProfilerViewModel.GraphView.ToString()), 0.3);
        await GuideWaitAsync(() => model.Graph is { Nodes.Count: > 1 }, "the graph");
        recorder.Focus((Rect?)null);
        await recorder.Hold(3);

        GuideMemoryReset(model);
        await GuideCloseWorkbenchAsync(stage, WpfStudio.App.Features.Workbench.Workbenches.Profiler);
        await Idle();
    }

    private static async Task RecordMemoryDiffAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var exe = await GuideDeskAsync(stage);
        using var desk = await GuideDeskStartAsync(exe);
        await desk.SendAsync("open 1");
        var model = stage.Shell.MemoryProfiler;
        GuideMemoryReset(model);
        using var layout = GuideProfilingLayout(stage);
        recorder.Focus((Rect?)null);

        recorder.Beat("Compare two heap snapshots",
            "Compare two heap snapshots. Capture once the app has settled, repeat what you suspect leaks, and capture again to see what grew.");
        await recorder.Hold(2.5);

        recorder.Beat("Open Tools › Memory profiler, pick the app, and Capture once it has settled.",
            "Open Tools, then Memory profiler. Pick the app, and capture once it has started and settled.");
        await GuideMenuPathAsync(recorder, "_Tools", "Memory profiler…");
        var pane = recorder.Find<MemoryProfilerPane>();
        await GuideMemoryCaptureAsync(stage, recorder, model, pane, desk);

        recorder.Beat("Choose Set baseline: the next captures are compared with this one.",
            "Choose Set baseline. Later captures are compared with this one, type by type.");
        var baseline = GuideRecorder.Named<Button>(pane, "Set baseline");
        recorder.Focus(GuideAgentsArea(stage, 60, baseline));
        await recorder.Click(baseline, 1.5);

        recorder.Beat("Repeat the workflow a few times in the app, then Capture again.",
            "Repeat the same workflow a few times in the app, here opening and closing customer pages, and then capture again.");
        await desk.SendAsync("open 4");
        var capture = GuideRecorder.Named<Button>(pane, "Capture");
        recorder.Focus(GuideAgentsArea(stage, 16, GuideRecorder.Named<ComboBox>(pane, "Memory profiling process"), capture));
        await recorder.Click(capture, 0.6);
        await GuideMemoryCapturedAsync(model);
        recorder.Focus((Rect?)null);
        await recorder.Hold(1);

        recorder.Beat("Open Snapshots: each type shows how its count and size changed.",
            "Open Snapshots. The history shows each capture, and the table shows how the count and size of every type changed since the baseline.");
        var snapshots = GuideRecorder.Named<RadioButton>(pane, "Snapshots");
        recorder.Focus(GuideAgentsArea(stage, 16, GuideRecorder.Named<RadioButton>(pane, "Overview"), snapshots));
        await recorder.Click(snapshots, () => model.ShowViewCommand.Execute(MemoryProfilerViewModel.SnapshotsView.ToString()), 0.3);
        await GuideWaitAsync(() => model.ComparisonRows.Count > 0, "the comparison");
        var view = recorder.Find<MemorySnapshotsView>();
        recorder.Focus(GuideAgentsArea(stage, 8, view));
        await recorder.Hold(2.5);

        recorder.Beat("Choose Growing and My code to keep the types of your own code that grew.",
            "Choose Growing, and My code, to keep only the types of your own code that grew. The page type grew by one instance for each page that was closed.");
        var growing = GuideRecorder.Named<RadioButton>(view, "Growing");
        var list = GuideRecorder.Named<ListBox>(view, "Type changes");
        recorder.Focus(GuideAgentsArea(stage, 8, growing, list));
        await recorder.Click(growing, () => model.SetComparisonFilterCommand.Execute("Growing"), 0.5);
        var mine = GuideRecorder.Named<CheckBox>(view, "My code");
        if (mine.IsChecked != true) await recorder.Click(mine, 0.5);
        await GuideWaitAsync(() => model.ComparisonRows.Any(row => row.Name.EndsWith("CustomerPageViewModel", StringComparison.Ordinal)), "the page type in the comparison");
        recorder.Focus(GuideAgentsArea(stage, 8, growing, list));
        await recorder.Hold(2);

        recorder.Beat("Double-click a type that keeps growing to see its instances and owners.",
            "Double-click a type that keeps growing. Types lists its surviving instances, and shows that all of them are kept by the same static event.");
        var row = model.ComparisonRows.First(row => row.Name.EndsWith("CustomerPageViewModel", StringComparison.Ordinal));
        var item = GuideContainer(list, row);
        recorder.Focus(GuideAgentsArea(stage, 8, growing, list));
        await recorder.DoubleClick(item, () => model.OpenComparisonRowCommand.Execute(row), 0.3);
        await GuideWaitAsync(() => model.SelectedView == MemoryProfilerViewModel.TypesView && model.Flow is not null && !model.IsLoadingFlow && !model.Browser.IsInspecting, "the type's instances");
        recorder.Focus((Rect?)null);
        await recorder.Hold(3);

        GuideMemoryReset(model);
        await GuideCloseWorkbenchAsync(stage, WpfStudio.App.Features.Workbench.Workbenches.Profiler);
        await Idle();
    }

    /// <summary>Picks the practice app in the process list and captures it, keeping the capture's progress and its first views.</summary>
    private static async Task GuideMemoryCaptureAsync(GuideStage stage, GuideRecorder recorder, MemoryProfilerViewModel model, MemoryProfilerPane pane, GuideDesk desk)
    {
        var box = GuideRecorder.Named<ComboBox>(pane, "Memory profiling process");
        var capture = GuideRecorder.Named<Button>(pane, "Capture");
        recorder.Focus(GuideAgentsArea(stage, 16, box, capture));
        await GuidePickProcessAsync(recorder, box, model.Processes, model.RefreshProcessesCommand, desk.Id, process => model.SelectedProcess = process,
            () => model.Status = "1 accessible .NET process(es). Capturing briefly snapshots process memory without forcing a GC.");
        await recorder.Click(capture, 0.6);
        await GuideMemoryCapturedAsync(model);
        recorder.Focus((Rect?)null);
        await recorder.Hold(1.5);
    }

    private static Task GuideMemoryCapturedAsync(MemoryProfilerViewModel model) =>
        GuideWaitAsync(() => model.HasCapture && !model.IsBusy && !model.IsLoadingFirstViews && model.Retention.DominatorRoots.Count > 0 && !model.Browser.IsInspecting, "the capture", 120);

    /// <summary>A finding's card on the overview.</summary>
    private static Border GuideFindingCard(DependencyObject findings, string id) =>
        Descendants<ContentPresenter>(findings).Where(presenter => presenter.DataContext is FindingRow row && row.Insight.Id == id)
            .Select(presenter => Descendants<Border>(presenter).First()).FirstOrDefault()
        ?? throw new InvalidOperationException($"The capture has no '{id}' finding.");

    /// <summary>Off camera: closes the capture and forgets the snapshots and processes of an earlier scene.</summary>
    private static void GuideMemoryReset(MemoryProfilerViewModel model)
    {
        if (((ICommand)model.ClearBaselineCommand).CanExecute(null)) ((ICommand)model.ClearBaselineCommand).Execute(null);
        if (((ICommand)model.CloseCaptureCommand).CanExecute(null)) ((ICommand)model.CloseCaptureCommand).Execute(null);
        foreach (var snapshot in model.Snapshots.ToList()) ((ICommand)model.RemoveSnapshotCommand).Execute(snapshot);
        // Snapshots are numbered from the first of the session; a scene recorded after another starts again at #1, as it would alone.
        typeof(MemoryProfilerViewModel).GetField("_snapshotNumber", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(model, 0);
        model.SelectedProcess = null;
        model.Processes.Clear();
        model.SelectedView = MemoryProfilerViewModel.OverviewView;
        model.ComparisonFilter = "Changed";
        model.ComparisonOnlyMyCode = false;
        model.Status = "Open a full dump or capture a running .NET application to investigate memory.";
    }

    // ------------------------------------------------------------------ Performance

    private static async Task RecordPerformanceAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var exe = await GuideDeskAsync(stage);
        using var desk = await GuideDeskStartAsync(exe);
        var model = stage.Shell.PerformanceProfiler;
        await GuidePerformanceResetAsync(model);
        using var layout = GuideProfilingLayout(stage);
        recorder.Focus((Rect?)null);

        recorder.Beat("Locate a slow operation",
            "Locate a slow operation. Record the app while you make the delay happen once, then narrow the trace down to that moment.");
        await recorder.Hold(2.5);

        recorder.Beat("Choose Tools › Performance profiler, pick the running app, and choose Record.",
            "Choose Tools, then Performance profiler. Pick the running app, and choose Record.");
        await GuideMenuPathAsync(recorder, "_Tools", "Performance profiler…");
        var pane = recorder.Find<PerformanceProfilerPane>();
        await GuidePerformanceRecordAsync(stage, recorder, model, pane, desk);

        recorder.Beat("Make the delay happen once in the app, then choose Stop and analyze.",
            "Make the delay happen once in the app, here recalculating the order totals, then choose Stop and analyze.");
        await GuidePerformanceStopAsync(stage, recorder, model, pane, desk);

        recorder.Beat("Read Findings: a UI freeze names the thread and how long it was busy.",
            "Read Findings first. A UI freeze says which thread was busy, when, and for how long. The thread timeline shows the same stretch.");
        var overview = recorder.Find<TraceOverviewView>();
        var evidence = Descendants<Button>(overview).Where(button => button.IsVisible && button.IsEnabled && button.Command == model.ShowEvidenceCommand).ToList();
        var freeze = evidence.FirstOrDefault(button => GuideFindingTitle(button).Contains("UI", StringComparison.Ordinal)) ?? evidence.First();
        var timeline = GuideTimeline(pane);
        recorder.Focus(GuideAgentsArea(stage, 12, timeline, GuideAncestor<Border>(freeze)));
        await recorder.Hold(1.5);
        await recorder.PointAt(freeze, 1.5);

        recorder.Beat("Choose the evidence: every view narrows to that time on that thread.",
            "Choose the evidence. The timeline selects that time on that thread, and every view now counts only what happened there.");
        recorder.Focus(GuideAgentsArea(stage, 12, GuideAncestor<Border>(freeze)));
        await recorder.Click(freeze, 0.4);
        await GuideWaitAsync(() => model.HasRange, "the range");
        var zoom = GuideRecorder.Named<Button>(pane, "Zoom to the selected range");
        recorder.Focus(GuideAgentsArea(stage, 12, timeline, zoom));
        await recorder.Hold(1);
        await recorder.Click(zoom, 1.5);

        recorder.Beat("Open the flame graph: the widest box of your code is where the time went.",
            "Open the flame graph. Width is time, so the widest box of your own code is where the time went: FindRate, called for every order.");
        var flame = GuideRecorder.Named<RadioButton>(pane, "Flame graph");
        await recorder.Click(flame, () => model.ShowViewCommand.Execute(PerformanceProfilerViewModel.FlameView.ToString()), 0.3);
        await GuideWaitAsync(() => model.Flame is { Nodes.Count: > 1 }, "the flame graph");
        await Idle();
        // The boxes fill the top of the view, left of the inspector; the selected range stays in sight above them.
        var boxes = GuideAgentsArea(stage, 0, recorder.Find<TraceFlameView>());
        recorder.Focus(new Rect(boxes.X, boxes.Y - 50, boxes.Width, 300));
        await recorder.Hold(3);

        recorder.Beat("Open Hot spots and select FindRate: the inspector shows who calls it.",
            "Open Hot spots, which ranks methods by their own time. Select FindRate, and the inspector shows which method calls it, and what it calls in turn.");
        await GuidePerformanceHotSpotAsync(stage, recorder, model, pane);

        await GuidePerformanceResetAsync(model);
        await GuideCloseWorkbenchAsync(stage, WpfStudio.App.Features.Workbench.Workbenches.Performance);
    }

    private static async Task RecordPerformanceDiffAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var model = stage.Shell.PerformanceProfiler;
        await GuidePerformanceResetAsync(model);
        // Off camera: the trace of the slow totals, then the fix, built and started.
        var slow = await GuideDeskAsync(stage);
        using (var before = await GuideDeskStartAsync(slow))
        {
            stage.Shell.ShowToolCommand.Execute("Performance");
            await GuideWaitAsync(() => recorder.FindAll<PerformanceProfilerPane>().Any(), "the performance profiler");
            model.Processes.Add(GuideProcessOf(before));
            model.SelectedProcess = model.Processes.Single();
            await model.StartCommand.ExecuteAsync(null);
            await GuideWaitAsync(() => model.Recordings.Count == 1, "the first recording");
            await Task.Delay(600);
            await before.SendAsync("totals");
            await Task.Delay(600);
            await model.StopCommand.ExecuteAsync(model.Recordings[0]);
            await GuideWaitAsync(() => model.HasTrace && model.Summary is not null && model.Kpis.Count > 0, "the first trace", 120);
        }
        var fixedExe = await GuideDeskAsync(stage, indexed: true);
        using var desk = await GuideDeskStartAsync(fixedExe);
        model.SelectedProcess = null;
        model.Processes.Clear();
        using var layout = GuideProfilingLayout(stage);
        var pane = recorder.Find<PerformanceProfilerPane>();
        recorder.Focus((Rect?)null);

        recorder.Beat("Compare two performance traces",
            "Compare two performance traces. Record the same steps before and after a change, and WpfStudio lines the two traces up, method by method.");
        await recorder.Hold(2.5);

        recorder.Beat("Start from the slow trace: Hot spots puts FindRate first.",
            "Start from the trace of the slow version. Hot spots puts FindRate first, and its callers show RecalculateTotals asks for a rate once for every order.");
        await GuidePerformanceHotSpotAsync(stage, recorder, model, pane);

        recorder.Beat("After the change, record the same steps again, with the same build.",
            "After changing FindRate to look the rate up by region, record the same steps again, with the same input and the same build configuration.");
        await GuidePerformanceRecordAsync(stage, recorder, model, pane, desk);
        await GuidePerformanceStopAsync(stage, recorder, model, pane, desk);

        recorder.Beat("Open Compare and choose the earlier trace under Since.",
            "Open Compare, and choose the earlier trace as the one to compare with.");
        var compare = GuideRecorder.Named<RadioButton>(pane, "Compare");
        await recorder.Click(compare, () => model.ShowViewCommand.Execute(PerformanceProfilerViewModel.CompareView.ToString()), 0.4);
        var view = recorder.Find<TraceCompareView>();
        var since = GuideRecorder.Named<ComboBox>(view, "Trace to compare with");
        recorder.Focus(GuideAgentsArea(stage, 30, since));
        await GuideChooseItemAsync(recorder, since, model.BaselineChoices.First());
        await GuideWaitAsync(() => model.Deltas.Count > 0, "the comparison", 60);

        recorder.Beat("The largest changes come first: FindRate's own time fell the most.",
            "The largest changes come first. FindRate's own time fell the most, and the summary shows how much less time the same steps took.");
        recorder.Focus(GuideAgentsArea(stage, 8, view));
        await recorder.Hold(1.5);
        var deltas = GuideRecorder.Named<ListBox>(view, "Methods that changed");
        var top = deltas.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement ?? throw new InvalidOperationException("The comparison shows no rows.");
        await recorder.PointAt(top, 2.5);

        await GuidePerformanceResetAsync(model);
        await GuideCloseWorkbenchAsync(stage, WpfStudio.App.Features.Workbench.Workbenches.Performance);
    }

    /// <summary>Picks the practice app in the list of processes to record, and starts recording it.</summary>
    private static async Task GuidePerformanceRecordAsync(GuideStage stage, GuideRecorder recorder, PerformanceProfilerViewModel model, PerformanceProfilerPane pane, GuideDesk desk)
    {
        var box = GuideRecorder.Named<ComboBox>(pane, "Process to record");
        var record = GuideRecorder.Named<Button>(pane, "Record");
        recorder.Focus(GuideAgentsArea(stage, 16, box, record));
        await GuidePickListedAsync(recorder, box, model.Processes, desk, process => model.SelectedProcess = process);
        await recorder.Click(record, 0.4);
        await GuideWaitAsync(() => model.Recordings.Count == 1 && model.Recordings[0].Elapsed != "0:00", "the recording to start", 60);
    }

    /// <summary>Makes the app recalculate its totals while it is recorded, then stops and waits for the analysis.</summary>
    private static async Task GuidePerformanceStopAsync(GuideStage stage, GuideRecorder recorder, PerformanceProfilerViewModel model, PerformanceProfilerPane pane, GuideDesk desk)
    {
        var stop = GuideRecorder.Named<Button>(pane, "Stop and analyze");
        recorder.Focus(GuideAgentsArea(stage, 16, GuideAncestor<Border>(stop)));
        await recorder.Hold(0.8);
        await Task.Delay(400);
        await desk.SendAsync("totals");
        await Task.Delay(600);
        await recorder.Hold(0.6);
        await recorder.Click(stop, 0.6);
        await GuideWaitAsync(() => model.HasTrace && model.Recordings.Count == 0 && model.Summary is not null && model.Timeline is not null && model.Kpis.Count > 0, "the trace", 120);
        recorder.Focus((Rect?)null);
        await recorder.Hold(1.5);
    }

    /// <summary>Opens Hot spots and selects FindRate, so the inspector shows its callers.</summary>
    private static async Task GuidePerformanceHotSpotAsync(GuideStage stage, GuideRecorder recorder, PerformanceProfilerViewModel model, PerformanceProfilerPane pane)
    {
        var tab = GuideRecorder.Named<RadioButton>(pane, "Hot spots");
        recorder.Focus((Rect?)null);
        await recorder.Click(tab, () => model.ShowViewCommand.Execute(PerformanceProfilerViewModel.HotSpotsView.ToString()), 0.4);
        await GuideWaitAsync(() => model.HotSpots.Any(row => row.Method.Contains("FindRate", StringComparison.Ordinal)), "the hot spots");
        if (!model.ShowInspector) model.ShowInspector = true;
        await Idle();
        var list = GuideRecorder.Named<ListBox>(pane, "Hot spots");
        var findRate = model.HotSpots.First(row => row.Method.Contains("FindRate", StringComparison.Ordinal));
        var item = GuideContainer(list, findRate);
        await recorder.Click(item, () => model.SelectedHotSpot = findRate, 0.4);
        await GuideWaitAsync(() => model.Method is not null && model.Callers.Count > 0, "the method inspector");
        recorder.Focus((Rect?)null);
        await recorder.Hold(3);
    }

    /// <summary>The title of the finding a piece of evidence belongs to.</summary>
    private static string GuideFindingTitle(FrameworkElement evidence)
    {
        var card = GuideAncestor<Border>(GuideAncestor<ItemsControl>(evidence));
        return Descendants<TextBlock>(card).FirstOrDefault()?.Text ?? "";
    }

    private static FrameworkElement GuideTimeline(DependencyObject pane) =>
        Descendants<FrameworkElement>(pane).First(element => element.IsVisible && element.GetType().Name == "ThreadTimeline");

    /// <summary>Off camera: closes the traces and recordings of an earlier scene and forgets its processes.</summary>
    private static async Task GuidePerformanceResetAsync(PerformanceProfilerViewModel model)
    {
        // The first showing of the workbench lists every process that can be recorded, which takes a long while here and is not
        // shown: the scenes put the practice app in the list themselves, so the listing is skipped.
        typeof(PerformanceProfilerViewModel).GetField("_initialized", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(model, true);
        foreach (var recording in model.Recordings.ToList()) ((ICommand)model.DiscardCommand).Execute(recording);
        await GuideWaitAsync(() => model.Recordings.Count == 0, "the recordings to end");
        while (model.HasTrace) await model.CloseTraceCommand.ExecuteAsync(null);
        model.SelectedProcess = null;
        model.Processes.Clear();
        model.SelectedView = PerformanceProfilerViewModel.OverviewView;
        await Idle();
    }

    /// <summary>Chooses an item of a drop-down list by what it stands for rather than by its text.</summary>
    private static async Task GuideChooseItemAsync(GuideRecorder recorder, ComboBox box, object choice, double weight = 0.8)
    {
        await recorder.Click(box, () => { box.IsDropDownOpen = true; GuidePump(300); }, 0.7);
        var item = recorder.FindAll<ComboBoxItem>(item => ItemsControl.ItemsControlFromItemContainer(item) == box && Equals(box.ItemContainerGenerator.ItemFromContainer(item), choice)).First();
        await recorder.Click(item, () => { box.SelectedItem = choice; box.IsDropDownOpen = false; GuidePump(400); }, weight);
    }

    // ------------------------------------------------------------------ Threads

    private static async Task RecordThreadsAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var exe = await GuideDeskAsync(stage, indexed: null);
        using var desk = await GuideDeskStartAsync(exe);
        var debugger = stage.Shell.Debugger;
        await debugger.AttachToAsync(desk.Id);
        await GuideWaitAsync(() => debugger.IsActive && !debugger.IsStopped, "the debugger to attach", 60);
        // Debug › Pause asks the adapter to pause the thread the debugger last stopped on, and right after an attach there is none, so
        // netcoredbg refuses it. A first stop, at a function breakpoint where the report starts, gives it one.
        const string start = "OrderDesk.ReportsViewModel.LoadSalesReport";
        debugger.FunctionBreakpointName = start;
        await debugger.AddFunctionBreakpointCommand.ExecuteAsync(null);
        // The reports screen opens, and the app stops responding.
        await desk.SendAsync("report", wait: false);
        await GuideWaitAsync(() => debugger.IsStopped, "the first stop", 60);
        debugger.SelectedFunctionBreakpoint = debugger.FunctionBreakpoints.First(breakpoint => breakpoint.Name == start);
        await debugger.RemoveFunctionBreakpointCommand.ExecuteAsync(null);
        await debugger.ContinueCommand.ExecuteAsync(null);
        await GuideWaitAsync(() => !debugger.IsStopped, "the program to run on", 60);
        await Task.Delay(1500);
        var threads = stage.Shell.DebugThreads;
        try
        {
            await stage.Shell.OpenDocumentAsync(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(exe)!)!)!)!, "Reports.cs"));
            using var layout = GuideProfilingLayout(stage);
            recorder.Focus((Rect?)null);

            recorder.Beat("Trace a blocked UI thread",
                "Trace a blocked UI thread. When an app stops responding, Threads and stacks shows what each of its threads was doing at the moment you paused it.");
            await recorder.Hold(2.5);

            recorder.Beat("With the debugger attached to the frozen app, choose Debug › Pause.",
                "Here the debugger is attached to an app that stopped responding. Choose Debug, then Pause.");
            await GuideMenuPathAsync(recorder, "_Debug", "Pause");
            await GuideWaitAsync(() => debugger.IsStopped, "the program to pause", 60);
            await recorder.Hold(1);

            recorder.Beat("Choose Debug › Threads and stacks. The summary says what stands out.",
                "Choose Debug, then Threads and stacks. The summary says the UI thread waits for a task, while another thread waits for the UI thread: a possible deadlock, not a proven one.");
            await GuideMenuPathAsync(recorder, "_Debug", "Threads and stacks…");
            await GuideWaitAsync(() => threads.IsOpen && threads.HasLists, "the threads", 120);
            var overlay = recorder.Find<DebugThreadsOverlay>();
            var summary = Descendants<TextBlock>(overlay).First(text => text.IsVisible && text.Text == threads.Summary);
            var list = GuideRecorder.Named<ListBox>(overlay, "Threads");
            var stack = GuideRecorder.Named<ListBox>(overlay, "Stack of the selected thread");
            var rows = GuideThreadRows(stage, list, threads);
            // The summary and the threads under it, as wide as the list and the words of the summary go.
            recorder.Focus(Rect.Union(rows, new Rect(rows.X, GuideAgentsArea(stage, 12, summary).Y, rows.Width + 110, 1)));
            await recorder.Hold(1);
            await recorder.PointAt(summary, 2.5);

            recorder.Beat("Select the UI thread: its stack shows the wait, under it your code.",
                "Select the UI thread. Its stack shows Task Wait, and under it LoadSalesReport, the method of your own code that waits.");
            var ui = threads.Rows.First(row => row.Info.Kind == WpfStudio.Core.Debugging.DebugThreads.DebugThreadsKind.Ui);
            recorder.Focus(rows);
            await recorder.Click(GuideContainer(list, ui), () => threads.SelectedRow = ui, 0.5);
            recorder.Focus(GuideStackTop(stage, stack, "LoadSalesReport"));
            await recorder.Hold(0.6);
            await recorder.PointAt(GuideStackFrame(stack, "LoadSalesReport"), 2);

            recorder.Beat("Select the thread that waits for the UI thread: the other half.",
                "Now select the thread that waits for the UI thread. It is in Dispatcher Invoke, called from QuerySales, and the UI thread is waiting for it to finish.");
            var worker = threads.Rows.First(row => row.Info.Hint.Activity == WpfStudio.Core.Debugging.DebugThreads.DebugThreadsActivity.WaitingForUiThread);
            recorder.Focus(rows);
            await recorder.Click(GuideContainer(list, worker), () => threads.SelectedRow = worker, 0.5);
            recorder.Focus(GuideStackTop(stage, stack, "QuerySales"));
            await recorder.Hold(0.6);
            await recorder.PointAt(GuideStackFrame(stack, "QuerySales"), 2);

            recorder.Beat("Choose Stacks to merge the threads by the frames they share.",
                "Choose Stacks to merge the threads by the frames they share, read from where each one started.");
            var stacksTab = Descendants<TabItem>(overlay).First(tab => tab.Header as string == "Stacks");
            // The merged stacks fill the left half of the tab, from its headers down.
            var tabs = GuideAgentsArea(stage, 0, GuideAncestor<TabControl>(stacksTab)!);
            var merged = new Rect(tabs.X, tabs.Y, tabs.Width / 2, tabs.Width / 2 * GuideRecorder.Height / GuideRecorder.Width);
            recorder.Focus(merged);
            await recorder.Click(stacksTab, () => stacksTab.IsSelected = true, 0.4);
            await recorder.Hold(3);

            recorder.Beat("Back on Threads, double-click your frame to open its line in the editor.",
                "Back on Threads, double-click a frame of your own code, such as LoadSalesReport, to open its line in the editor, where the wait is.");
            var threadsTab = Descendants<TabItem>(overlay).First(tab => tab.Header as string == "Threads");
            recorder.Focus(Rect.Union(rows, GuideAgentsArea(stage, 12, threadsTab)));
            await recorder.Click(threadsTab, () => threadsTab.IsSelected = true, 0.3);
            recorder.Focus(rows);
            await recorder.Click(GuideContainer(list, ui), () => threads.SelectedRow = ui, 0.3);
            recorder.Focus(GuideStackTop(stage, stack, "LoadSalesReport"));
            var frame = GuideStackFrame(stack, "LoadSalesReport");
            var row = (DebugThreadsFrameRow)frame.DataContext;
            // The editor under the overlay already shows the file: the camera moves to the two methods as the overlay closes.
            var editor = recorder.FindAll<TextEditor>(editor => editor.Text.Contains("LoadSalesReport", StringComparison.Ordinal)).First();
            var methods = GuideEditorLines(stage, editor, 11, 24);
            await recorder.DoubleClick(frame, () => { threads.GoToFrameCommand.Execute(row); recorder.Focus(methods); }, 0.3);
            await GuideWaitAsync(() => !threads.IsOpen, "the editor", 60);
            await recorder.Hold(3);
        }
        finally
        {
            if (threads.IsOpen) threads.CloseCommand.Execute(null);
            if (debugger.CanDetach) await debugger.DetachCommand.ExecuteAsync(null);
            await GuideWaitAsync(() => !debugger.IsActive, "the debugger to detach", 60);
        }
    }

    // ------------------------------------------------------------------ Build timing

    private static async Task RecordTimingAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        await GuideDeskAsync(stage, indexed: null);
        var shell = stage.Shell;
        var report = shell.BuildInsights;
        // Off camera: an earlier timed rebuild of the same scope, for the comparison at the end.
        await GuideWaitAsync(() => !shell.IsBusy && shell.RebuildWithTimingReportCommand.CanExecute(null), "the workspace", 120);
        await shell.RebuildWithTimingReportCommand.ExecuteAsync(null);
        await GuideWaitAsync(() => report.IsOpen && !shell.IsBusy, "the first timing report", 180);
        report.CloseCommand.Execute(null);
        await GuideWaitAsync(() => !report.IsOpen, "the report to close", 30);
        var earlier = report.Report;
        try
        {
            using var layout = GuideProfilingLayout(stage);
            recorder.Focus((Rect?)null);

            recorder.Beat("Find where build time went",
                "Find where build time went. A timing report breaks one build down into the projects, targets and tasks that took its time.");
            await recorder.Hold(2.5);

            recorder.Beat("Choose Build › Rebuild with timing report: it rebuilds as usual, then reports.",
                "Choose Build, then Rebuild with timing report. It rebuilds exactly what Rebuild would, then opens the report. Compare a rebuild with a rebuild, and a build with a build.");
            await GuideMenuPathAsync(recorder, "_Build", "Rebuild with timing report");
            await GuideWaitAsync(() => report.IsOpen && !shell.IsBusy && !ReferenceEquals(report.Report, earlier), "the timing report", 180);
            await Idle();
            var overlay = recorder.Find<BuildInsightsOverlay>();
            var findings = GuideRecorder.Named<ItemsControl>(overlay, "What stands out");
            var headline = Descendants<TextBlock>(overlay).First(text => text.IsVisible && text.Text == report.Headline);
            var tabs = Descendants<TabControl>(overlay).First(tab => tab.IsVisible);
            recorder.Focus(GuideAgentsArea(stage, 16, headline, findings));
            await recorder.Hold(1);

            recorder.Beat("Read the headline, then What stands out: any work that took an unusual share.",
                "Read the headline: what was built, and how long it took. Then What stands out: it names any project or step that took an unusual share of the time, or says that nothing did.");
            recorder.Focus(GuideAgentsArea(stage, 16, headline, findings));
            await recorder.PointAt(headline, 1.2);
            await recorder.PointAt(findings, 2.5);

            recorder.Beat("Projects shows each project's time, its share, and whether it was built.",
                "Projects shows each project's time, its share of the build, and whether it was built or already up to date. A project's time includes waiting for the projects it references.");
            var grid = GuideRecorder.Named<DataGrid>(overlay, "Projects");
            var top = GuideTimingTop(stage, tabs);
            recorder.Focus(top);
            await recorder.Hold(1);
            await recorder.PointAt(Descendants<DataGridRow>(grid).First(), 2.5);

            recorder.Beat("Open Targets, then Tasks: what each step does, how long it took, and how often.",
                "Open Targets, then Tasks. Each row is a step MSBuild ran, with what it does, how long it took, and how many times it ran.");
            foreach (var name in new[] { "Targets", "Tasks" })
            {
                var tab = Descendants<TabItem>(tabs).First(item => item.Header as string == name);
                await recorder.Click(tab, () => tab.IsSelected = true, 0.4);
                await Idle();
                recorder.Focus(GuideTimingTop(stage, tabs));
                await recorder.Hold(1.8);
            }

            recorder.Beat("Open Compared with the previous run to see what got faster or slower.",
                "Open Compared with the previous run. It lists the projects and targets whose time changed the most since the last timed build of the same scope.");
            var compared = Descendants<TabItem>(tabs).First(item => item.Header as string == "Compared with the previous run");
            await recorder.Click(compared, () => compared.IsSelected = true, 0.4);
            await Idle();
            recorder.Focus(GuideTimingTop(stage, tabs));
            await recorder.Hold(3);
        }
        finally
        {
            if (report.IsOpen) report.CloseCommand.Execute(null);
            await Idle();
        }
    }

    /// <summary>The report's tabs and the first rows under them: what fits in a picture as wide as the tabs.</summary>
    private static Rect GuideTimingTop(GuideStage stage, TabControl tabs)
    {
        var area = GuideAgentsArea(stage, 8, tabs);
        return new Rect(area.X, area.Y, area.Width, Math.Min(area.Height, area.Width * GuideRecorder.Height / GuideRecorder.Width * 0.6));
    }

    /// <summary>Off camera: closes the workbench's tab as its close button would, so the next scene starts where a user would.</summary>
    private static async Task GuideCloseWorkbenchAsync(GuideStage stage, string workbench)
    {
        await Idle();
        if (stage.Shell.ActiveWorkbench == workbench) await stage.Shell.CloseActiveCommand.ExecuteAsync(null);
        await Idle();
    }

    /// <summary>The thread list, from its column headers down to its last thread.</summary>
    private static Rect GuideThreadRows(GuideStage stage, ListBox list, DebugThreadsViewModel threads)
    {
        var top = GuideAgentsArea(stage, 0, list);
        var last = GuideAgentsArea(stage, 12, GuideContainer(list, threads.Rows[threads.Rows.Count - 1]));
        return new Rect(top.X - 12, top.Y - 36, top.Width + 24, last.Bottom - top.Y + 36);
    }

    /// <summary>The selected thread's stack, from its heading down to a little past the frame of <paramref name="method"/>.</summary>
    private static Rect GuideStackTop(GuideStage stage, ListBox stack, string method)
    {
        var top = GuideAgentsArea(stage, 0, stack);
        var frame = GuideAgentsArea(stage, 0, GuideStackFrame(stack, method));
        return new Rect(top.X - 12, top.Y - 36, top.Width + 24, frame.Bottom + 60 - top.Y + 36);
    }

    /// <summary>The editor's lines <paramref name="first"/> to <paramref name="last"/>, with the line numbers, as wide as the code goes.</summary>
    private static Rect GuideEditorLines(GuideStage stage, TextEditor editor, int first, int last)
    {
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        var root = (UIElement)stage.Window.Content;
        var origin = view.TranslatePoint(new Point(0, 0), root);
        var left = editor.TranslatePoint(new Point(0, 0), root).X;
        var top = origin.Y + view.GetVisualTopByDocumentLine(first) - view.VerticalOffset;
        var bottom = origin.Y + view.GetVisualTopByDocumentLine(Math.Min(last + 1, editor.Document.LineCount)) - view.VerticalOffset;
        return Rect.Intersect(new Rect(left, top - 12, Math.Min(editor.ActualWidth, 960), bottom - top + 24), new Rect(0, 0, GuideRecorder.Width, GuideRecorder.Height));
    }

    private static FrameworkElement GuideStackFrame(ListBox stack, string method)
    {
        var frame = stack.Items.OfType<DebugThreadsFrameRow>().First(row => row.Name.Contains(method, StringComparison.Ordinal));
        return GuideContainer(stack, frame);
    }

    // ------------------------------------------------------------------ The practice app

    /// <summary>
    /// Off camera: writes the practice app into the practice folder, builds it when its source changed, and opens it as the workspace.
    /// <paramref name="indexed"/> chooses the version of the tax table: false the slow one, true the fixed one, null whichever was built last.
    /// </summary>
    private static async Task<string> GuideDeskAsync(GuideStage stage, bool? indexed = false)
    {
        var folder = Path.Combine(stage.Practice, "OrderDeskApp");
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, "bin", "Debug", "net10.0-windows", "OrderDesk.exe");
        var changed = false;
        foreach (var (name, text) in GuideDeskFiles(indexed ?? false))
        {
            var path = Path.Combine(folder, name);
            if (File.Exists(path) && (indexed is null && name == "TaxTable.cs" || await File.ReadAllTextAsync(path) == text)) continue;
            await File.WriteAllTextAsync(path, text);
            changed = true;
        }
        if (changed || !File.Exists(exe)) await GuideDeskBuildAsync(folder);
        var project = Path.Combine(folder, "OrderDesk.csproj");
        if (!string.Equals(stage.Shell.Workspace?.Path, project, StringComparison.OrdinalIgnoreCase)) await stage.Shell.LoadWorkspaceAsync(project);
        await Idle();
        return exe;
    }

    private static async Task GuideDeskBuildAsync(string folder)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "build", "OrderDesk.csproj", "-c", "Debug", "-nologo", "-v:q", "-nodeReuse:false", "-p:UseSharedCompilation=false" }) start.ArgumentList.Add(argument);
        // The shell found MSBuild for its own use; the build of the practice app finds its own.
        foreach (var name in start.Environment.Keys.Where(key => key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)).ToList()) start.Environment.Remove(name);
        using var build = Process.Start(start)!;
        var output = build.StandardOutput.ReadToEndAsync();
        var error = build.StandardError.ReadToEndAsync();
        await build.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
        if (build.ExitCode != 0) throw new InvalidOperationException("The practice app did not build: " + await output + await error);
    }

    private static async Task<GuideDesk> GuideDeskStartAsync(string exe)
    {
        var start = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
        var desk = new GuideDesk(Process.Start(start)!);
        try
        {
            var ready = await desk.Process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30));
            if (ready != "READY") throw new InvalidOperationException($"The practice app said '{ready}' instead of READY.");
            return desk;
        }
        catch { desk.Dispose(); throw; }
    }

    /// <summary>The practice app, running: each command is a line on its input, answered with DONE once its UI thread has run it.</summary>
    private sealed class GuideDesk(Process process) : IDisposable
    {
        public Process Process { get; } = process;
        public int Id => Process.Id;

        public async Task SendAsync(string command, bool wait = true)
        {
            await Process.StandardInput.WriteLineAsync(command);
            await Process.StandardInput.FlushAsync();
            if (!wait) return;
            var answer = await Process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60));
            if (answer != "DONE") throw new InvalidOperationException($"The practice app answered '{answer}' to {command}.");
        }

        public void Dispose()
        {
            try
            {
                if (!Process.HasExited) { Process.Kill(); Process.WaitForExit(10_000); }
            }
            catch (InvalidOperationException) { }
            Process.Dispose();
        }
    }

    /// <summary>Off camera: hides the tool panes so a workbench has the whole window; the undo shows them again.</summary>
    private static IDisposable GuideProfilingLayout(GuideStage stage)
    {
        var manager = (DockingManager)stage.Window.FindName("DockManager");
        var shown = manager.Layout.Descendents().OfType<LayoutAnchorable>().Where(item => item.IsVisible && !item.IsAutoHidden).ToList();
        // Hiding one anchorable hides the others of its pane with it, so each is checked again just before it is toggled.
        foreach (var item in shown) if (!item.IsAutoHidden) item.ToggleAutoHide();
        return new GuideUndo(() => { foreach (var item in shown) if (item.IsAutoHidden) item.ToggleAutoHide(); });
    }

    /// <summary>
    /// Opens a process list and picks the practice app. Opening the list refreshes it with every process on this computer, so the act
    /// waits for the refresh and leaves only the practice app in the list before the frame is kept.
    /// </summary>
    private static async Task GuidePickProcessAsync(GuideRecorder recorder, ComboBox box, ObservableCollection<ProfileProcess> processes, IAsyncRelayCommand refresh, int id,
        Action<ProfileProcess?> select, Action? after = null)
    {
        await recorder.Click(box, () =>
        {
            box.IsDropDownOpen = true;
            GuidePump(250);
            // The list refreshes itself as it opens; should it not have, it is refreshed here, as its Refresh button would.
            if (!refresh.IsRunning && !processes.Any(process => process.Id == id)) refresh.Execute(null);
            GuidePumpUntil(() => !refresh.IsRunning && processes.Any(process => process.Id == id), 60,
                () => $"the list to show process {id}: open {box.IsDropDownOpen}, enabled {box.IsEnabled}, refreshing {refresh.IsRunning}, listed {string.Join(", ", processes.Select(process => process.Id))}");
            GuideKeepOnly(processes, id);
            after?.Invoke();
            GuidePump(300);
        }, 0.8);
        var item = recorder.FindAll<ComboBoxItem>(item => ItemsControl.ItemsControlFromItemContainer(item) == box).Single();
        await recorder.Click(item, () => { select(processes.Single()); box.IsDropDownOpen = false; after?.Invoke(); GuidePump(400); }, 0.8);
    }

    /// <summary>
    /// Opens a process list and picks the practice app, for the performance profiler: listing what can be recorded takes long on this
    /// computer, so the list's own refresh is held back while it is open and the practice app is put in it as that refresh would.
    /// </summary>
    private static async Task GuidePickListedAsync(GuideRecorder recorder, ComboBox box, ObservableCollection<ProfileProcess> processes, GuideDesk desk, Action<ProfileProcess?> select)
    {
        var opened = WpfStudio.App.Behaviors.Interaction.GetOpenedCommand(box);
        WpfStudio.App.Behaviors.Interaction.SetOpenedCommand(box, null);
        try
        {
            await recorder.Click(box, () =>
            {
                processes.Clear();
                processes.Add(GuideProcessOf(desk));
                box.IsDropDownOpen = true;
                GuidePump(300);
            }, 0.8);
            var item = recorder.FindAll<ComboBoxItem>(item => ItemsControl.ItemsControlFromItemContainer(item) == box).Single();
            await recorder.Click(item, () => { select(processes.Single()); box.IsDropDownOpen = false; GuidePump(400); }, 0.8);
        }
        finally { WpfStudio.App.Behaviors.Interaction.SetOpenedCommand(box, opened); }
    }

    /// <summary>The practice app as a process list shows it.</summary>
    private static ProfileProcess GuideProcessOf(GuideDesk desk)
    {
        desk.Process.Refresh();
        return new(desk.Id, desk.Process.ProcessName, desk.Process.StartTime.ToUniversalTime().Ticks, desk.Process.WorkingSet64, ".NET");
    }

    private static void GuideKeepOnly(ObservableCollection<ProfileProcess> processes, int id)
    {
        foreach (var process in processes.Where(process => process.Id != id).ToList()) processes.Remove(process);
    }

    private static void GuidePumpUntil(Func<bool> condition, double seconds, Func<string> what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"Waited {seconds} s for {what()}.");
            GuidePump(50);
        }
    }

    private static IEnumerable<(string Name, string Text)> GuideDeskFiles(bool indexed) =>
    [
        ("OrderDesk.csproj", GuideDeskProject),
        ("Program.cs", GuideDeskProgram),
        ("Customers.cs", GuideDeskCustomers),
        ("Orders.cs", GuideDeskOrders),
        ("TaxTable.cs", indexed ? GuideDeskTaxTableIndexed : GuideDeskTaxTable),
        ("Reports.cs", GuideDeskReports),
        ("Invoices.cs", GuideDeskInvoices),
    ];

    private const string GuideDeskProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0-windows</TargetFramework>
            <UseWPF>true</UseWPF>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <AssemblyName>OrderDesk</AssemblyName>
            <RootNamespace>OrderDesk</RootNamespace>
          </PropertyGroup>
        </Project>

        """;

    private const string GuideDeskProgram = """
        using System.Windows.Threading;

        namespace OrderDesk;

        /// <summary>The practice app of the profiling guide. It has no window: each line it reads names something to do on its UI thread.</summary>
        public static class Program
        {
            [STAThread]
            public static void Main()
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var desk = new Desk(dispatcher);
                var reader = new Thread(() =>
                {
                    while (Console.ReadLine() is { } line)
                        dispatcher.InvokeAsync(() => { desk.Run(line.Trim()); Console.WriteLine("DONE"); });
                    dispatcher.InvokeShutdown();
                }) { IsBackground = true, Name = "Command reader" };
                reader.Start();
                Console.WriteLine("READY");
                Dispatcher.Run();
            }
        }

        /// <summary>What the app's screens do, one command at a time.</summary>
        public sealed class Desk(Dispatcher dispatcher)
        {
            private readonly OrderListViewModel _orders = new();
            private readonly ReportsViewModel _reports = new(dispatcher);
            private int _customers;

            /// <summary>The invoice the invoice command built last.</summary>
            public Invoice? LastInvoice { get; private set; }

            public void Run(string command)
            {
                var words = command.Split(' ');
                switch (words[0])
                {
                    case "open":
                        for (var i = 0; i < int.Parse(words[1]); i++) ShowCustomer(++_customers);
                        break;
                    case "totals":
                        _orders.RecalculateTotals();
                        break;
                    case "report":
                        _reports.LoadSalesReport();
                        break;
                    case "invoice":
                        LastInvoice = Invoices.Build(words[1], TaxTable.Region(42));
                        break;
                }
            }

            /// <summary>Opens a customer's page and closes it again, as someone looking through customers does.</summary>
            private static void ShowCustomer(int id)
            {
                var page = new CustomerPageViewModel(new Customer(id, $"Customer {id:D4}"));
                page.Load();
                page.Close();
            }
        }

        """;

    private const string GuideDeskCustomers = """
        namespace OrderDesk;

        public sealed record Customer(int Id, string Name);

        /// <summary>Raised when any order changes, for every screen that shows orders.</summary>
        public static class OrderEvents
        {
            public static event EventHandler<OrderRow>? OrderChanged;

            public static void Raise(OrderRow order) => OrderChanged?.Invoke(null, order);
        }

        /// <summary>A customer's page: their orders, kept up to date while the page is open.</summary>
        public sealed class CustomerPageViewModel
        {
            public CustomerPageViewModel(Customer customer)
            {
                Customer = customer;
                OrderEvents.OrderChanged += OnOrderChanged;
            }

            public Customer Customer { get; }
            public List<OrderRow> Orders { get; } = [];
            public bool IsOpen { get; private set; }

            public void Load()
            {
                for (var n = 0; n < 3000; n++) Orders.Add(OrderRow.Sample(1_000_000 + Customer.Id * 10_000 + n));
                IsOpen = true;
            }

            public void Close() => IsOpen = false;

            private void OnOrderChanged(object? sender, OrderRow order)
            {
                var index = Orders.FindIndex(row => row.Number == order.Number);
                if (index >= 0) Orders[index] = order;
            }
        }

        """;

    private const string GuideDeskOrders = """
        namespace OrderDesk;

        public sealed record OrderRow(string Number, string Region, decimal Amount)
        {
            public static OrderRow Sample(int n) => new($"SO-{n:D7}", TaxTable.Region(n % TaxTable.Regions), 10 + n % 500);
        }

        /// <summary>The order list: every open order, and their total with tax.</summary>
        public sealed class OrderListViewModel
        {
            private readonly List<OrderRow> _rows = [.. Enumerable.Range(1, 60_000).Select(OrderRow.Sample)];

            public decimal Total { get; private set; }

            /// <summary>Adds up every order with its tax. It runs on the UI thread whenever an order changes.</summary>
            public void RecalculateTotals()
            {
                var total = 0m;
                foreach (var row in _rows) total += row.Amount * (1 + TaxTable.FindRate(row.Region));
                Total = total;
            }
        }

        """;

    private const string GuideDeskTaxTable = """
        namespace OrderDesk;

        /// <summary>Tax rates by region.</summary>
        public static class TaxTable
        {
            public const int Regions = 3000;
            private static readonly string[] Names = [.. Enumerable.Range(0, Regions).Select(i => $"Region {i:D4}")];
            private static readonly List<TaxRate> Rates = [.. Names.Select((name, i) => new TaxRate(name, 0.05m + i % 20 / 1000m))];

            public static string Region(int index) => Names[index];

            public static decimal FindRate(string region)
            {
                foreach (var rate in Rates)
                    if (rate.Region == region) return rate.Rate;
                return 0;
            }
        }

        public sealed record TaxRate(string Region, decimal Rate);

        """;

    private const string GuideDeskTaxTableIndexed = """
        namespace OrderDesk;

        /// <summary>Tax rates by region.</summary>
        public static class TaxTable
        {
            public const int Regions = 3000;
            private static readonly string[] Names = [.. Enumerable.Range(0, Regions).Select(i => $"Region {i:D4}")];
            private static readonly List<TaxRate> Rates = [.. Names.Select((name, i) => new TaxRate(name, 0.05m + i % 20 / 1000m))];
            private static readonly Dictionary<string, decimal> ByRegion = Rates.ToDictionary(rate => rate.Region, rate => rate.Rate);

            public static string Region(int index) => Names[index];

            public static decimal FindRate(string region) => ByRegion.GetValueOrDefault(region);
        }

        public sealed record TaxRate(string Region, decimal Rate);

        """;

    private const string GuideDeskReports = """
        using System.Windows.Threading;

        namespace OrderDesk;

        /// <summary>The reports screen.</summary>
        public sealed class ReportsViewModel(Dispatcher dispatcher)
        {
            public string Status { get; private set; } = "";
            public int SalesTotal { get; private set; }

            /// <summary>Loads the sales report when the screen opens.</summary>
            public void LoadSalesReport()
            {
                var query = Task.Run(QuerySales);
                query.Wait();
                SalesTotal = query.Result;
            }

            private int QuerySales()
            {
                Thread.Sleep(100);
                dispatcher.Invoke(() => Status = "Sales loaded");
                return 42;
            }
        }

        """;
}
