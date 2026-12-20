using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Performance;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Core;

namespace WpfStudio.Shell.Tests;

public sealed class PerformanceProfilerViewModelTests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("WpfStudio-Performance-").FullName;
    private readonly FakeTraceProfiler _profiler = new();
    private readonly FakeDesktop _desktop = new();
    private readonly Files _files = new();

    public void Dispose() => Directory.Delete(_data, true);

    private PerformanceProfilerViewModel Model() =>
        new(_profiler, _files, _desktop, new InlineDispatcher(), new WeakReferenceMessenger(), Options.Create(new StudioPaths { DataDirectory = _data }));

    [Fact]
    public async Task TheProviderChecklistEditsTheTypedTextAndFollowsIt()
    {
        await using var model = Model();
        var http = model.ProviderChoices.Single(row => row.Name == "System.Net.Http");
        var logging = model.ProviderChoices.Single(row => row.Name == "Microsoft-Extensions-Logging");
        Assert.All(model.ProviderChoices, row => Assert.False(row.IsChecked));

        model.ExtraProviders = "MyCompany-Orders:0xF:5";
        logging.IsChecked = true;
        Assert.Equal("MyCompany-Orders:0xF:5, Microsoft-Extensions-Logging:0x4:4", model.ExtraProviders);
        logging.Level = 2;
        Assert.Equal("MyCompany-Orders:0xF:5, Microsoft-Extensions-Logging:0x4:2", model.ExtraProviders);

        model.ExtraProviders = "system.net.http:0x1:3 MyCompany-Orders";
        Assert.True(http.IsChecked);
        Assert.Equal(3, http.Level);
        Assert.False(logging.IsChecked);
        Assert.Equal(4, logging.Level);
        http.Level = 5;
        Assert.Equal("system.net.http:0x1:5, MyCompany-Orders", model.ExtraProviders);
        http.IsChecked = false;
        Assert.Equal("MyCompany-Orders", model.ExtraProviders);
    }

    [Fact]
    public async Task OpeningATraceShowsItsOverviewAndItsTimeline()
    {
        await using var model = Model();
        Assert.False(model.HasTrace);
        await model.OpenAsync(@"C:\traces\shop.nettrace");
        Assert.True(model.HasTrace);
        Assert.False(model.IsBusy);
        Assert.Equal(PerformanceProfilerViewModel.OverviewView, model.SelectedView);
        Assert.Equal("DURATION", model.Kpis[0].Label);
        Assert.Equal(TraceFormat.Ms(2000), model.Kpis[0].Value);
        var finding = Assert.Single(model.Findings);
        Assert.Equal("Threads waited 300 ms for locks", finding.Finding.Title);
        Assert.Equal(2, model.Threads.Count);
        Assert.Equal(2, model.HotPath.Count);
        Assert.NotNull(model.Timeline);
        Assert.Contains("1 finding to review", model.Status);
        // The stack views are asked for when they are first looked at, not when the trace opens.
        Assert.Empty(_profiler.HotSpotRequests);
        Assert.Empty(_profiler.FlameRequests);
        Assert.Empty(_profiler.CallTreeRequests);

        // A file that is open is shown again rather than read a second time, however its path is cased.
        await model.OpenAsync(@"C:\TRACES\SHOP.NETTRACE");
        Assert.Single(_profiler.OpenedPaths);
        Assert.Single(model.Traces);
    }

    [Fact]
    public async Task ATraceThatCannotBeReadLeavesTheWorkbenchAsItWas()
    {
        await using var model = Model();
        _profiler.Failure = new InvalidDataException("not an EventPipe trace");
        await model.OpenAsync("broken.nettrace");
        Assert.False(model.HasTrace);
        Assert.False(model.IsBusy);
        Assert.Equal("The trace could not be opened: not an EventPipe trace", model.Status);
    }

    [Fact]
    public async Task AViewLoadsWhenItIsFirstShownAndAgainWhenWhatItCountsChanges()
    {
        await using var model = Model();
        await model.OpenAsync("shop.nettrace");
        model.SelectedView = PerformanceProfilerViewModel.HotSpotsView;
        var first = Assert.Single(_profiler.HotSpotRequests);
        // "My code" starts on, as it does for an agent's tools: the first answer is about the application's own methods.
        Assert.True(model.UserCodeOnly);
        Assert.Equal(new TraceQueryFilter(States: TraceStates.Active, UserCodeOnly: true), first.Filter);
        Assert.Equal("Orders.Hash(int)", model.HotSpots[0].Name);
        Assert.Equal(TraceFormat.Ms(1600), model.TotalText);

        // Coming back to a view that is loaded asks nothing.
        model.SelectedView = PerformanceProfilerViewModel.OverviewView;
        model.SelectedView = PerformanceProfilerViewModel.HotSpotsView;
        Assert.Single(_profiler.HotSpotRequests);

        // A time range, a thread and "my code" each change what is counted; the view on screen follows, the others wait.
        model.RangeStartMs = 500;
        model.RangeEndMs = 1500;
        model.SelectedThreadId = 1;
        model.UserCodeOnly = false;
        Assert.Equal(new TraceQueryFilter(500, 1500, [1], TraceMetric.Time, TraceStates.Active, false), _profiler.HotSpotRequests[^1].Filter, FilterComparer.Instance);
        Assert.True(model.HasRange);
        Assert.True(model.HasThread);
        Assert.True(model.ShowFilterBar);
        Assert.Equal("Main thread", model.ThreadText);
        Assert.Empty(_profiler.FlameRequests);
        model.SelectedView = PerformanceProfilerViewModel.FlameView;
        Assert.Equal(new TraceQueryFilter(500, 1500, [1], TraceMetric.Time, TraceStates.Active, false), Assert.Single(_profiler.FlameRequests).Filter, FilterComparer.Instance);
        Assert.Equal(2, model.Flame!.Nodes.Count);

        model.ClearRangeCommand.Execute(null);
        model.ClearThreadCommand.Execute(null);
        Assert.False(model.HasRange);
        Assert.False(model.HasThread);
        Assert.Equal(new TraceQueryFilter(States: TraceStates.Active, UserCodeOnly: false), _profiler.FlameRequests[^1].Filter, FilterComparer.Instance);
    }

    [Fact]
    public async Task TheCallTreeOpensItsHeaviestPathAndFoldsOnRequest()
    {
        await using var model = Model();
        await model.OpenAsync("shop.nettrace");
        model.SelectedView = PerformanceProfilerViewModel.CallTreeView;
        // Main carries everything and Hash most of Main, so both are shown without a click.
        Assert.Equal(["Program.Main(string[])", "Orders.Hash(int)", "Console.WriteLine(string)"], model.CallTree.Select(row => row.Name));
        Assert.Equal([0, 1, 1], model.CallTree.Select(row => row.Depth));
        var main = model.CallTree[0];
        Assert.True(main.IsExpanded);
        await model.ToggleCallTreeRowCommand.ExecuteAsync(main);
        Assert.False(main.IsExpanded);
        Assert.Single(model.CallTree);
        await model.ExpandCallTreeRowCommand.ExecuteAsync(main);
        Assert.Equal(3, model.CallTree.Count);
        Assert.Equal(1, _profiler.CallTreeRequests[^1].ParentNodeId);
    }

    [Fact]
    public async Task SelectingAMethodShowsWhoCallsItAndWhereToFindIt()
    {
        var host = new Host();
        await using var model = Model();
        model.AttachHost(host);
        await model.OpenAsync("shop.nettrace");
        model.SelectedView = PerformanceProfilerViewModel.HotSpotsView;
        model.SelectedHotSpot = model.HotSpots[0];
        Assert.True(model.HasMethod);
        Assert.Equal(FakeTraceProfiler.HashFrame, model.SelectedFrameId);
        Assert.Equal("Orders.Hash(int)", model.MethodName);
        Assert.Equal("Program.Main(string[])", Assert.Single(model.Callers).Name);
        Assert.Empty(model.Callees);
        await model.GoToSourceCommand.ExecuteAsync(null);
        Assert.Equal(["Shop.Orders.Hash(int)"], host.Methods);
        model.CopyMethodCommand.Execute(null);
        Assert.Equal(["Shop.Orders.Hash(int)"], _desktop.Copied);
    }

    [Fact]
    public async Task EvidenceOfAFindingNarrowsTheTraceToItsMoment()
    {
        await using var model = Model();
        await model.OpenAsync("shop.nettrace");
        model.ShowEvidenceCommand.Execute(model.Findings[0].Items[0]);
        Assert.Equal(900, model.RangeStartMs);
        Assert.Equal(1200, model.RangeEndMs);
        Assert.Equal(1, model.SelectedThreadId);
        Assert.Equal(PerformanceProfilerViewModel.EventsView, model.SelectedView);
        Assert.True(model.HasEventDetails);
        Assert.Equal(2, model.EventStack.Count);
        var query = _profiler.EventQueries[^1];
        Assert.Equal((900d, 1200d), (query.StartMs, query.EndMs));
        Assert.Equal([1], query.ThreadIds);
    }

    [Fact]
    public async Task EventsCanBeGroupedAndTheirBarsCompareLikeWithLike()
    {
        await using var model = Model();
        await model.OpenAsync("shop.nettrace");
        model.SelectedView = PerformanceProfilerViewModel.EventsView;
        Assert.Equal("duration", Assert.Single(_profiler.EventQueries).Sort);
        Assert.Equal(2, model.Events.Count);
        model.GroupEvents = true;
        Assert.Equal(2, model.EventGroups.Count);
        // A wait of 300 ms and 400 KB of allocations are each the largest of their kind: neither is drawn against the other.
        Assert.All(model.EventGroups, group => Assert.Equal(1, group.Ratio));
    }

    [Fact]
    public async Task ZoomingAsksForTheTimelineOfTheRangeAndResettingForAllOfIt()
    {
        await using var model = Model();
        await model.OpenAsync("shop.nettrace");
        Assert.False(model.ZoomToRangeCommand.CanExecute(null));
        model.RangeStartMs = 500;
        model.RangeEndMs = 1500;
        model.ZoomToRangeCommand.Execute(null);
        Assert.True(model.IsZoomed);
        Assert.Equal((500d, 1500d), (_profiler.TimelineRequests[^1].StartMs, _profiler.TimelineRequests[^1].EndMs));
        Assert.Equal(500, model.Timeline!.StartMs);
        model.ResetZoomCommand.Execute(null);
        Assert.False(model.IsZoomed);
        Assert.Equal(0, model.Timeline!.StartMs);
        // The selection is kept: zooming is about what is drawn, not about what is counted.
        Assert.True(model.HasRange);
    }

    [Fact]
    public async Task StoppingARecordingOpensWhatItRecorded()
    {
        await using var model = Model();
        await model.InitializeAsync();
        Assert.False(model.StartCommand.CanExecute(null));
        model.SelectedProcess = Assert.Single(model.Processes);
        model.RecordAllocations = false;
        model.ExtraProviders = "MyCompany-MyApp, Microsoft-Extensions-Logging:4:4";
        await model.StartCommand.ExecuteAsync(null);
        var request = Assert.Single(_profiler.Started);
        Assert.Equal(4242, request.ProcessId);
        Assert.Equal(Path.Combine(_data, "traces"), request.OutputDirectory);
        Assert.False(request.Options!.Allocations);
        Assert.True(request.Options.Spans);
        Assert.Equal(["MyCompany-MyApp", "Microsoft-Extensions-Logging:4:4"], request.Options.Providers);
        var recording = Assert.Single(model.Recordings);
        Assert.True(model.HasRecordings);
        Assert.False(model.HasTrace);

        await model.StopCommand.ExecuteAsync(recording);
        Assert.Empty(model.Recordings);
        Assert.False(model.HasRecordings);
        Assert.True(model.HasTrace);
        Assert.Equal("Shop", model.SelectedTrace!.Title);
    }

    [Fact]
    public async Task ARecordingThatCannotStartSaysWhy()
    {
        await using var model = Model();
        await model.InitializeAsync();
        model.SelectedProcess = model.Processes[0];
        _profiler.Failure = new InvalidOperationException("The process has exited.");
        await model.StartCommand.ExecuteAsync(null);
        Assert.Empty(model.Recordings);
        Assert.False(model.IsBusy);
        Assert.Equal("Recording could not start: The process has exited.", model.Status);
    }

    [Fact]
    public async Task WhatAnAgentRecordsAndOpensAppearsInTheWorkbench()
    {
        await using var model = Model();
        await model.InitializeAsync();
        var status = new TraceRecordingStatus("by-agent", 77, "Shop", DateTimeOffset.UtcNow, 3, 1 << 20, false, "agent.nettrace", []);
        _profiler.Raise(new(TraceChangeKind.RecordingStarted, status.RecordingId, Recording: status));
        Assert.Equal("by-agent", Assert.Single(model.Recordings).Id);
        _profiler.Raise(new(TraceChangeKind.RecordingEnded, status.RecordingId));
        Assert.Empty(model.Recordings);

        var first = _profiler.OpenElsewhere("agent.nettrace");
        _profiler.Raise(new(TraceChangeKind.TraceOpened, first.SessionId, Trace: first));
        // Nothing was open, so the user is shown it; a second one does not take the first away from them.
        Assert.Equal(first.SessionId, model.SelectedTrace!.SessionId);
        var second = _profiler.OpenElsewhere("second.nettrace");
        _profiler.Raise(new(TraceChangeKind.TraceOpened, second.SessionId, Trace: second));
        Assert.Equal(2, model.Traces.Count);
        Assert.True(model.HasSeveralTraces);
        Assert.Equal(first.SessionId, model.SelectedTrace.SessionId);

        _profiler.Raise(new(TraceChangeKind.TraceClosed, first.SessionId));
        Assert.Equal(second.SessionId, model.SelectedTrace!.SessionId);
        _profiler.Raise(new(TraceChangeKind.Reset, ""));
        Assert.Empty(model.Traces);
        Assert.False(model.HasTrace);
        Assert.Contains("profiling worker stopped", model.Status);
    }

    [Fact]
    public async Task ATraceIsShownTheWayACallerDescribesIt()
    {
        await using var model = Model();
        var trace = _profiler.OpenElsewhere("agent.nettrace");
        // The notice of the trace has not arrived, as when an agent opens a trace and asks for it to be shown at once.
        await model.ShowAsync(trace.SessionId, PerformanceProfilerViewModel.CallTreeView, "Orders.Hash", 250, 750);
        Assert.Equal(trace.SessionId, model.SelectedTrace!.SessionId);
        Assert.Equal(PerformanceProfilerViewModel.CallTreeView, model.SelectedView);
        Assert.Equal((250d, 750d), (model.RangeStartMs, model.RangeEndMs));
        Assert.Equal(FakeTraceProfiler.HashFrame, model.SelectedFrameId);

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => model.ShowAsync("gone", 0, null, null, null));
        Assert.Contains("no open trace 'gone'", missing.Message);
        var unknown = await Assert.ThrowsAsync<InvalidOperationException>(() => model.ShowAsync(trace.SessionId, 0, "Nothing.LikeThis", null, null));
        Assert.Contains("Nothing.LikeThis", unknown.Message);
    }

    [Fact]
    public async Task ComparingAsksForTheOtherTraceAsTheBaseline()
    {
        await using var model = Model();
        await model.OpenAsync("before.nettrace");
        string before = model.SelectedTrace!.SessionId;
        await model.OpenAsync("after.nettrace");
        string after = model.SelectedTrace!.SessionId;
        model.SelectedView = PerformanceProfilerViewModel.CompareView;
        Assert.Empty(_profiler.Comparisons);
        var choice = Assert.Single(model.BaselineChoices);
        Assert.Equal(before, choice.SessionId);
        model.Baseline = choice;
        var request = Assert.Single(_profiler.Comparisons);
        Assert.Equal((before, after), (request.BaselineSessionId, request.SessionId));
        var delta = Assert.Single(model.Deltas);
        Assert.Equal("Orders.Hash(int)", delta.Name);

        // Closing the baseline ends the comparison rather than leaving numbers nothing stands behind.
        await model.CloseTraceCommand.ExecuteAsync(model.Traces.First(trace => trace.SessionId == before));
        Assert.Null(model.Baseline);
        Assert.False(model.HasBaseline);
        Assert.Contains(before, _profiler.Closed);
    }

    [Fact]
    public async Task ExportingWritesTheFormatThatWasAskedFor()
    {
        await using var model = Model();
        await model.OpenAsync(@"C:\traces\shop.nettrace");
        await model.ExportCommand.ExecuteAsync("speedscope");
        Assert.Empty(_profiler.Exports);
        _files.SavePath = Path.Combine(_data, "shop.speedscope.json");
        await model.ExportCommand.ExecuteAsync("speedscope");
        var export = Assert.Single(_profiler.Exports);
        Assert.Equal(("speedscope", _files.SavePath), (export.Format, export.Path));
        Assert.Equal("shop.speedscope.json", _files.SuggestedName);
    }

    [Fact]
    public async Task SavingATraceCopiesTheRecordingInTheFormatItWasMadeIn()
    {
        await using var model = Model();
        _files.SavePath = Path.Combine(_data, "copy");
        await model.OpenAsync(@"C:\traces\shop.nettrace");
        await model.ExportCommand.ExecuteAsync("recording");
        Assert.Equal(("shop.nettrace", "EventPipe trace|*.nettrace"), (_files.SuggestedName, _files.SaveFilter));
        // A .NET Framework process is recorded by Windows, as an .etl file: its copy is one too.
        await model.OpenAsync(@"C:\traces\desktop.etl");
        await model.ExportCommand.ExecuteAsync("recording");
        Assert.Equal(("desktop.etl", "Windows event trace|*.etl"), (_files.SuggestedName, _files.SaveFilter));
        Assert.All(_profiler.Exports, export => Assert.Equal("recording", export.Format));
        Assert.Equal(2, _profiler.Exports.Count);
    }

    [Fact]
    public async Task EveryProgramOfTheWorkspaceCanBeStartedUnderTheProfilerWhateverItsRuntime()
    {
        var messenger = new WeakReferenceMessenger();
        await using var model = new PerformanceProfilerViewModel(_profiler, _files, _desktop, new InlineDispatcher(), messenger, Options.Create(new StudioPaths { DataDirectory = _data }));
        Assert.False(model.HasLaunchTargets);
        messenger.Send(new WpfStudio.App.Services.WorkspaceChangedMessage(new(@"C:\src\Shop.sln", "10.0.100",
        [
            new("1", "Shop", @"C:\src\Shop\Shop.csproj", "net10.0-windows", @"C:\src\Shop\bin\Shop.dll", true, []),
            new("2", "Shop.Legacy", @"C:\src\Legacy\Shop.Legacy.csproj", "net48", @"C:\src\Legacy\bin\Shop.Legacy.exe", true, [], IsSdkStyle: false, TargetFrameworkMoniker: ".NETFramework,Version=v4.8"),
            new("3", "Shop.Core", @"C:\src\Core\Shop.Core.csproj", "net10.0", @"C:\src\Core\bin\Shop.Core.dll", false, []),
            new("4", "Shop.Unbuilt", @"C:\src\Unbuilt\Shop.Unbuilt.csproj", "net10.0", null, true, []),
        ], [])));
        Assert.Equal(["Shop", "Shop.Legacy"], model.LaunchTargets.Select(target => target.Name));
        Assert.True(model.HasLaunchTargets);
        // A .NET Framework program is its own host.
        var legacy = PerformanceProfilerViewModel.LaunchRequest(model.LaunchTargets[1].Path);
        Assert.Equal(@"C:\src\Legacy\bin\Shop.Legacy.exe", legacy.FileName);
        Assert.Null(legacy.Arguments);
        messenger.Send(new WpfStudio.App.Services.WorkspaceChangedMessage(null));
        Assert.False(model.HasLaunchTargets);
    }

    [Theory]
    [InlineData("Shop.exe", "Shop.exe", null)]
    [InlineData("Tool.dll", "dotnet", "Tool.dll")]
    public void AProgramIsStartedByItsHostOrUnderDotnet(string file, string expected, string? argument)
    {
        string path = Path.Combine(_data, file);
        var request = PerformanceProfilerViewModel.LaunchRequest(path);
        Assert.Equal(expected == "dotnet" ? "dotnet" : path, request.FileName);
        Assert.Equal(argument is null ? null : [path], request.Arguments);
        Assert.Equal(_data, request.WorkingDirectory);
    }

    [Fact]
    public void AnAssemblyWithAnApphostNextToItIsStartedThroughTheApphost()
    {
        string assembly = Path.Combine(_data, "Shop.dll"), host = Path.Combine(_data, "Shop.exe");
        File.WriteAllText(host, "");
        var request = PerformanceProfilerViewModel.LaunchRequest(assembly);
        Assert.Equal(host, request.FileName);
        Assert.Null(request.Arguments);
    }

    /// <summary>Record equality compares the thread list by reference; here two filters are equal when they select the same samples.</summary>
    private sealed class FilterComparer : IEqualityComparer<TraceQueryFilter?>
    {
        public static FilterComparer Instance { get; } = new();

        public bool Equals(TraceQueryFilter? x, TraceQueryFilter? y) => x is null || y is null ? ReferenceEquals(x, y)
            : (x with { ThreadIds = null }) == (y with { ThreadIds = null }) && (x.ThreadIds ?? []).SequenceEqual(y.ThreadIds ?? []);

        public int GetHashCode(TraceQueryFilter? filter) => 0;
    }

    private sealed class Host : IPerformanceHost
    {
        public List<string> Methods { get; } = [];

        public Task GoToMethodAsync(string method)
        {
            Methods.Add(method);
            return Task.CompletedTask;
        }
    }

    private sealed class Files : IFileDialogService
    {
        public string? SavePath { get; set; }
        public string? SuggestedName { get; private set; }
        public string? SaveFilter { get; private set; }
        public Task<string?> OpenFileAsync(string title, string filter, string? initialDirectory = null) => Task.FromResult<string?>(null);
        public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null) => Task.FromResult<string?>(null);

        public Task<string?> SaveFileAsync(string title, string filter, string? suggestedFileName = null)
        {
            SuggestedName = suggestedFileName;
            SaveFilter = filter;
            return Task.FromResult(SavePath);
        }
    }
}
