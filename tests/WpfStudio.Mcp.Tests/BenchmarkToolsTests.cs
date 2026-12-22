using System.Diagnostics;
using System.Text.Json;
using WpfStudio.Contracts;
using WpfStudio.Core.Benchmarks;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>benchmarks_list, benchmarks_run and benchmarks_results as an agent meets them: what each level offers, the caps, and a run read while it goes on.</summary>
public sealed class BenchmarkToolsTests
{
    private const string Project = "/src/Shop.Bench/Shop.Bench.csproj";
    private const string OtherProject = "/src/Data.Bench/Data.Bench.csproj";

    private static readonly BenchmarkClassEntry Sorting = new(Project, "Shop.Bench.SortingBenchmarks", "Shop.Bench.SortingBenchmarks", "/src/Shop.Bench/Sorting.cs", 6, 14, 6, 30,
        [new("ArraySort", "/src/Shop.Bench/Sorting.cs", 9, 17, 9, 9, IsBaseline: true), new("LinqOrder", "/src/Shop.Bench/Sorting.cs", 11, 16, 11, 11)],
        MemoryDiagnoser: true, Parameters: [new("Size", ["10", "1_000"]), new("Seed", [], "Seeds")], Categories: ["Sorting"]);

    private static readonly BenchmarkClassEntry Cache = new(Project, "Shop.Bench.Cache`1", "Shop.Bench.Cache<*>", "/src/Shop.Bench/Cache.cs", 3, 14, 3, 12,
        [new("Get", "/src/Shop.Bench/Cache.cs", 5, 17, 5, 5)]);

    private static readonly BenchmarkClassEntry Queries = new(OtherProject, "Data.Bench.Queries", "Data.Bench.Queries", "/src/Data.Bench/Queries.cs", 3, 14, 3, 12,
        [new("Select", "/src/Data.Bench/Queries.cs", 5, 17, 5, 5)]);

    private static BenchmarkCatalog OneProject => new([new(Project, "Shop.Bench")], [Sorting, Cache]);
    private static BenchmarkCatalog TwoProjects => new([new(OtherProject, "Data.Bench"), new(Project, "Shop.Bench")], [Queries, Sorting, Cache]);

    private static BenchmarkResult Result(string method, double mean, double error = 1, double? allocated = 0, string type = "SortingBenchmarks", string parameters = "") =>
        new("Shop.Bench", type, method, parameters, "ShortRun", ".NET 9.0", mean, error, error / 2, mean, allocated, 0, 0, 0);

    private static BenchmarkRunRecord RunOf(string id, int minutes, IReadOnlyList<BenchmarkResult> results, bool pinned = false) =>
        new(id, new DateTimeOffset(2026, 12, 18, 10, minutes, 0, TimeSpan.Zero), Project, ["Shop.Bench.SortingBenchmarks.*"], BenchmarkJob.Short, true, TimeSpan.FromSeconds(42), false, 0, results, pinned);

    [Fact]
    public async Task TheReadLevelListsAndReadsButCannotRun()
    {
        var host = new FakeBenchmarkHost(OneProject);
        await using var server = await McpTestServer.StartAsync([new BenchmarkToolProvider(host)], allowControl: false);
        var agent = await server.ConnectAsync();
        var tools = await agent.ListToolsAsync();
        Assert.Equal(["benchmarks_list", "benchmarks_results"], tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        Assert.All(tools, tool => Assert.True(tool.ProtocolTool.Annotations!.ReadOnlyHint));

        var list = await agent.CallAsync("benchmarks_list");
        Assert.Equal(3, list.GetProperty("total").GetInt32());
        var first = list.Items("benchmarks").First();
        Assert.Equal("Shop.Bench.SortingBenchmarks", first.Str("class"));
        Assert.Equal("Shop.Bench.SortingBenchmarks.ArraySort", first.Str("filter"));
        Assert.True(first.GetProperty("baseline").GetBoolean());
        Assert.Equal(["Size = 10, 1_000", "Seed from Seeds"], first.Items("parameters").Select(value => value.GetString()));
        var generic = list.Items("benchmarks").Last();
        Assert.Equal("Shop.Bench.Cache<>", generic.Str("class"));
        Assert.Equal("Shop.Bench.Cache<*>.Get", generic.Str("filter"));
        Assert.Equal(1, (await agent.CallAsync("benchmarks_list", new { text = "linq" })).GetProperty("total").GetInt32());

        var none = await agent.FailAsync("benchmarks_results");
        Assert.Contains("No benchmarks have run", none, StringComparison.Ordinal);
        Assert.Contains(ToolInput.AllowBuildHint, none, StringComparison.Ordinal);
        Assert.Empty(host.Started);
    }

    [Fact]
    public async Task ARunThatEndsInTimeIsComparedWithThePreviousRun()
    {
        // ArraySort only allocates more, which is a regression of its own; LinqOrder is slower and allocates more.
        var host = new FakeBenchmarkHost(OneProject) { Finish = _ => [Result("ArraySort", 100, allocated: 32), Result("LinqOrder", 300, allocated: 96)] };
        host.Runs.Add(RunOf("20261218-100000", 0, [Result("ArraySort", 100), Result("LinqOrder", 250, allocated: 64)]));
        await using var server = await McpTestServer.StartAsync([new BenchmarkToolProvider(host)], allowBuild: true);
        var agent = await server.ConnectAsync();
        var run = Assert.Single(await agent.ListToolsAsync(), tool => tool.Name == "benchmarks_run");
        Assert.False(run.ProtocolTool.Annotations!.ReadOnlyHint);

        var report = await agent.CallAsync("benchmarks_run", new { benchmarks = new[] { "SortingBenchmarks" }, job = "dry", memory = false });

        var request = Assert.Single(host.Started);
        Assert.Equal(Project, request.ProjectPath);
        Assert.Equal(["Shop.Bench.SortingBenchmarks.*"], request.Filters);
        Assert.Equal(BenchmarkJob.Dry, request.Job);
        Assert.False(request.Memory);
        Assert.False(report.GetProperty("running").GetBoolean());
        Assert.True(report.GetProperty("completed").GetBoolean());
        Assert.Equal("20261218-100000", report.Str("comparedWith"));
        Assert.Equal("previous", report.Str("comparison"));
        Assert.Equal(1, report.GetProperty("slower").GetInt32());
        Assert.Equal(2, report.GetProperty("moreAllocations").GetInt32());
        var regressions = report.Items("regressions").ToArray();
        Assert.Equal(2, regressions.Length);
        Assert.Equal("SortingBenchmarks.ArraySort", regressions[0].Str("benchmark"));
        Assert.False(regressions[0].GetProperty("slower").GetBoolean());
        Assert.Equal("more", regressions[0].Str("allocation"));
        var regression = regressions[1];
        Assert.Equal("SortingBenchmarks.LinqOrder", regression.Str("benchmark"));
        Assert.True(regression.GetProperty("slower").GetBoolean());
        Assert.Equal(20, regression.Num("changePercent"));
        Assert.Equal("300.0 ns", regression.Str("mean"));
        Assert.Equal("250.0 ns", regression.Str("before"));
        Assert.Equal("more", regression.Str("allocation"));
        Assert.Equal("96 B", regression.Str("allocated"));
        Assert.Equal("64 B", regression.Str("allocatedBefore"));
        Assert.Equal("same", report.Items("results").First().Str("change"));
        var linq = report.Items("results").Last();
        Assert.Equal("slower", linq.Str("change"));
        Assert.True(linq.GetProperty("regression").GetBoolean());
        Assert.Equal(32, linq.Num("allocatedChangeBytes"));
    }

    [Fact]
    public async Task ALongRunReturnsItsIdAndIsReadOnceItEnds()
    {
        var host = new FakeBenchmarkHost(OneProject) { Warning = "The IDE's debugger is attached." };
        await using var server = await McpTestServer.StartAsync([new BenchmarkToolProvider(host)], allowBuild: true);
        var agent = await server.ConnectAsync();

        var started = await agent.CallAsync("benchmarks_run", new { benchmarks = new[] { "Cache.Get" }, waitSeconds = 0 });
        Assert.True(started.GetProperty("running").GetBoolean());
        var id = started.Str("runId");
        Assert.Contains(id, started.Str("note"), StringComparison.Ordinal);
        Assert.Contains("debugger", started.Str("note"), StringComparison.Ordinal);
        Assert.Equal(["Shop.Bench.Cache<*>.Get"], Assert.Single(host.Started).Filters);
        Assert.Contains("already running", await agent.FailAsync("benchmarks_run", new { waitSeconds = 0 }), StringComparison.Ordinal);

        var polled = await agent.CallAsync("benchmarks_results", new { runId = id });
        Assert.True(polled.GetProperty("running").GetBoolean());
        Assert.False(polled.TryGetProperty("results", out _));

        host.Complete([Result("Get", 42, type: "Cache<Int32>")]);
        var deadline = Stopwatch.StartNew();
        JsonElement read;
        do read = await agent.CallAsync("benchmarks_results", new { runId = id });
        while (read.GetProperty("running").GetBoolean() && deadline.Elapsed < TimeSpan.FromSeconds(10));
        Assert.False(read.GetProperty("running").GetBoolean());
        Assert.Equal("Cache<Int32>.Get", Assert.Single(read.Items("results")).Str("benchmark"));
        Assert.Equal("new", Assert.Single(read.Items("results")).Str("change"));
        Assert.Contains("no earlier run", read.Str("status"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResultsAreCappedAndSayWhereTheRestIs()
    {
        var host = new FakeBenchmarkHost(OneProject);
        var many = Enumerable.Range(0, 120).Select(index => Result("ArraySort", 100 + index, parameters: $"Size={index}")).ToArray();
        host.Runs.Add(RunOf("20261218-110000", 60 - 1, [.. many.Select(result => result with { MeanNs = result.MeanNs * 2 })]));
        host.Runs.Add(RunOf("20261218-100000", 0, many, pinned: true));
        await using var server = await McpTestServer.StartAsync([new BenchmarkToolProvider(host)], allowControl: false);
        var agent = await server.ConnectAsync();

        var page = await agent.CallAsync("benchmarks_results");
        Assert.Equal("20261218-110000", page.Str("runId"));
        Assert.Equal("baseline", page.Str("comparison"));
        Assert.Equal(120, page.GetProperty("total").GetInt32());
        Assert.Equal(50, page.Items("results").Count());
        Assert.Equal(50, page.GetProperty("nextOffset").GetInt32());
        Assert.Equal(50, page.Items("regressions").Count());
        Assert.Contains("Only results 1 to 50 of 120", page.Str("note"), StringComparison.Ordinal);
        Assert.Contains("Only the first 50 of 120 regressions", page.Str("note"), StringComparison.Ordinal);

        var last = await agent.CallAsync("benchmarks_results", new { offset = 100, limit = 500 });
        Assert.Equal(20, last.Items("results").Count());
        Assert.False(last.TryGetProperty("nextOffset", out _));
        Assert.Equal("previous", (await agent.CallAsync("benchmarks_results", new { compareWith = "previous", regressionsOnly = true, limit = 5 })).Str("comparison"));

        Assert.Contains("No run with id", await agent.FailAsync("benchmarks_results", new { runId = "19990101-000000" }), StringComparison.Ordinal);
        Assert.Contains("thresholdPercent", await agent.FailAsync("benchmarks_results", new { thresholdPercent = 0 }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRunRefusesWhatItCannotTellApart()
    {
        var host = new FakeBenchmarkHost(TwoProjects);
        await using var server = await McpTestServer.StartAsync([new BenchmarkToolProvider(host)], allowBuild: true);
        var agent = await server.ConnectAsync();

        Assert.Contains("waitSeconds is from 0 to 600", await agent.FailAsync("benchmarks_run", new { waitSeconds = 601 }), StringComparison.Ordinal);
        Assert.Contains("2 benchmark projects", await agent.FailAsync("benchmarks_run", new { waitSeconds = 0 }), StringComparison.Ordinal);
        Assert.Contains("more than one project", await agent.FailAsync("benchmarks_run", new { benchmarks = new[] { "Queries", "Cache" }, waitSeconds = 0 }), StringComparison.Ordinal);
        Assert.Contains("No benchmark class or method is named 'Sortign'", await agent.FailAsync("benchmarks_run", new { benchmarks = new[] { "Sortign" } }), StringComparison.Ordinal);
        Assert.Contains("No benchmark project is named", await agent.FailAsync("benchmarks_run", new { project = "Nope" }), StringComparison.Ordinal);
        Assert.Empty(host.Started);

        // A pattern needs the project said; with it, it goes to BenchmarkDotNet as written.
        await agent.CallAsync("benchmarks_run", new { project = "Data.Bench", benchmarks = new[] { "*Select*" }, waitSeconds = 0 });
        Assert.Equal(["*Select*"], Assert.Single(host.Started).Filters);
        Assert.Equal(OtherProject, host.Started[0].ProjectPath);
    }

    /// <summary>The benchmarks window as the tools see it: one run at a time, ended by the test or at once by <see cref="Finish"/>.</summary>
    private sealed class FakeBenchmarkHost(BenchmarkCatalog catalog) : IBenchmarkToolHost
    {
        private readonly object _gate = new();
        private TaskCompletionSource<BenchmarkRunRecord>? _pending;
        private StudioBenchmarkRequest? _request;
        private string? _running;

        /// <summary>Newest first.</summary>
        public List<BenchmarkRunRecord> Runs { get; } = [];
        public List<StudioBenchmarkRequest> Started { get; } = [];
        public Func<StudioBenchmarkRequest, IReadOnlyList<BenchmarkResult>>? Finish { get; init; }
        public string? Warning { get; init; }

        public Task<BenchmarkCatalog> GetBenchmarksAsync(CancellationToken cancellationToken) => Task.FromResult(catalog);

        public Task<StudioBenchmarkStart> StartAsync(StudioBenchmarkRequest request, bool saveDocuments, IProgress<StudioProgress>? progress, CancellationToken cancellationToken)
        {
            TaskCompletionSource<BenchmarkRunRecord> pending;
            string id;
            lock (_gate)
            {
                if (_running is not null) throw new InvalidOperationException("Benchmarks are already running. Wait for them to finish, or cancel them.");
                Started.Add(request);
                id = $"20261218-12000{Started.Count}";
                _running = id;
                _request = request;
                pending = _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            progress?.Report(new("// ***** BenchmarkRunner: Start   *****"));
            if (Finish is { } finish) Complete(finish(request));
            return Task.FromResult(new StudioBenchmarkStart(id, pending.Task, Warning));
        }

        public void Complete(IReadOnlyList<BenchmarkResult> results)
        {
            BenchmarkRunRecord record;
            TaskCompletionSource<BenchmarkRunRecord> pending;
            lock (_gate)
            {
                record = new(_running!, new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero), _request!.ProjectPath, _request.Filters, _request.Job, _request.Memory,
                    TimeSpan.FromSeconds(30), false, 0, results);
                Runs.Insert(0, record);
                _running = null;
                pending = _pending!;
            }
            pending.TrySetResult(record);
        }

        public Task<StudioBenchmarkHistory> GetHistoryAsync(CancellationToken cancellationToken)
        {
            lock (_gate) return Task.FromResult(new StudioBenchmarkHistory([.. Runs], _running, _running is null ? null : _request!.ProjectPath));
        }

        public Task<bool> CancelAsync(string runId, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
