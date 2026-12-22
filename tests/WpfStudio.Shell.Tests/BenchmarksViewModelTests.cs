using WpfStudio.App.Features.Benchmarks;
using WpfStudio.Contracts;
using WpfStudio.Core.Benchmarks;
using WpfStudio.Workspace.Benchmarks;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Tools › Benchmarks…: the tree from the language worker's catalog, runs from the tree and from the caret, the history, the comparison
/// and the exports. Nothing runs dotnet: the host hands back the results each test chooses.
/// </summary>
public sealed class BenchmarksViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-BenchmarksTests-" + Guid.NewGuid().ToString("N"));
    private readonly BenchmarkTestHost _host;

    public BenchmarksViewModelTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "solution", "Shop.Benchmarks"));
        _host = new BenchmarkTestHost(Path.Combine(_root, "solution", "Shop.sln")) { Catalog = Catalog() };
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string Project => Path.Combine(_root, "solution", "Shop.Benchmarks", "Shop.Benchmarks.csproj");
    private string Source => Path.Combine(_root, "solution", "Shop.Benchmarks", "Parsing.cs");
    private string Data => Path.Combine(_root, "data");

    /// <summary>One project with one class: Slow, the baseline, from line 12 to 15, and Fast with two argument sets from line 17 to 20.</summary>
    private BenchmarkCatalog Catalog() => new(
        [new BenchmarkProjectEntry(Project, "Shop.Benchmarks")],
        [new BenchmarkClassEntry(Project, "Shop.Bench.Parsing", "Shop.Bench.Parsing", Source, 8, 18, 6, 21,
            [
                new BenchmarkMethodEntry("Slow", Source, 13, 17, 12, 15, IsBaseline: true),
                new BenchmarkMethodEntry("Fast", Source, 18, 17, 17, 20, Arguments: ["text"], ArgumentSets: 2),
            ],
            MemoryDiagnoser: true, Parameters: [new BenchmarkParameterEntry("N", ["10", "100"])])]);

    private static BenchmarkResult Result(string method, double meanNs, double errorNs = 1, double? allocated = 64, double? ratio = null) =>
        new("Shop.Bench", "Parsing", method, "N=10", "ShortRun", ".NET 10.0", meanNs, errorNs, errorNs, meanNs, allocated, null, null, null, ratio);

    private async Task<BenchmarksViewModel> OpenAsync()
    {
        var overlay = new BenchmarksViewModel(_host, Data);
        await overlay.OpenAsync();
        return overlay;
    }

    private static BenchmarkNode Method(BenchmarksViewModel overlay, string name) =>
        overlay.Projects.SelectMany(project => project.Children).SelectMany(type => type.Children).Single(node => node.Name == name);

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public async Task OpeningShowsTheProjectsClassesAndMethodsOfTheCatalog()
    {
        var overlay = await OpenAsync();

        Assert.True(overlay.IsOpen);
        Assert.Equal([true], _host.Overlays);
        Assert.Null(overlay.Error);
        Assert.True(overlay.HasBenchmarks);
        Assert.Null(overlay.EmptyText);
        var project = Assert.Single(overlay.Projects);
        Assert.Equal(("Shop.Benchmarks", "2 benchmarks", true), (project.Name, project.Detail, project.IsExpanded));
        Assert.Equal([BenchmarkFilter.Everything], project.Filters);
        var type = Assert.Single(project.Children);
        Assert.Equal(("Parsing", "N = 10 | 100 · memory"), (type.Name, type.Detail));
        Assert.Equal(["Shop.Bench.Parsing.*"], type.Filters);
        Assert.Equal(["Slow", "Fast"], type.Children.Select(node => node.Name));
        Assert.Equal(["baseline", "(text) × 2"], type.Children.Select(node => node.Detail));
        Assert.Equal(["Shop.Bench.Parsing.Fast"], Method(overlay, "Fast").Filters);
        Assert.True(Method(overlay, "Slow").IsBaseline);
        Assert.True(overlay.RunNodeCommand.CanExecute(type));
        // The defaults: the Short job, allocations measured, a 10% threshold, against the previous run.
        Assert.Equal((BenchmarkJob.Short, true, BenchmarkComparer.DefaultThreshold, BenchmarkCompareMode.Previous),
            (overlay.SelectedJob.Value, overlay.Memory, overlay.SelectedThreshold.Value, overlay.SelectedCompare.Value));
        Assert.False(overlay.HasRun);
        Assert.Empty(overlay.Runs);
    }

    [Fact]
    public async Task WithoutABenchmarkProjectTheTreeSaysHowToAddOne()
    {
        _host.Catalog = new([], [], Status: "No project of this solution references BenchmarkDotNet.");

        var overlay = await OpenAsync();

        Assert.False(overlay.HasBenchmarks);
        Assert.StartsWith("No project of this solution references BenchmarkDotNet.", overlay.EmptyText, StringComparison.Ordinal);
        Assert.Contains("BenchmarkSwitcher.FromAssembly", overlay.EmptyText, StringComparison.Ordinal);
        Assert.Null(overlay.CatalogNote);
    }

    [Fact]
    public async Task ARunFromTheTreeIsKeptAndComparedWithThePreviousOne()
    {
        var overlay = await OpenAsync();
        _host.Results.Enqueue([Result("Slow", 1_000, ratio: 1), Result("Fast", 100, ratio: 0.1)]);
        _host.Results.Enqueue([Result("Slow", 1_000, ratio: 1), Result("Fast", 150, allocated: 128, ratio: 0.15)]);

        await overlay.RunNodeCommand.ExecuteAsync(overlay.Projects[0].Children[0]);

        var request = Assert.Single(_host.Requests);
        Assert.Equal((Project, Path.Combine(_root, "solution"), BenchmarkJob.Short, true), (request.ProjectPath, request.SolutionDirectory, request.Job, request.Memory));
        Assert.Equal(["Shop.Bench.Parsing.*"], request.Filters);
        Assert.Equal(["Shop.Bench.Parsing.Slow"], request.Baselines);
        Assert.NotNull(request.RunId);
        Assert.Equal(1, _host.OutputShown);
        Assert.False(overlay.IsRunning);
        Assert.Null(overlay.RunningId);
        var first = Assert.Single(overlay.Runs);
        Assert.Equal(request.RunId, first.Run.Id);
        Assert.Same(first, overlay.SelectedRun);
        Assert.Equal(["Parsing.Slow", "Parsing.Fast"], overlay.Results.Select(line => line.Method));
        Assert.Equal(["N=10", "N=10"], overlay.Results.Select(line => line.Parameters));
        Assert.All(overlay.Results, line => Assert.Equal(BenchmarkChangeKind.New, line.ChangeKind));
        Assert.Equal("There is no earlier run of these benchmarks to compare with.", overlay.Comparison);
        Assert.Equal("Measured 2 benchmarks in 3 s", overlay.Status);
        Assert.Equal(overlay.Status, _host.Statuses[^1]);

        await overlay.RunNodeCommand.ExecuteAsync(Method(overlay, "Fast"));

        Assert.Equal(["Shop.Bench.Parsing.Fast"], _host.Requests[1].Filters);
        Assert.Equal(2, overlay.Runs.Count);
        Assert.Equal(_host.Requests[1].RunId, overlay.SelectedRun!.Run.Id);
        var fast = overlay.Results.Single(line => line.Method == "Parsing.Fast");
        Assert.Equal(BenchmarkChangeKind.Slower, fast.ChangeKind);
        Assert.True(fast.IsRegression);
        Assert.True(fast.AllocatesMore);
        Assert.Contains("1 slower, 0 faster, 1 allocating more", overlay.Comparison, StringComparison.Ordinal);
        Assert.Equal("Measured 2 benchmarks in 3 s: 1 slower, 0 faster, 1 allocating more", overlay.Status);

        // The chart follows the selected row across both runs, this one ringed.
        overlay.SelectedResult = fast;
        Assert.Equal([100d, 150d], overlay.ChartPoints.Select(point => point.MeanNs));
        Assert.Equal([false, true], overlay.ChartPoints.Select(point => point.IsSelected));
        Assert.StartsWith("Parsing.Fast (N=10): mean of the last 2 runs", overlay.ChartTitle, StringComparison.Ordinal);

        // A threshold above the change takes the flag off.
        overlay.SelectedThreshold = overlay.Thresholds.Single(choice => choice.Value == 0.5);
        Assert.Equal(BenchmarkChangeKind.Same, overlay.Results.Single(line => line.Method == "Parsing.Fast").ChangeKind);

        // The history outlives the window.
        var again = new BenchmarksViewModel(_host, Data);
        Assert.Equal(2, (await again.EnsureHistoryAsync()).Count);
    }

    [Fact]
    public async Task TheJobAndMemoryChoicesGoIntoTheRun()
    {
        var overlay = await OpenAsync();
        overlay.SelectedJob = overlay.Jobs.Single(choice => choice.Value == BenchmarkJob.Dry);
        overlay.Memory = false;

        await overlay.RunNodeCommand.ExecuteAsync(Method(overlay, "Slow"));

        var request = Assert.Single(_host.Requests);
        Assert.Equal((BenchmarkJob.Dry, false), (request.Job, request.Memory));
        Assert.Equal(["Shop.Bench.Parsing.Slow"], request.Filters);
    }

    [Fact]
    public async Task AProjectBuiltWithoutOptimisationAsksFirst()
    {
        await File.WriteAllTextAsync(Project, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup Condition="'$(Configuration)' == 'Release'">
                <Optimize>false</Optimize>
              </PropertyGroup>
            </Project>
            """);
        var overlay = await OpenAsync();
        _host.Confirmations.Enqueue(false);

        await overlay.RunNodeCommand.ExecuteAsync(Method(overlay, "Slow"));

        Assert.Empty(_host.Requests);
        Assert.Contains("<Optimize>false</Optimize> for Release", Assert.Single(_host.Asked), StringComparison.Ordinal);

        _host.Confirmations.Enqueue(true);
        await overlay.RunNodeCommand.ExecuteAsync(Method(overlay, "Slow"));
        Assert.Single(_host.Requests);
    }

    [Fact]
    public async Task WhileDebuggingTheRunAsksFirst()
    {
        _host.IsDebugging = true;
        var overlay = await OpenAsync();
        _host.Confirmations.Enqueue(false);

        await overlay.RunNodeCommand.ExecuteAsync(Method(overlay, "Slow"));

        Assert.Empty(_host.Requests);
        Assert.Contains("being debugged", Assert.Single(_host.Asked), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancelStopsTheRunAndOnlyOneRunGoesAtATime()
    {
        var overlay = await OpenAsync();
        _host.HoldUntilCancelled = true;

        var running = overlay.RunNodeCommand.ExecuteAsync(Method(overlay, "Slow"));
        await UntilAsync(() => overlay.IsRunning && _host.Requests.Count == 1);

        Assert.Equal(_host.Requests[0].RunId, overlay.RunningId);
        Assert.Equal(Project, overlay.RunningProject);
        Assert.False(overlay.RunNodeCommand.CanExecute(Method(overlay, "Fast")));
        Assert.True(overlay.CancelCommand.CanExecute(null));
        Assert.Throws<InvalidOperationException>(() => overlay.Start(Project, ["Shop.Bench.Parsing.Fast"], BenchmarkJob.Short, true, null));
        Assert.False(overlay.CancelRun("another"));

        overlay.CancelCommand.Execute(null);
        await running;

        Assert.False(overlay.IsRunning);
        Assert.Single(_host.Requests);
        Assert.Equal("The benchmarks were cancelled", overlay.Status);
        Assert.Equal("The run was cancelled.", overlay.Error);
        Assert.True(Assert.Single(overlay.Runs).Run.Cancelled);
    }

    [Fact]
    public async Task AnAgentsRunHasItsIdAtOnceAndEndsInTheHistory()
    {
        var overlay = await OpenAsync();
        _host.Results.Enqueue([Result("Slow", 1_000)]);
        var lines = new List<string>();

        var start = overlay.Start(Project, ["Shop.Bench.Parsing.Slow"], BenchmarkJob.Medium, false, lines.Add);
        var record = await start.Completion;

        Assert.Equal(start.RunId, record.Id);
        Assert.Equal(start.RunId, _host.Requests[0].RunId);
        Assert.Equal(BenchmarkJob.Medium, _host.Requests[0].Job);
        Assert.Equal(["// a line of BenchmarkDotNet"], lines);
        Assert.Equal(start.RunId, Assert.Single(await overlay.EnsureHistoryAsync()).Id);
    }

    [Fact]
    public async Task APinnedRunIsTheBaselineToCompareWith()
    {
        var overlay = await OpenAsync();
        _host.Results.Enqueue([Result("Slow", 1_000)]);
        _host.Results.Enqueue([Result("Slow", 400)]);
        await overlay.RunNodeCommand.ExecuteAsync(Method(overlay, "Slow"));
        Assert.Equal("Pin as baseline", overlay.PinText);
        await overlay.TogglePinCommand.ExecuteAsync(null);
        Assert.Equal("Unpin baseline", overlay.PinText);

        await overlay.RunNodeCommand.ExecuteAsync(Method(overlay, "Slow"));
        overlay.SelectedCompare = overlay.CompareModes.Single(choice => choice.Value == BenchmarkCompareMode.Baseline);

        Assert.StartsWith("Against the pinned baseline", overlay.Comparison, StringComparison.Ordinal);
        Assert.Equal(BenchmarkChangeKind.Faster, Assert.Single(overlay.Results).ChangeKind);

        overlay.SelectedRun = overlay.Runs.Single(choice => choice.Run.Pinned);
        await overlay.TogglePinCommand.ExecuteAsync(null);
        overlay.SelectedRun = overlay.Runs.Single(choice => choice.Run.Id == _host.Requests[1].RunId);
        Assert.Equal("No baseline is pinned for this project: pin a run to compare with it.", overlay.Comparison);
    }

    [Fact]
    public async Task TheResultsCopyAsMarkdownAndSaveAsCsv()
    {
        var overlay = await OpenAsync();
        Assert.False(overlay.CopyMarkdownCommand.CanExecute(null));
        _host.Results.Enqueue([Result("Slow", 1_000, ratio: 1), Result("Fast", 100, ratio: 0.1)]);
        await overlay.RunNodeCommand.ExecuteAsync(overlay.Projects[0].Children[0]);

        overlay.CopyMarkdownCommand.Execute(null);
        Assert.StartsWith("Benchmarks of Shop.Benchmarks, short job", Assert.Single(_host.Copied), StringComparison.Ordinal);
        Assert.Contains("| Method | Params | Mean |", _host.Copied[0], StringComparison.Ordinal);
        Assert.Equal("Copied the results as a Markdown table", overlay.Status);

        var csv = Path.Combine(_root, "results.csv");
        _host.SavePaths.Enqueue(csv);
        await overlay.ExportCsvCommand.ExecuteAsync(null);
        Assert.Equal("benchmarks-" + overlay.SelectedRun!.Run.Id + ".csv", Assert.Single(_host.SuggestedNames));
        var lines = await File.ReadAllLinesAsync(csv);
        Assert.StartsWith("Type,Method,Params,", lines[0], StringComparison.Ordinal);
        Assert.Equal(3, lines.Length);
        Assert.Equal("Saved results.csv", overlay.Status);
    }

    [Fact]
    public async Task DoubleClickingARowOpensItsMethod()
    {
        var overlay = await OpenAsync();
        _host.Results.Enqueue([Result("Slow", 1_000), Result("Gone", 5)]);
        await overlay.RunNodeCommand.ExecuteAsync(overlay.Projects[0].Children[0]);

        await overlay.OpenResultCommand.ExecuteAsync(overlay.Results.Single(line => line.Method == "Parsing.Slow"));

        Assert.False(overlay.IsOpen);
        Assert.Equal((Source, 13, 17), Assert.Single(_host.Opened));

        await overlay.OpenResultCommand.ExecuteAsync(overlay.Results.Single(line => line.Method == "Parsing.Gone"));
        Assert.Single(_host.Opened);
        Assert.Equal("Parsing.Gone is not among the benchmarks the source has now", overlay.Status);
    }

    [Fact]
    public async Task TheCaretPicksTheMethodOrElseTheWholeClass()
    {
        var overlay = new BenchmarksViewModel(_host, Data);

        Assert.True(await overlay.RunAtAsync(Source, 18));
        Assert.True(overlay.IsOpen);
        Assert.Equal(["Shop.Bench.Parsing.Fast"], _host.Requests[^1].Filters);

        Assert.True(await overlay.RunAtAsync(Source, 7));
        Assert.Equal(["Shop.Bench.Parsing.*"], _host.Requests[^1].Filters);

        Assert.False(await overlay.RunAtAsync(Source, 40));
        Assert.Equal(2, _host.Requests.Count);
        Assert.StartsWith("The caret is in no benchmark", _host.Statuses[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCaretRunsTheBenchmarkAsTheSourceHasItNow()
    {
        var overlay = new BenchmarksViewModel(_host, Data);
        Assert.True(await overlay.RunAtAsync(Source, 18));
        Assert.Equal(["Shop.Bench.Parsing.Fast"], _host.Requests[^1].Filters);

        // Fast renamed where it stands: the caret is still inside the range read before, but that name runs nothing now.
        var renamed = Catalog();
        var entry = renamed.Classes[0];
        _host.Catalog = renamed with { Classes = [entry with { Methods = [entry.Methods[0], entry.Methods[1] with { Name = "Faster" }] }] };

        Assert.True(await overlay.RunAtAsync(Source, 18));
        Assert.Equal(["Shop.Bench.Parsing.Faster"], _host.Requests[^1].Filters);
    }

    [Fact]
    public async Task ANewSolutionEmptiesTheWindow()
    {
        var overlay = await OpenAsync();
        _host.Results.Enqueue([Result("Slow", 1_000)]);
        await overlay.RunNodeCommand.ExecuteAsync(Method(overlay, "Slow"));
        overlay.IsOpen = false;

        _host.Workspace = null;
        overlay.WorkspaceChanged();

        Assert.Empty(overlay.Projects);
        Assert.Empty(overlay.Runs);
        Assert.Empty(overlay.Results);
        Assert.False(overlay.HasRun);
        Assert.Equal("Open a solution to find its benchmarks.", overlay.EmptyText);
        Assert.Throws<InvalidOperationException>(() => overlay.Start(Project, [BenchmarkFilter.Everything], BenchmarkJob.Short, true, null));
    }

    private sealed class BenchmarkTestHost(string workspace) : IBenchmarkHost
    {
        private int _runs;
        public string? Workspace { get; set; } = workspace;
        public BenchmarkCatalog Catalog { get; set; } = new([], []);
        public bool IsDebugging { get; set; }
        /// <summary>What each run measures, in turn; a run with nothing queued measures nothing.</summary>
        public Queue<IReadOnlyList<BenchmarkResult>> Results { get; } = new();
        /// <summary>A run waits until it is cancelled, as a long one would.</summary>
        public bool HoldUntilCancelled { get; set; }
        public List<BenchmarkRunRequest> Requests { get; } = [];
        public Queue<bool> Confirmations { get; } = new();
        public List<string> Asked { get; } = [];
        public List<(string Path, int Line, int Column)> Opened { get; } = [];
        public Queue<string> SavePaths { get; } = new();
        public List<string> SuggestedNames { get; } = [];
        public List<string> Copied { get; } = [];
        public List<bool> Overlays { get; } = [];
        public List<string> Statuses { get; } = [];
        public int OutputShown { get; private set; }

        public string? WorkspacePath => Workspace;
        public CancellationToken Lifetime => CancellationToken.None;
        public Task<BenchmarkCatalog> GetBenchmarksAsync(CancellationToken cancellationToken) => Task.FromResult(Catalog);

        public async Task<BenchmarkRunOutcome?> RunAsync(BenchmarkRunRequest request, Action<string>? line, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            // Each run starts a minute after the one before, so that "the previous run" is never in doubt.
            var startedAt = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero).AddMinutes(++_runs);
            line?.Invoke("// a line of BenchmarkDotNet");
            if (HoldUntilCancelled)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return Outcome(new(request.RunId!, startedAt, request.ProjectPath, request.Filters, request.Job, request.Memory, TimeSpan.FromSeconds(1), true, null, [], Note: "The run was cancelled."));
                }
            }
            var results = Results.TryDequeue(out var queued) ? queued : [];
            return Outcome(new(request.RunId!, startedAt, request.ProjectPath, request.Filters, request.Job, request.Memory, TimeSpan.FromSeconds(3), false, 0, results,
                Note: results.Count == 0 ? "No benchmark matched the filter." : null));

            BenchmarkRunOutcome Outcome(BenchmarkRunRecord run) => new(run, Path.Combine(request.SolutionDirectory, ".wpfstudio", "benchmarks", "runs", run.Id), "dotnet run", [], false, []);
        }

        public Task<bool> ConfirmAsync(string title, string message)
        {
            Asked.Add(message);
            return Task.FromResult(Confirmations.TryDequeue(out var answer) && answer);
        }

        public Task OpenAsync(string path, int line, int column)
        {
            Opened.Add((path, line, column));
            return Task.CompletedTask;
        }

        public Task<string?> PickSavePathAsync(string title, string filter, string suggestedFileName)
        {
            SuggestedNames.Add(suggestedFileName);
            return Task.FromResult(SavePaths.TryDequeue(out var path) ? path : null);
        }

        public bool CopyText(string text)
        {
            Copied.Add(text);
            return true;
        }

        public void ShowOutput() => OutputShown++;
        public void OverlayChanged(bool open) => Overlays.Add(open);
        public void ReportStatus(string status) => Statuses.Add(status);
    }
}

/// <summary>The shell's side: the palette entries and the refusal without a solution.</summary>
public sealed class BenchmarksShellTests
{
    [Fact]
    public async Task ThePaletteOffersBenchmarksUnderTools()
    {
        await using var test = new ShellTestContext();
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">benchmark";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Benchmarks" && entry.Category == "Tools");
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Run benchmark at caret" && entry.Category == "Tools");
    }

    [Fact]
    public async Task WithoutASolutionTheStatusBarSaysWhatToOpen()
    {
        await using var test = new ShellTestContext();
        await test.Shell.OpenBenchmarksCommand.ExecuteAsync(null);
        Assert.Null(test.Shell.Benchmarks);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
        Assert.Equal("Open a solution to run its benchmarks", test.Shell.Status);
    }
}
