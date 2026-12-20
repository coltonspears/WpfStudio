using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts;
using WpfStudio.Core.Benchmarks;

namespace WpfStudio.Mcp.Tools;

/// <summary>Benchmarks to run: --filter patterns of one project, with BenchmarkDotNet's job and the memory diagnoser.</summary>
public sealed record StudioBenchmarkRequest(string ProjectPath, IReadOnlyList<string> Filters, BenchmarkJob Job = BenchmarkJob.Short, bool Memory = true);

/// <summary>A run that started.</summary>
/// <param name="Completion">Ends with the run as the history keeps it, once it is in the history. It does not fault: a run that failed ends with a record whose note says why.</param>
/// <param name="Warning">What the user would have been warned of before the run, such as the IDE's debugger being attached.</param>
public sealed record StudioBenchmarkStart(string RunId, Task<BenchmarkRunRecord> Completion, string? Warning = null);

/// <summary>The solution's benchmark history and the run going on.</summary>
/// <param name="Runs">Newest first.</param>
/// <param name="RunningId">The id of the run going on; null when none is.</param>
public sealed record StudioBenchmarkHistory(IReadOnlyList<BenchmarkRunRecord> Runs, string? RunningId = null, string? RunningProject = null, DateTimeOffset? RunningSince = null);

/// <summary>The IDE's benchmarks window. Every member may be called from any thread.</summary>
public interface IBenchmarkToolHost
{
    /// <summary>The solution's benchmarks as the window lists them, found in the source without a build.</summary>
    Task<BenchmarkCatalog> GetBenchmarksAsync(CancellationToken cancellationToken);
    /// <summary>
    /// Starts a run as the window's Run buttons do, its output in the Output pane, and returns once it started. The run goes on
    /// whatever happens to the token after that.
    /// </summary>
    /// <param name="saveDocuments">The user lets tools save open documents; without it the run is refused while one has unsaved edits.</param>
    /// <param name="progress">Told the latest line of output while the run goes on.</param>
    /// <exception cref="InvalidOperationException">A run or another operation is going on, the project turns optimisation off, or documents are unsaved; the message says which.</exception>
    Task<StudioBenchmarkStart> StartAsync(StudioBenchmarkRequest request, bool saveDocuments, IProgress<StudioProgress>? progress, CancellationToken cancellationToken);
    /// <summary>The runs the history keeps for the solution, and the run going on.</summary>
    Task<StudioBenchmarkHistory> GetHistoryAsync(CancellationToken cancellationToken);
    /// <summary>Stops the run with this id. False when it is not going on.</summary>
    Task<bool> CancelAsync(string runId, CancellationToken cancellationToken);
}

public sealed record BenchmarkProjectRow(string Project, string Path, bool Restored, int Classes, int Methods);

/// <param name="Filter">The --filter pattern that runs this method alone.</param>
/// <param name="Parameters">[Params] and the like of its class: "Size = 10, 1_000", "Seed from Seeds".</param>
/// <param name="Arguments">The method's parameters, filled by [Arguments] or [ArgumentsSource].</param>
/// <param name="Problem">Why BenchmarkDotNet would refuse its class.</param>
public sealed record BenchmarkRow(string Project, string Class, string Method, string Filter, bool Baseline = false, string? Description = null, IReadOnlyList<string>? Parameters = null,
    IReadOnlyList<string>? Arguments = null, IReadOnlyList<string>? Categories = null, bool MemoryDiagnoser = false, string? Path = null, int? Line = null, string? Problem = null);

/// <param name="Total">Benchmark methods matching the filters, of which <paramref name="Benchmarks"/> is one page.</param>
public sealed record BenchmarkListResult(IReadOnlyList<BenchmarkProjectRow> Projects, int Total, IReadOnlyList<BenchmarkRow> Benchmarks, int? NextOffset = null, string? Note = null);

/// <summary>One measured benchmark, and how it changed against the run it is compared with.</summary>
/// <param name="Mean">The mean in BenchmarkDotNet's units ("1.234 μs"); MeanNs is the same in nanoseconds.</param>
/// <param name="ErrorNs">Half the 99.9% confidence interval of the mean.</param>
/// <param name="Ratio">The mean divided by its class's baseline's.</param>
/// <param name="Change">slower, faster or same beyond the threshold and both runs' error; new when the other run did not measure it; unknown when one of them has no mean.</param>
/// <param name="ChangePercent">The mean's change in percent.</param>
/// <param name="Allocation">more, less or none: any change of the bytes allocated per operation.</param>
public sealed record BenchmarkResultRow(string Benchmark, string Job, string Mean, string? Parameters = null, double? MeanNs = null, double? ErrorNs = null, string? Allocated = null,
    double? AllocatedBytes = null, double? Ratio = null, BenchmarkChangeKind Change = BenchmarkChangeKind.Unknown, double? ChangePercent = null,
    BenchmarkAllocationChange Allocation = BenchmarkAllocationChange.None, double? AllocatedChangeBytes = null, bool Regression = false);

/// <summary>A benchmark that got slower or allocates more, beside what it was.</summary>
/// <param name="Before">Its mean in the run it is compared with.</param>
/// <param name="ChangePercent">The mean's change in percent.</param>
public sealed record BenchmarkRegressionRow(string Benchmark, string Mean, string Before, string? Parameters = null, double? ChangePercent = null, bool Slower = false,
    string? Allocated = null, string? AllocatedBefore = null, BenchmarkAllocationChange Allocation = BenchmarkAllocationChange.None);

/// <summary>A run and what it measured, compared with an earlier run.</summary>
/// <param name="Running">The run is still going on; ask again with its runId.</param>
/// <param name="ComparedWith">The id of the run it is compared with; null when there is none.</param>
/// <param name="Comparison">baseline (the run the user pinned) or previous (the latest earlier run of the same benchmarks).</param>
/// <param name="Regressions">Slower beyond the threshold and both runs' error, or allocating more; at most 50.</param>
/// <param name="Results">One page of what the run measured, in the report's order.</param>
/// <param name="NotRun">Benchmarks the other run measured that this one, though it chose them, did not.</param>
/// <param name="RunningId">Another run going on while this one is read.</param>
public sealed record BenchmarkRunReport(string RunId, bool Running, string Status, string? Project = null, string? StartedAt = null, BenchmarkJob? Job = null, bool? Memory = null,
    IReadOnlyList<string>? Filters = null, bool Completed = false, bool Cancelled = false, int? ExitCode = null, double? DurationSeconds = null, string? Runtime = null,
    string? BenchmarkDotNetVersion = null, string? ComparedWith = null, string? ComparedWithStartedAt = null, BenchmarkCompareMode? Comparison = null, double ThresholdPercent = 10,
    int Total = 0, int Slower = 0, int Faster = 0, int MoreAllocations = 0, IReadOnlyList<BenchmarkRegressionRow>? Regressions = null, IReadOnlyList<BenchmarkResultRow>? Results = null,
    int? NextOffset = null, IReadOnlyList<string>? NotRun = null, string? Problem = null, string? Note = null, string? RunningId = null);

/// <summary>BenchmarkDotNet benchmarks through the IDE's benchmarks window: listing them, running them and reading their results.</summary>
public sealed class BenchmarkToolProvider(IBenchmarkToolHost host) : IMcpToolProvider
{
    public string Id => "benchmarks";
    public string Title => "Benchmarks";
    public string Summary => "List the solution's BenchmarkDotNet benchmarks, run them in Release, and read their results against earlier runs, with regressions flagged.";

    public string Instructions =>
        """
        benchmarks_list finds the [Benchmark] methods in the source, without a build, with their parameters and baselines. benchmarks_run runs a project's benchmarks, or the classes and methods named, with dotnet run -c Release and BenchmarkDotNet's switches; the user watches the output and the results in the IDE. It waits up to waitSeconds and otherwise returns the run's id: benchmarks_results with that runId says whether it still runs and, once it ended, what it measured.
        A benchmark counts as slower only when its mean grew by more than the threshold and beyond both runs' error; allocations are compared on their own, and any increase is a regression. Each run is compared with the run the user pinned as baseline, or with the previous run of the same benchmarks.
        Job dry checks that benchmarks run at all in seconds; short (the default) gives rough numbers; medium and default take minutes per benchmark. benchmarks_run is offered only when the user allowed building and testing under Settings > Agents.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new BenchmarkTools(host, options));
}

internal sealed class BenchmarkTools(IBenchmarkToolHost host, StudioMcpOptions options)
{
    /// <summary>The longest a call waits for a run.</summary>
    internal const int MaximumWaitSeconds = 600;
    private const int MaximumRegressions = 50, MaximumNotRun = 20, MaximumRows = 200, MaximumList = 500;

    [McpServerTool(Name = "benchmarks_list", Title = "List the solution's benchmarks", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the BenchmarkDotNet benchmarks of the open solution as the IDE's benchmarks window has them: the projects that reference BenchmarkDotNet, and for each [Benchmark] method its class, the --filter pattern that runs it alone, whether it is its class's baseline, its class's [Params] and similar members with their values as written, its [Arguments], categories, file and line, and why BenchmarkDotNet would refuse its class (sealed, not public, generic without [GenericTypeArguments]). They are found in the source, so no build is needed. Filter by project or text, and page.")]
    public async Task<BenchmarkListResult> List(
        [Description("Only benchmarks of this project: its name or its path.")] string? project = null,
        [Description("Only benchmarks whose Class.Method contains this text.")] string? text = null,
        [Description("Skip this many benchmarks; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many benchmarks, 1 to 500.")] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var catalog = await host.GetBenchmarksAsync(cancellationToken).ConfigureAwait(false);
        string? projectPath = string.IsNullOrWhiteSpace(project) ? null : ProjectOf(catalog, project.Trim());
        var rows = catalog.Classes.Where(entry => projectPath is null || ToolInput.SamePath(entry.ProjectPath, projectPath))
            .SelectMany(entry => entry.Methods.Select(method => (Class: entry, Method: method)))
            .Where(pair => string.IsNullOrWhiteSpace(text) || $"{BenchmarkCatalogQuery.DisplayName(pair.Class)}.{pair.Method.Name}".Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(pair => Row(pair.Class, pair.Method)).ToArray();
        var (page, next) = ToolInput.Page(rows, offset, limit, MaximumList);
        var projects = catalog.Projects.Where(entry => projectPath is null || ToolInput.SamePath(entry.ProjectPath, projectPath)).Select(entry =>
        {
            var classes = BenchmarkCatalogQuery.ClassesOf(catalog, entry.ProjectPath);
            return new BenchmarkProjectRow(entry.Name, entry.ProjectPath, entry.Restored, classes.Count, classes.Sum(c => c.Methods.Count));
        }).ToArray();
        string? note = catalog.Projects.Count == 0 ? catalog.Status ?? "No project of this solution references BenchmarkDotNet."
            : rows.Length == 0 && catalog.Classes.Count > 0 ? "No benchmark matches these filters."
            : catalog.Truncated ? catalog.Status
            : projects.Any(p => !p.Restored) ? "A project that is not restored lists no benchmarks; build or restore it, then list again."
            : catalog.Status;
        return new(projects, rows.Length, page, next, note);
    }

    [McpServerTool(Name = "benchmarks_run", Title = "Run benchmarks", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Build)]
    [Description("Runs BenchmarkDotNet benchmarks of one project through the IDE's benchmarks window, where the user sees the same run: dotnet run -c Release with --filter, --job, --memory and the JSON exporter, its output in the Output pane. Name classes or methods as benchmarks_list prints them, or give --filter patterns with * and ?; with none, every benchmark of the project runs. Unsaved documents are saved first when the user turned on 'Agents may save open documents'; otherwise the run is refused while a document has unsaved edits. It is refused, not queued, while another run, build or launch is going on, and when the project turns optimisation off for Release. It waits up to waitSeconds and returns what was measured, compared with the pinned baseline or the previous run, with regressions flagged; a run that takes longer goes on, and benchmarks_results with the returned runId reads it later. Cancelling the call while it waits stops the run.")]
    public async Task<BenchmarkRunReport> Run(
        [Description("The benchmark project: its name or path. Needed when the solution has several and the benchmarks named do not say which.")] string? project = null,
        [Description("Classes (SortingBenchmarks or Shop.Bench.SortingBenchmarks), methods as Class.Method, or --filter patterns such as *Sort*. Leave out to run every benchmark of the project.")] string[]? benchmarks = null,
        [Description("BenchmarkDotNet's job: dry checks that the benchmarks run, in seconds; short (the default) measures roughly; medium and default measure properly and take minutes per benchmark.")] BenchmarkJob job = BenchmarkJob.Short,
        [Description("Measure allocations with the memory diagnoser (--memory).")] bool memory = true,
        [Description("How long to wait for the run to end, 0 to 600 seconds. A longer run goes on in the IDE; benchmarks_results with its runId reads it.")] int waitSeconds = 120,
        [Description("The regression threshold in percent, 1 to 100: a mean must grow by more than this, and beyond both runs' error, to count as slower.")] double thresholdPercent = 10,
        [Description("At most this many results, 1 to 200. benchmarks_results pages through the rest.")] int maxResults = 50,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (waitSeconds is < 0 or > MaximumWaitSeconds) throw new McpException($"waitSeconds is from 0 to {MaximumWaitSeconds}.");
        var threshold = Threshold(thresholdPercent);
        var catalog = await host.GetBenchmarksAsync(cancellationToken).ConfigureAwait(false);
        var request = Choose(catalog, project, benchmarks, job, memory);
        StudioBenchmarkStart? started = null;
        var finished = await ToolInput.WithProgressAsync(async narration =>
        {
            started = await host.StartAsync(request, options.AllowSaveDocuments, narration, CancellationToken.None).ConfigureAwait(false);
            if (waitSeconds == 0) return null;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var delay = Task.Delay(TimeSpan.FromSeconds(waitSeconds), stop.Token);
            var first = await Task.WhenAny(started.Completion, delay).ConfigureAwait(false);
            await stop.CancelAsync().ConfigureAwait(false);
            return first == started.Completion ? await started.Completion.ConfigureAwait(false) : null;
        }, progress, "Benchmarks", cancellationToken).ConfigureAwait(false);
        if (finished is null && started is not null && cancellationToken.IsCancellationRequested)
        {
            await host.CancelAsync(started.RunId, CancellationToken.None).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        var start = started!;
        if (finished is null)
            return new(start.RunId, true, waitSeconds == 0 ? "The benchmarks started." : $"The benchmarks are still running after {waitSeconds} s.", ProjectName(request.ProjectPath),
                Job: request.Job, Memory: request.Memory, Filters: request.Filters, ThresholdPercent: thresholdPercent,
                Note: Join($"The run goes on in the IDE. Call benchmarks_results with runId \"{start.RunId}\" in a while to read it.", start.Warning));
        var history = await host.GetHistoryAsync(cancellationToken).ConfigureAwait(false);
        var runs = history.Runs.Any(run => run.Id == finished.Id) ? history.Runs : [finished, .. history.Runs];
        return Report(finished, runs, null, threshold, regressionsOnly: false, 0, maxResults, history.RunningId, start.Warning);
    }

    [McpServerTool(Name = "benchmarks_results", Title = "Benchmark results", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads a benchmark run from the IDE's history, whoever ran it: the latest, the latest of a project, or the one with runId (as benchmarks_run returns it). While that run is still going on, running is true and nothing is measured yet: call again later. A run that ended gives each benchmark's mean, error, allocations and ratio to its baseline, compared with the run the user pinned as baseline or the previous run of the same benchmarks: slower or faster only beyond the threshold and both runs' error, and allocation changes on their own. Regressions are listed apart; page through the rest.")]
    public async Task<BenchmarkRunReport> Results(
        [Description("The run's id, as benchmarks_run returned it. Leave out for the latest run.")] string? runId = null,
        [Description("Without runId: the latest run of this project, by name or path.")] string? project = null,
        [Description("Compare with the baseline the user pinned or the previous run. Leave out for the pinned baseline when the project has one, else the previous run.")] BenchmarkCompareMode? compareWith = null,
        [Description("The regression threshold in percent, 1 to 100.")] double thresholdPercent = 10,
        [Description("List only the regressions in results.")] bool regressionsOnly = false,
        [Description("Skip this many results; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many results, 1 to 200.")] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var threshold = Threshold(thresholdPercent);
        var history = await host.GetHistoryAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(runId))
        {
            var id = runId.Trim();
            if (id == history.RunningId) return Running(history, thresholdPercent);
            var run = history.Runs.FirstOrDefault(candidate => candidate.Id == id)
                ?? throw new McpException($"No run with id '{id}' is in this solution's benchmark history; it keeps the last {BenchmarkHistory.PerBenchmark} results of each benchmark. benchmarks_results without runId reads the latest run.");
            return Report(run, history.Runs, compareWith, threshold, regressionsOnly, offset, limit, history.RunningId, null);
        }
        var runs = history.Runs;
        if (!string.IsNullOrWhiteSpace(project))
        {
            var wanted = project.Trim();
            runs = [.. runs.Where(run => ToolInput.SamePath(run.ProjectPath, wanted) || ProjectName(run.ProjectPath).Equals(wanted, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(run.ProjectPath).Equals(wanted, StringComparison.OrdinalIgnoreCase))];
        }
        if (runs.Count > 0) return Report(runs[0], history.Runs, compareWith, threshold, regressionsOnly, offset, limit, history.RunningId, null);
        if (history.RunningId is not null) return Running(history, thresholdPercent);
        throw new McpException((string.IsNullOrWhiteSpace(project) ? "No benchmarks have run in this solution yet. " : $"No run of '{project.Trim()}' is in this solution's benchmark history. ")
            + (options.Allows(McpAccess.Build) ? "benchmarks_run runs them." : "Ask the user to run them from Tools > Benchmarks. " + ToolInput.AllowBuildHint));
    }

    private static BenchmarkRunReport Running(StudioBenchmarkHistory history, double thresholdPercent) =>
        new(history.RunningId!, true, "The benchmarks are running.", history.RunningProject is null ? null : ProjectName(history.RunningProject),
            history.RunningSince is { } since ? ToolInput.Time(since) : null, ThresholdPercent: thresholdPercent,
            Note: "Nothing is measured until the run ends. Call benchmarks_results with this runId again in a while.");

    /// <summary>A run with its comparison: regressions apart, and one page of results.</summary>
    internal static BenchmarkRunReport Report(BenchmarkRunRecord run, IReadOnlyList<BenchmarkRunRecord> history, BenchmarkCompareMode? mode, double threshold, bool regressionsOnly, int offset, int limit,
        string? runningId, string? warning)
    {
        var chosen = mode ?? (BenchmarkHistory.BaselineOf(history, run.ProjectPath) is { } pinned && pinned.Id != run.Id ? BenchmarkCompareMode.Baseline : BenchmarkCompareMode.Previous);
        var comparison = BenchmarkComparer.Compare(run, history, chosen, threshold);
        var rows = run.Results.Select(result => ResultRow(result, comparison.Of(result))).ToArray();
        var regressions = comparison.Changes.Where(change => change.IsRegression && change.Now is not null).ToArray();
        var (page, next) = ToolInput.Page(regressionsOnly ? [.. rows.Where(row => row.Regression)] : rows, offset, limit, MaximumRows);
        var notRun = comparison.Changes.Where(change => change.Kind == BenchmarkChangeKind.Removed).Select(change => change.Key).ToArray();
        string status = run.Cancelled ? "The run was cancelled."
            : run.Results.Count == 0 ? "The run measured nothing."
            : comparison.Against is null ? $"Measured {run.Results.Count} benchmark{(run.Results.Count == 1 ? "" : "s")}; there is no earlier run to compare with."
            : $"Measured {run.Results.Count} benchmark{(run.Results.Count == 1 ? "" : "s")}: {comparison.Slower} slower, {comparison.Faster} faster and {comparison.MoreAllocations} allocating more than {(chosen == BenchmarkCompareMode.Baseline ? "the pinned baseline" : "the previous run")}.";
        string? cut = next is null ? null : $"Only results {offset + 1} to {offset + page.Count} of {(regressionsOnly ? regressions.Length : rows.Length)} are listed; offset {next} gives the next page.";
        string? most = regressions.Length > MaximumRegressions ? $"Only the first {MaximumRegressions} of {regressions.Length} regressions are listed; regressionsOnly pages through them all." : null;
        string? missing = mode == BenchmarkCompareMode.Baseline && comparison.Against is null ? "The project has no pinned baseline; pin a run in Tools > Benchmarks to compare with it." : null;
        string? other = runningId is not null && runningId != run.Id ? $"Another run, {runningId}, is going on." : null;
        return new(run.Id, false, status, ProjectName(run.ProjectPath), ToolInput.Time(run.StartedAt), run.Job, run.Memory, run.Filters, run.Completed, run.Cancelled, run.ExitCode,
            Math.Round(run.Duration.TotalSeconds, 1), run.Runtime, run.BenchmarkDotNetVersion, comparison.Against?.Id, comparison.Against is { } against ? ToolInput.Time(against.StartedAt) : null,
            comparison.Against is null ? null : chosen, Math.Round(threshold * 100, 1), rows.Length, comparison.Slower, comparison.Faster, comparison.MoreAllocations,
            regressions.Length == 0 ? null : [.. regressions.Take(MaximumRegressions).Select(RegressionRow)], page, next,
            notRun.Length == 0 ? null : [.. notRun.Take(MaximumNotRun)], ToolInput.Clip(run.Note, 2000), Join(warning, cut, most, missing, other), runningId);
    }

    private static BenchmarkResultRow ResultRow(BenchmarkResult result, BenchmarkChange? change) => new(
        result.ShortName, result.Job, BenchmarkFormat.Time(result.MeanNs), result.Parameters.Length == 0 ? null : result.Parameters, Round(result.MeanNs), Round(result.ErrorNs),
        result.AllocatedBytes is null ? null : BenchmarkFormat.Size(result.AllocatedBytes), Round(result.AllocatedBytes), result.Ratio is { } ratio ? Math.Round(ratio, 2) : null,
        change?.Kind ?? BenchmarkChangeKind.New, Percent(change?.MeanChange), change?.Allocation ?? BenchmarkAllocationChange.None,
        Round(change?.AllocatedChange), change?.IsRegression ?? false);

    private static BenchmarkRegressionRow RegressionRow(BenchmarkChange change) => new(
        change.Now!.ShortName, BenchmarkFormat.Time(change.Now.MeanNs), BenchmarkFormat.Time(change.Before?.MeanNs), change.Now.Parameters.Length == 0 ? null : change.Now.Parameters,
        Percent(change.MeanChange), change.Kind == BenchmarkChangeKind.Slower,
        change.Allocation == BenchmarkAllocationChange.More ? BenchmarkFormat.Size(change.Now.AllocatedBytes) : null,
        change.Allocation == BenchmarkAllocationChange.More ? BenchmarkFormat.Size(change.Before?.AllocatedBytes) : null, change.Allocation);

    private static double? Percent(double? fraction) => fraction is { } value ? Math.Round(value * 100, 1) : null;

    private static BenchmarkRow Row(BenchmarkClassEntry entry, BenchmarkMethodEntry method) => new(
        Path.GetFileNameWithoutExtension(entry.ProjectPath), BenchmarkCatalogQuery.DisplayName(entry), method.Name, BenchmarkCatalogQuery.MethodFilter(entry, method), method.IsBaseline,
        method.Description, entry.Parameters is { Count: > 0 } parameters ? [.. parameters.Select(Describe)] : null,
        method.Arguments is { Count: > 0 } arguments ? [.. arguments] : null,
        (entry.Categories ?? []).Concat(method.Categories ?? []).Distinct(StringComparer.Ordinal).ToArray() is { Length: > 0 } categories ? categories : null,
        entry.MemoryDiagnoser, method.Path, method.Line, entry.Problem);

    private static string Describe(BenchmarkParameterEntry parameter) =>
        parameter.Values.Count > 0 ? $"{parameter.Name} = {string.Join(", ", parameter.Values)}" : $"{parameter.Name} from {parameter.Source ?? "a source"}";

    /// <summary>The project and filters the model asked for. Every name must match, so that a typo is not a run of nothing.</summary>
    internal static StudioBenchmarkRequest Choose(BenchmarkCatalog catalog, string? project, string[]? names, BenchmarkJob job, bool memory)
    {
        if (catalog.Projects.Count == 0) throw new McpException(catalog.Status ?? "No project of this solution references BenchmarkDotNet.");
        string? projectPath = string.IsNullOrWhiteSpace(project) ? null : ProjectOf(catalog, project.Trim());
        var given = (names ?? []).Select(name => (name ?? "").Trim()).Where(name => name.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        var filters = new List<string>();
        var projects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var patterns = new List<string>();
        foreach (var name in given)
        {
            if (name.IndexOfAny(['*', '?']) >= 0)
            {
                patterns.Add(name);
                continue;
            }
            var classes = catalog.Classes.Where(entry => (projectPath is null || ToolInput.SamePath(entry.ProjectPath, projectPath)) && IsClass(entry, name)).ToArray();
            if (classes.Length > 0)
            {
                foreach (var entry in classes)
                {
                    filters.AddRange(BenchmarkCatalogQuery.ClassFilters(catalog, entry));
                    projects.Add(entry.ProjectPath);
                }
                continue;
            }
            var dot = name.LastIndexOf('.');
            string method = name[(dot + 1)..], type = dot > 0 ? name[..dot] : "";
            var methods = catalog.Classes.Where(entry => (projectPath is null || ToolInput.SamePath(entry.ProjectPath, projectPath)) && (type.Length == 0 || IsClass(entry, type)))
                .SelectMany(entry => entry.Methods.Where(candidate => candidate.Name == method).Select(candidate => (Class: entry, Method: candidate))).ToArray();
            if (methods.Length == 0) throw new McpException($"No benchmark class or method is named '{name}'. benchmarks_list shows the names; a --filter pattern needs * or ?.");
            foreach (var (entry, candidate) in methods)
            {
                filters.Add(BenchmarkCatalogQuery.MethodFilter(entry, candidate));
                projects.Add(entry.ProjectPath);
            }
        }
        if (projects.Count > 1)
            throw new McpException($"These benchmarks are in more than one project ({string.Join(", ", projects.Select(ProjectName).Order(StringComparer.OrdinalIgnoreCase))}). Run one project at a time: say which with project.");
        projectPath ??= projects.FirstOrDefault() ?? (catalog.Projects.Count == 1 ? catalog.Projects[0].ProjectPath
            : throw new McpException($"This solution has {catalog.Projects.Count} benchmark projects ({string.Join(", ", catalog.Projects.Select(p => p.Name))}). Say which with project."));
        filters.AddRange(patterns);
        if (filters.Count == 0) filters.Add(BenchmarkFilter.Everything);
        return new(projectPath, [.. filters.Distinct(StringComparer.Ordinal)], job, memory);
    }

    private static string ProjectOf(BenchmarkCatalog catalog, string project) =>
        catalog.Projects.FirstOrDefault(entry => ToolInput.SamePath(entry.ProjectPath, project) || entry.Name.Equals(project, StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(entry.ProjectPath).Equals(project, StringComparison.OrdinalIgnoreCase))?.ProjectPath
        ?? throw new McpException(catalog.Projects.Count == 0 ? catalog.Status ?? "No project of this solution references BenchmarkDotNet."
            : $"No benchmark project is named '{project}'. The benchmark projects are: {string.Join(", ", catalog.Projects.Select(p => p.Name))}.");

    /// <summary>The class by its name with or without namespace and outer types; a generic one with or without its type arguments.</summary>
    private static bool IsClass(BenchmarkClassEntry entry, string wanted)
    {
        var written = Bare(BenchmarkCatalogQuery.DisplayName(entry));
        wanted = Bare(wanted);
        return wanted.Length > 0 && (written.Equals(wanted, StringComparison.Ordinal) || written.EndsWith("." + wanted, StringComparison.Ordinal));

        static string Bare(string name)
        {
            var text = new System.Text.StringBuilder(name.Length);
            int depth = 0;
            foreach (var character in name.Replace('+', '.'))
            {
                if (character == '<') depth++;
                else if (character == '>') depth = Math.Max(0, depth - 1);
                else if (depth == 0) text.Append(character);
            }
            return text.ToString();
        }
    }

    private static double Threshold(double percent) =>
        percent is >= 1 and <= 100 ? percent / 100 : throw new McpException("thresholdPercent is from 1 to 100.");

    private static double? Round(double? value) => value is { } number ? Math.Round(number, Math.Abs(number) < 10 ? 3 : 2) : null;

    private static string ProjectName(string path) => Path.GetFileNameWithoutExtension(path);

    private static string? Join(params string?[] parts)
    {
        var text = string.Join(" ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
        return text.Length == 0 ? null : text;
    }
}
