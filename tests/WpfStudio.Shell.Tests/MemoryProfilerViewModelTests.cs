using WpfStudio.App.Features.Profiling;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Shell.Tests;

public sealed class MemoryProfilerViewModelTests
{
    [Fact]
    public async Task CopyingReportsOnlyWhatReachedTheClipboard()
    {
        var clipboard = new FakeDesktop();
        await using var model = new MemoryProfilerViewModel(new Profiler(), new Files(), clipboard, new ProcessMemorySampler());
        model.CopyTextCommand.Execute("0x1000");
        Assert.Equal(["0x1000"], clipboard.Copied);
        Assert.Equal("Copied 0x1000.", model.Status);
        clipboard.ClipboardBusy = true;
        model.CopyTextCommand.Execute("0x2000");
        Assert.Equal(["0x1000"], clipboard.Copied);
        Assert.Equal("Copied 0x1000.", model.Status);
    }

    [Fact]
    public async Task CaptureLoadsObjectGraphAndEstimateWithBaselineIncludingDisappearedTypes()
    {
        var first = new Session(Summary([Type("Page", 2, 20), Type("Removed", 3, 60)]));
        var second = new Session(Summary([Type("Page", 4, 40)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(first);
        profiler.Sessions.Enqueue(second);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.True(model.HasCapture);
        Assert.False(model.IsBusy);
        Assert.NotNull(model.Browser.Details);
        Assert.NotNull(model.Graph);
        model.SetBaselineCommand.Execute(null);
        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.True(first.Disposed);
        var grown = Assert.Single(model.Types, t => t.Key == "Page");
        Assert.Equal(20, grown.BytesDelta);
        Assert.Equal("+2", grown.CountGrowth);
        var removed = Assert.Single(model.Types, t => t.Key == "Removed");
        Assert.Equal(-60, removed.BytesDelta);
        Assert.Equal(0, removed.Count);
        model.Browser.SelectedReference = second.Reference;
        await model.Browser.EstimateReferenceCommand.ExecuteAsync(null);
        Assert.Equal(second.Reference.Id, second.LastRelease!.ReferenceId);
        Assert.Equal(MemoryProfilerViewModel.KeepsAliveTab, model.Browser.InspectorTab);
        Assert.NotNull(model.Browser.ReleaseEstimate);
        await model.Browser.EstimateObjectCommand.ExecuteAsync(null);
        Assert.Null(second.LastRelease.ReferenceId);
        model.ClearBaselineCommand.Execute(null);
        Assert.False(model.HasBaseline);
        Assert.DoesNotContain(model.Types, t => t.Key == "Removed");
        await model.CloseCaptureCommand.ExecuteAsync(null);
        Assert.True(second.Disposed);
        Assert.False(model.HasCapture);
        Assert.Null(model.Graph);
    }

    [Fact]
    public async Task CancellationAndFailurePreservePreviousCaptureAndBaseline()
    {
        var first = new Session(Summary([Type("Page", 1, 10)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(first);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        model.SetBaselineCommand.Execute(null);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        profiler.Open = async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        };
        var opening = model.OpenDumpCommand.ExecuteAsync(null);
        await started.Task;
        Assert.True(model.IsBusy);
        Assert.False(model.CaptureCommand.CanExecute(null));
        model.OpenDumpCancelCommand.Execute(null);
        await opening;
        Assert.Same(first.Summary, model.Summary);
        Assert.True(model.HasBaseline);
        Assert.False(first.Disposed);
        Assert.False(model.IsBusy);
        Assert.Contains("cancelled", model.Status);
        profiler.Open = _ => Task.FromException<IMemorySession>(new InvalidDataException("Full heap data missing"));
        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.Same(first.Summary, model.Summary);
        Assert.Contains("Full heap data missing", model.Status);
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task OlderInspectionCannotOverwriteNewerObjectSelection()
    {
        var session = new Session(Summary([Type("Page", 2, 20)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(session);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        var pending = new TaskCompletionSource<MemoryObjectDetails>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Inspection = id => id == 1 ? pending.Task : Task.FromResult(session.Detail(id));
        var older = model.Browser.InspectObjectCommand.ExecuteAsync(1);
        await model.Browser.OpenReferenceTargetCommand.ExecuteAsync(session.Reference with { ToId = 2 });
        Assert.Equal(2, model.Browser.Details!.Object.Id);
        pending.SetResult(session.Detail(1));
        await older;
        Assert.Equal(2, model.Browser.Details.Object.Id);
        Assert.False(model.Browser.IsInspecting);
    }

    [Fact]
    public async Task EmptySearchClearsPreviousInspectionAndCleanupEstimate()
    {
        var session = new Session(Summary([Type("Page", 1, 10)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(session);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        model.Browser.SelectedIncomingReference = session.Reference;
        await model.Browser.EstimateObjectCommand.ExecuteAsync(null);
        Assert.NotNull(model.Browser.ReleaseEstimate);
        session.Query = _ => Task.FromResult(new MemoryObjectPage(0, []));
        model.ObjectFilter = "absent type";
        Assert.Empty(model.Objects);
        Assert.Null(model.SelectedObject);
        Assert.Null(model.Browser.Details);
        Assert.Null(model.Graph);
        Assert.Null(model.Browser.ReleaseEstimate);
        Assert.Null(model.Browser.SelectedReference);
        Assert.Null(model.Browser.SelectedIncomingReference);
        Assert.False(model.Browser.EstimateObjectCommand.CanExecute(null));
        Assert.False(model.Browser.EstimateReferenceCommand.CanExecute(null));
    }

    [Fact]
    public async Task ProcessSelectionCarriesIdentityAndUserAnalysisLimitsToCapture()
    {
        var session = new Session(Summary([Type("Page", 1, 10)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(session);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.RefreshProcessesCommand.ExecuteAsync(null);
        model.LimitAnalysis = true;
        model.MaxObjects = 250_000;
        model.MaxReferences = 2_000_000;
        model.RuntimeIndex = 1;
        model.DacPath = "C:\\runtime\\mscordacwks.dll";
        await model.CaptureCommand.ExecuteAsync(null);
        Assert.Equal(125, profiler.LastCapture!.ProcessId);
        Assert.Equal(55, profiler.LastCapture.ProcessStartTimeUtcTicks);
        Assert.Equal(250_000, profiler.LastCapture.MaxObjects);
        Assert.Equal(2_000_000, profiler.LastCapture.MaxReferences);
        Assert.Equal(1, profiler.LastCapture.RuntimeIndex);
        Assert.Equal(model.DacPath, profiler.LastCapture.DacPath);
    }

    [Fact]
    public async Task CaptureReadsTheWholeHeapUnlessTheUserLimitsIt()
    {
        var session = new Session(Summary([Type("Page", 1, 10)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(session);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.RefreshProcessesCommand.ExecuteAsync(null);
        Assert.False(model.LimitAnalysis);
        await model.CaptureCommand.ExecuteAsync(null);
        Assert.Equal(0, profiler.LastCapture!.MaxObjects);
        Assert.Equal(0, profiler.LastCapture.MaxReferences);
    }

    [Fact]
    public async Task BrowserHistoryWalksBackAndForwardAndFieldsLoadLazily()
    {
        var session = new Session(Summary([Type("Page", 1, 10)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(session);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.Equal(0, model.Browser.Details!.Object.Id);
        Assert.Equal(2, model.Browser.FieldNodes.Count);
        var owner = model.Browser.FieldNodes[1];
        Assert.True(owner.IsReference);
        Assert.Single(owner.Children);
        Assert.True(owner.Children[0].IsPlaceholder);
        owner.IsExpanded = true;
        while (owner.IsLoading) await Task.Delay(5);
        Assert.Equal(new[] { "Name", "Owner" }, owner.Children.Select(c => c.Name));
        await model.Browser.OpenNodeCommand.ExecuteAsync(owner);
        Assert.Equal(1, model.Browser.Details!.Object.Id);
        await model.Browser.InspectObjectCommand.ExecuteAsync(5);
        Assert.True(model.Browser.CanGoBack);
        Assert.False(model.Browser.CanGoForward);
        Assert.Equal(new[] { 0, 1, 5 }, model.Browser.Trail.Select(t => t.Id));
        await model.Browser.BackCommand.ExecuteAsync(null);
        Assert.Equal(1, model.Browser.Details!.Object.Id);
        Assert.True(model.Browser.CanGoForward);
        await model.Browser.BackCommand.ExecuteAsync(null);
        Assert.Equal(0, model.Browser.Details!.Object.Id);
        Assert.False(model.Browser.CanGoBack);
        await model.Browser.ForwardCommand.ExecuteAsync(null);
        Assert.Equal(1, model.Browser.Details!.Object.Id);
        await model.Browser.InspectObjectCommand.ExecuteAsync(9);
        Assert.False(model.Browser.CanGoForward);
        Assert.NotNull(model.Browser.RetainedComposition);
        Assert.Single(model.Browser.RetainedTypes);
    }

    [Fact]
    public async Task OverviewFlowAndGraphExpansionFollowTheCapture()
    {
        var insight = new MemoryInsight("closed-windows", "Leak", "High", "A closed window is still in memory", "summary", "guidance", 1, 4000,
            [new("MainWindow", "0x1", 1, 4000, "Page", 3)]);
        var first = new Session(Summary([Type("Page", 2, 20)]) with { Insights = [insight], Generations = [new("Generation2", 2, 20)] });
        var second = new Session(Summary([Type("Page", 6, 60)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(first);
        profiler.Sessions.Enqueue(second);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.Equal(5, model.Kpis.Count);
        Assert.Single(model.GenerationSegments);
        Assert.Equal("closed-windows", Assert.Single(model.Findings).Insight.Id);
        Assert.NotEmpty(model.CompositionItems);
        while (model.Flow is null) await Task.Delay(5);
        Assert.Equal("Page", first.FlowRequests[^1].TypeKey);
        Assert.Contains("FinalizerQueue", first.FlowRequests[^1].HiddenRootKinds!);
        model.OpenFindingItemCommand.Execute(model.Findings[0].Items[0]);
        while (model.Browser.Details?.Object.Id != 3) await Task.Delay(5);
        await model.ExpandGraphCommand.ExecuteAsync(new GraphExpandRequest(3, true));
        Assert.Contains(model.Graph!.Nodes, n => n.Object.Id == 103);
        Assert.Single(model.Graph.Nodes, n => n.IsFocus);
        model.SetBaselineCommand.Execute(null);
        await model.OpenDumpCommand.ExecuteAsync(null);
        var growth = Assert.Single(model.Findings, f => f.Insight.Id == "baseline-growth");
        Assert.Equal(40, growth.Insight.Bytes);
        Assert.Single(model.GrowthRows);
        model.OpenGrowthCommand.Execute(model.GrowthRows[0]);
        Assert.Equal(MemoryProfilerViewModel.TypesView, model.SelectedView);
        Assert.Equal("Page", model.SelectedType!.Key);
        model.ShowFinalizerRoots = true;
        while (second.FlowRequests.Count == 0 || second.FlowRequests[^1].HiddenRootKinds is not null) await Task.Delay(5);
    }

    [Fact]
    public async Task SnapshotHistoryComparesWithThePreviousCaptureAndFlagsSteadyGrowth()
    {
        var profiler = new Profiler();
        foreach (var count in new[] { 2, 4, 7 }) profiler.Sessions.Enqueue(new Session(Summary([Type("Page", count, count * 10L), Type("Stable", 5, 50)])));
        profiler.Sessions.Enqueue(new Session(Summary([Type("Page", 9, 90), Type("Fresh", 1, 8)])));
        var files = new Files();
        await using var model = new MemoryProfilerViewModel(profiler, files, new FakeDesktop(), new Sampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.Single(model.Snapshots);
        Assert.False(model.HasComparison);
        Assert.False(model.HasBaseline);
        Assert.True(model.LeakSteps[1].IsNext);
        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.Same(model.Snapshots[0], model.BaselineSnapshot);
        Assert.True(model.HasComparison);
        Assert.Equal(20, Assert.Single(model.ComparisonRows).BytesDelta);
        await model.OpenDumpCommand.ExecuteAsync(null);
        // The newest snapshot is compared with the previous one and Page grew in all three.
        Assert.Same(model.Snapshots[1], model.BaselineSnapshot);
        var page = Assert.Single(model.ComparisonRows);
        Assert.True(page.GrowsEveryTime);
        Assert.Equal("Grows every time", page.Badge);
        Assert.Equal([20d, 40, 70], page.Trend);
        var steady = model.Findings[0];
        Assert.Equal("steady-growth", steady.Insight.Id);
        Assert.Equal("High", steady.Severity);
        Assert.Equal("Danger", model.ComparisonTiles.Single(t => t.Label == "Steady growth").Tone);
        Assert.Equal(3, model.TimelineMarkers.Count);
        Assert.True(model.Snapshots[2].IsCurrent);
        Assert.True(model.Snapshots[1].IsBaseline);
        Assert.True(model.Snapshots[2].IsGrowth);

        // A baseline picked by the user sticks for later captures.
        model.CompareWithCommand.Execute(model.Snapshots[0]);
        Assert.Same(model.Snapshots[0], model.BaselineSnapshot);
        // The baseline pill follows each new capture even though the pinned baseline itself does not change.
        var pillChanges = 0;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MemoryProfilerViewModel.BaselineDescription))
            {
                pillChanges++;
            }
        };
        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.Same(model.Snapshots[0], model.BaselineSnapshot);
        Assert.NotEqual(0, pillChanges);
        Assert.StartsWith("vs ", model.BaselineDescription, StringComparison.Ordinal);
        Assert.Contains(model.ComparisonRows, r => r.Key == "Fresh" && r.IsNew);
        Assert.Contains(model.ComparisonRows, r => r.Key == "Stable" && r.IsGone);
        model.ComparisonFilter = "New";
        Assert.Equal("Fresh", Assert.Single(model.ComparisonRows).Key);
        model.RemoveSnapshotCommand.Execute(model.Snapshots[0]);
        Assert.Null(model.BaselineSnapshot);
        Assert.Equal(3, model.Snapshots.Count);

        var report = Path.Combine(Path.GetTempPath(), $"memory-report-{Guid.NewGuid():N}.html");
        try
        {
            files.SavePath = report;
            await model.ExportReportCommand.ExecuteAsync(null);
            var html = await File.ReadAllTextAsync(report);
            Assert.Contains("Memory report", html);
            Assert.Contains("Managed heap across snapshots", html);
        }
        finally
        {
            File.Delete(report);
        }
    }

    [Fact]
    public async Task GroupsSunburstAndLiveMemoryFollowTheSelection()
    {
        var session = new Session(Summary([Type("Page", 3, 30)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(session);
        var sampler = new Sampler();
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), sampler);
        await model.OpenDumpCommand.ExecuteAsync(null);
        model.InstanceGrouping = "Retention";
        while (model.GroupRows.Count == 0) await Task.Delay(5);
        Assert.Equal(("Page", "Retention"), (session.GroupRequests[^1].TypeKey, session.GroupRequests[^1].By));
        Assert.Contains("FinalizerQueue", session.GroupRequests[^1].HiddenRootKinds!);
        Assert.Equal(["List<Page> · _items"], model.GroupRows[0].Steps);
        Assert.True(model.GroupRows[0].IsRoot);
        Assert.True(model.GroupRows[1].IsCollectible);
        model.InspectGroupCommand.Execute(model.GroupRows[0]);
        while (model.Browser.Details?.Object.Id != 0) await Task.Delay(5);
        model.InstanceGrouping = "None";
        Assert.Empty(model.GroupRows);

        while (model.Retention.DominatorRoots.Count == 0) await Task.Delay(5);
        model.Retention.RetentionChart = "Sunburst";
        while (model.Retention.Sunburst is null) await Task.Delay(5);
        Assert.Null(session.TreeRequests[^1].ParentId);
        await model.Retention.OpenSunburstNodeCommand.ExecuteAsync(model.Retention.Sunburst.Root.Children);
        Assert.Equal("o0", model.Retention.RetentionFocus!.Key);
        while (session.TreeRequests.Count < 2) await Task.Delay(5);
        Assert.Equal(0, session.TreeRequests[^1].ParentId);
        await model.Retention.RetentionUpCommand.ExecuteAsync(null);
        Assert.Null(model.Retention.RetentionFocus);

        await model.RefreshProcessesCommand.ExecuteAsync(null);
        Assert.NotNull(model.SelectedProcess);
        model.Timeline.SampleMemory();
        sampler.PrivateBytes = 200 << 20;
        model.Timeline.SampleMemory();
        Assert.Equal(2, model.Timeline.LiveSamples.Count);
        Assert.True(model.Timeline.HasLiveSamples);
        Assert.Contains("200.00 MiB", model.Timeline.LiveMemoryText);
    }

    [Fact]
    public async Task TheTimelineSamplesOnlyWhileWatchedAndStartsOverForAnotherProcess()
    {
        var sampler = new Sampler();
        await using var model = new MemoryProfilerViewModel(new Profiler(), new Files(), new FakeDesktop(), sampler);
        var timeline = model.Timeline;
        // This counts the one sample each start takes. A periodic one, a second later, would race the counts on a busy runner.
        timeline.SampleInterval = TimeSpan.FromHours(1);
        timeline.IsMonitorActive = true;
        Assert.Empty(timeline.LiveSamples);
        Assert.Equal("Managed heap across snapshots", timeline.Title);

        await model.RefreshProcessesCommand.ExecuteAsync(null);
        var process = model.SelectedProcess!;
        // The monitor takes its initial sample off the UI thread as it starts.
        await WaitUntilAsync(() => timeline.LiveSamples.Count >= 1);
        Assert.Single(timeline.LiveSamples);
        Assert.Equal($"Process memory · {process.Name} (PID {process.Id})", timeline.Title);
        Assert.Empty(model.TimelineMarkers);

        timeline.IsMonitorActive = false;
        timeline.IsMonitorActive = true;
        await WaitUntilAsync(() => timeline.LiveSamples.Count >= 2);
        Assert.Equal(2, timeline.LiveSamples.Count);
        timeline.MonitorMemory = false;
        timeline.MonitorMemory = true;
        await WaitUntilAsync(() => timeline.LiveSamples.Count >= 3);
        Assert.Equal(3, timeline.LiveSamples.Count);

        static async Task WaitUntilAsync(Func<bool> condition)
        {
            var deadline = Environment.TickCount64 + 5000;
            while (!condition() && Environment.TickCount64 < deadline)
                await Task.Delay(15);
        }

        timeline.IsMonitorActive = false;
        model.SelectedProcess = process with { Id = process.Id + 1 };
        Assert.Empty(timeline.LiveSamples);
        Assert.False(timeline.HasLiveSamples);
        Assert.Equal("", timeline.LiveMemoryText);
        Assert.Equal("Managed heap across snapshots", timeline.Title);

        sampler.Exited = true;
        timeline.SampleMemory();
        Assert.Empty(timeline.LiveSamples);
        Assert.Equal("Process has exited", timeline.LiveMemoryText);

        timeline.Window = "1 hour";
        Assert.Equal(3600, timeline.WindowSeconds);
        timeline.SetWindowCommand.Execute("no such window");
        Assert.Equal("1 hour", timeline.Window);
    }

    [Fact]
    public async Task GroupingTypesAssignsEachRowItsGroupAndNamesTheGroupingProperty()
    {
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(new Session(Summary([Type("Small", 1, 10), Type("Large", 1, 90)])));
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.Equal(MemoryTypeGrouping.None, model.TypeGrouping);
        Assert.Null(model.TypeGroupProperty);
        Assert.Equal(["No grouping", "Namespace", "Assembly"], model.TypeGroupings.Select(option => option.Label));
        Assert.All(model.Types, row => Assert.Equal("", row.Group));

        var notified = new List<string?>();
        model.PropertyChanged += (_, args) => notified.Add(args.PropertyName);
        model.TypeGrouping = MemoryTypeGrouping.Assembly;

        Assert.Contains(nameof(MemoryProfilerViewModel.TypeGroupProperty), notified);
        Assert.Equal(nameof(MemoryTypeRow.Group), model.TypeGroupProperty);
        Assert.All(model.Types, row => Assert.Equal(row.Module, row.Group));

        model.TypeGrouping = MemoryTypeGrouping.None;
        Assert.Null(model.TypeGroupProperty);
        Assert.All(model.Types, row => Assert.Equal("", row.Group));
    }

    [Fact]
    public async Task AComparisonRowOpensItsTypeUnlessTheTypeIsGoneOrACaptureIsLoading()
    {
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(new Session(Summary([Type("Page", 1, 10)])));
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        static ComparisonRow Row(string key, bool gone) => new(key, key, "app", 0, 1, 0, 10, !gone, gone, false, []);
        Assert.False(model.OpenComparisonRowCommand.CanExecute(null));
        Assert.False(model.OpenComparisonRowCommand.CanExecute(Row("Page", gone: true)));
        Assert.True(model.OpenComparisonRowCommand.CanExecute(Row("Page", gone: false)));

        model.OpenComparisonRowCommand.Execute(Row("Page", gone: false));
        Assert.Equal(MemoryProfilerViewModel.TypesView, model.SelectedView);
        Assert.Equal("Page", model.SelectedType?.Key);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        profiler.Open = async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        };
        var opening = model.OpenDumpCommand.ExecuteAsync(null);
        await started.Task;
        Assert.False(model.OpenComparisonRowCommand.CanExecute(Row("Page", gone: false)));
        model.OpenDumpCancelCommand.Execute(null);
        await opening;
    }

    [Fact]
    public async Task OpeningATypeIsUnavailableWhileACaptureLoads()
    {
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(new Session(Summary([Type("Page", 1, 10)])));
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        Assert.True(model.OpenTypeCommand.CanExecute("Page"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        profiler.Open = async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        };
        var opening = model.OpenDumpCommand.ExecuteAsync(null);
        await started.Task;
        Assert.False(model.OpenTypeCommand.CanExecute("Page"));
        model.OpenDumpCancelCommand.Execute(null);
        await opening;
        Assert.True(model.OpenTypeCommand.CanExecute("Page"));
    }

    [Fact]
    public async Task FailedGraphLeavesTheObjectItsFieldsAndWhatItRetains()
    {
        var session = new Session(Summary([Type("Page", 1, 10)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(session);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        session.GraphLoad = _ => Task.FromException<MemoryGraph>(new InvalidOperationException("graph unavailable"));
        await model.Browser.InspectObjectCommand.ExecuteAsync(7);
        Assert.Equal(7, model.Browser.Details!.Object.Id);
        Assert.Null(model.Graph);
        Assert.Equal(2, model.Browser.FieldNodes.Count);
        Assert.NotNull(model.Browser.RetainedComposition);
        Assert.Contains("graph unavailable", model.Status);
        Assert.False(model.Browser.IsInspecting);
    }

    [Fact]
    public async Task FailedDetailsLeaveTheGraphAndStillObserveTheOtherParts()
    {
        var session = new Session(Summary([Type("Page", 1, 10)]));
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(session);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.OpenDumpCommand.ExecuteAsync(null);
        session.Inspection = _ => Task.FromException<MemoryObjectDetails>(new InvalidOperationException("details unavailable"));
        session.ChildrenLoad = _ => Task.FromException<MemoryObjectChildren>(new InvalidOperationException("fields unavailable"));
        await model.Browser.InspectObjectCommand.ExecuteAsync(7);
        Assert.Null(model.Browser.Details);
        Assert.Equal(7, model.Graph!.Nodes.Single().Object.Id);
        Assert.Contains("details unavailable", model.Status);
        Assert.Contains("fields unavailable", model.Browser.ObjectPreview);
        Assert.NotNull(model.Browser.RetainedComposition);
    }

    [Fact]
    public async Task CancelStopsTheFirstViewsOfANewCaptureAndASecondLoadWaitsForThem()
    {
        var summary = Summary([Type("Page", 1, 10)]) with { TopRetainers = [new(5, "0x5", "Page", "Page", "fixture", 10, 10, true, "Generation2", false)] };
        var session = new Session(summary);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.CancellableInspection = async (id, token) =>
        {
            if (id == 5) entered.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        };
        var profiler = new Profiler();
        profiler.Sessions.Enqueue(session);
        await using var model = new MemoryProfilerViewModel(profiler, new Files(), new FakeDesktop(), new ProcessMemorySampler());
        await model.RefreshProcessesCommand.ExecuteAsync(null);
        Assert.True(model.CaptureCommand.CanExecute(null));
        var opening = model.OpenDumpCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(model.IsBusy);
        Assert.True(model.HasCapture);
        Assert.False(model.CaptureCommand.CanExecute(null));
        model.OpenDumpCancelCommand.Execute(null);
        await opening.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Same(summary, model.Summary);
        Assert.False(session.Disposed);
        Assert.Null(model.Browser.Details);
        Assert.False(model.Browser.IsInspecting);
        Assert.Contains("cancelled", model.Status);
        Assert.True(model.CaptureCommand.CanExecute(null));
    }

    [Fact]
    public void MergedGraphsKeepOneFocusAndOnlyConnectedReferences()
    {
        MemoryObjectInfo Obj(int id) => new(id, "0x1", "T", "T", "m", 1, 1, true, "Generation2", false);
        var current = new MemoryGraph([new(Obj(1), 0, true, false)], [], false, "");
        var more = new MemoryGraph([new(Obj(1), 0, true, false), new(Obj(2), -1, false, true)],
            [new(10, 2, 1, "a", "b", "f", "Strong", false, false), new(11, 3, 1, "x", "b", "g", "Strong", false, false)], true, "");
        var merged = MemoryProfilerViewModel.Merge(current, more);
        Assert.Equal(2, merged.Nodes.Count);
        Assert.Single(merged.Nodes, n => n.IsFocus);
        Assert.Equal(10, Assert.Single(merged.References).Id);
        Assert.True(merged.IsTruncated);
    }

    private static MemoryTypeSummary Type(string key, int count, long bytes) => new(key, key, "fixture", count, bytes, count, bytes);

    private static HeapSummary Summary(IReadOnlyList<MemoryTypeSummary> types) => new("fixture.dmp", ".NET 10", "X64", DateTimeOffset.UtcNow,
        types.Sum(t => t.Count), types.Sum(t => t.Bytes), types.Sum(t => t.Bytes), 0, 0, 1, 1, true, [], types);

    private sealed class Sampler : IProcessMemorySampler
    {
        public long PrivateBytes { get; set; } = 100 << 20;
        public bool Exited { get; set; }
        public ProcessMemorySample? Sample(int processId, long startTimeUtcTicks) => Exited ? null : new(DateTimeOffset.Now, PrivateBytes, PrivateBytes / 2);
    }

    private sealed class Profiler : IMemoryProfiler
    {
        public Queue<IMemorySession> Sessions { get; } = [];
        public Func<CancellationToken, Task<IMemorySession>>? Open { get; set; }
        public HeapCaptureRequest? LastCapture { get; private set; }

        public Task<IMemorySession> OpenAsync(HeapCaptureRequest request, CancellationToken cancellationToken = default)
        {
            LastCapture = request;
            return Open?.Invoke(cancellationToken) ?? Task.FromResult(Sessions.Dequeue());
        }

        public Task<IReadOnlyList<ProfileProcess>> GetProcessesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ProfileProcess>>([new(125, "fixture", 55, 100, ".NET")]);
    }

    private sealed class Session(HeapSummary summary) : IMemorySession
    {
        public HeapSummary Summary => summary;
        public bool Disposed { get; private set; }
        public MemoryReleaseRequest? LastRelease { get; private set; }
        public Func<int, Task<MemoryObjectDetails>>? Inspection { get; set; }
        public Func<int, CancellationToken, Task<MemoryObjectDetails>>? CancellableInspection { get; set; }
        public Func<MemoryGraphRequest, Task<MemoryGraph>>? GraphLoad { get; set; }
        public Func<MemoryChildrenRequest, Task<MemoryObjectChildren>>? ChildrenLoad { get; set; }
        public Func<MemoryObjectQuery, Task<MemoryObjectPage>>? Query { get; set; }
        public MemoryReferenceInfo Reference { get; } = new(3, 1, 0, "owner", "page", "field", "Strong", false, false);
        public MemoryObjectDetails Detail(int id) => new(Object(id), "value", [], [Reference], [], [], [], [], 1, 0, false, false);
        public MemoryObjectInfo Object(int id) => new(id, "0x123", "Page", "Page", "fixture", 10, 10, true, "Generation2", false);
        public Task<MemoryObjectPage> GetObjectsAsync(MemoryObjectQuery query, CancellationToken cancellationToken = default) => Query?.Invoke(query) ?? Task.FromResult(new MemoryObjectPage(1, [Object(0)]));
        public Task<MemoryObjectDetails> InspectAsync(int objectId, CancellationToken cancellationToken = default) => CancellableInspection?.Invoke(objectId, cancellationToken) ?? Inspection?.Invoke(objectId) ?? Task.FromResult(Detail(objectId));
        public Task<MemoryGraph> GetGraphAsync(MemoryGraphRequest request, CancellationToken cancellationToken = default) => GraphLoad?.Invoke(request) ?? Task.FromResult(new MemoryGraph([new(Object(request.ObjectId), 0, true, true)], [], false, "fixture"));

        public Task<MemoryReleaseEstimate> EstimateReleaseAsync(MemoryReleaseRequest request, CancellationToken cancellationToken = default)
        {
            LastRelease = request;
            return Task.FromResult(new MemoryReleaseEstimate(10, 1, true, false, "model", [], [0], null));
        }

        public List<MemoryNeighborRequest> NeighborRequests { get; } = [];

        public Task<MemoryGraph> GetNeighborsAsync(MemoryNeighborRequest request, CancellationToken cancellationToken = default)
        {
            NeighborRequests.Add(request);
            var owner = Object(request.ObjectId + 100);
            return Task.FromResult(new MemoryGraph([new(Object(request.ObjectId), 0, false, false), new(owner, -1, false, false)],
                [new(500 + request.ObjectId, owner.Id, request.ObjectId, "owner", "page", "_page", "Strong reference", false, false)], false, "1 owner"));
        }

        public Task<MemoryDominatorPage> GetDominatorsAsync(MemoryDominatorQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MemoryDominatorPage(query.ParentId, query.TypeKey, 1, 10,
                [new MemoryDominatorNode("Page", "Page", 1, 10, 10, query.ParentId is null ? 1 : 0, Object(query.ParentId is null ? 0 : 7))], 0, 0));

        public Task<MemoryRetainedComposition> GetRetainedAsync(int objectId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MemoryRetainedComposition(objectId, 10, 1, [new("Page", 1, 10, "Page")], false));

        public List<MemoryFlowRequest> FlowRequests { get; } = [];

        public Task<MemoryRetentionFlow> GetRetentionFlowAsync(MemoryFlowRequest request, CancellationToken cancellationToken = default)
        {
            FlowRequests.Add(request);
            return Task.FromResult(new MemoryRetentionFlow("flow", [new(0, 0, "Page", "Page", "Target", 1, 10, "Page", 0), new(1, 1, "Cache.Pages", "Static Cache.Pages", "Static", 1, 10)],
                [new(1, 0, "", 1, 10)], 1, 1, 0, false));
        }

        public Task<MemoryObjectChildren> GetChildrenAsync(MemoryChildrenRequest request, CancellationToken cancellationToken = default) =>
            ChildrenLoad?.Invoke(request) ?? Task.FromResult(new MemoryObjectChildren(request.ObjectId, "Object", "{Page}", 2, request.Skip,
                [new("Name", "System.String", "\"page\"", "Field"), new("Owner", "Owner", "{Owner}", "Field", request.ObjectId + 1, 20, 10, HasChildren: true)]));

        public List<MemoryGroupRequest> GroupRequests { get; } = [];

        public Task<MemoryInstanceGroups> GetInstanceGroupsAsync(MemoryGroupRequest request, CancellationToken cancellationToken = default)
        {
            GroupRequests.Add(request);
            return Task.FromResult(new MemoryInstanceGroups(request.TypeKey, request.By, 3, 3,
                [new("Static|Cache.Pages", "Cache.Pages", "Static App.Cache.Pages", "Static", 2, 20, 20, ["Cache.Pages", "List<Page> · _items"], [Object(0), Object(1)]),
                 new("unrooted", "No GC root", "", "Unrooted", 1, 10, 10, [], [Object(2)])], 0, 0, false, "2 distinct retention paths across 3 instances"));
        }

        public List<MemoryDominatorTreeRequest> TreeRequests { get; } = [];

        public Task<MemorySunburst> GetDominatorTreeAsync(MemoryDominatorTreeRequest request, CancellationToken cancellationToken = default)
        {
            TreeRequests.Add(request);
            var leaf = new MemorySunburstNode("o7", "Page", "Page", "Page", 1, 5, 7, []);
            var top = new MemorySunburstNode("o0", "Page", "Page", "Page", 1, 10, 0, [leaf]);
            return Task.FromResult(new MemorySunburst(new("heap", "", "Heap", "", 1, 10, null, [top]), 10, false));
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Files : IFileDialogService
    {
        public Task<string?> OpenFileAsync(string title, string filter, string? initialDirectory = null) => Task.FromResult<string?>("fixture.dmp");
        public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null) => Task.FromResult<string?>(null);
        public string? SavePath { get; set; }
        public Task<string?> SaveFileAsync(string title, string filter, string? suggestedFileName = null) => Task.FromResult(SavePath);
    }
}
