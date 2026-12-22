namespace WpfStudio.Core.Benchmarks;

/// <summary>
/// The runs of benchmarks kept for one solution, newest first, in WpfStudio's profile and never in the repository. Each benchmark keeps
/// its last <see cref="PerBenchmark"/> results in each project and job: an older run loses the results beyond that, and goes once it has none left. A pinned
/// run is the baseline its project is compared with, and is kept whole however old it is; there is one per project.
/// </summary>
public sealed class BenchmarkHistory(string dataDirectory)
{
    /// <summary>The results kept of each benchmark.</summary>
    public const int PerBenchmark = 20;
    /// <summary>The runs kept at most, whatever they hold, so that a solution's file stays small.</summary>
    public const int MaximumRuns = 200;
    /// <summary>The results a run keeps at most; a run of a very large project keeps its first ones.</summary>
    public const int MaximumResultsPerRun = 2000;

    private readonly WorkspaceStateStore<BenchmarkRunRecord> _store = new("benchmarks", dataDirectory);

    /// <summary>The solution's runs, newest first.</summary>
    public async Task<IReadOnlyList<BenchmarkRunRecord>> LoadAsync(string workspacePath, CancellationToken cancellationToken = default) =>
        [.. (await _store.LoadAsync(workspacePath, cancellationToken).ConfigureAwait(false)).Where(run => run is { Id: not null, Results: not null, Filters: not null }).OrderByDescending(run => run.StartedAt)];

    /// <summary>Adds a run and writes the trimmed history; returns it, newest first.</summary>
    public async Task<IReadOnlyList<BenchmarkRunRecord>> AddAsync(string workspacePath, BenchmarkRunRecord run, CancellationToken cancellationToken = default)
    {
        var runs = Add(await LoadAsync(workspacePath, cancellationToken).ConfigureAwait(false), run);
        await _store.SaveAsync(workspacePath, runs, cancellationToken).ConfigureAwait(false);
        return runs;
    }

    /// <summary>Pins a run as its project's baseline, or unpins it with <paramref name="pinned"/> false. Returns the history.</summary>
    public async Task<IReadOnlyList<BenchmarkRunRecord>> PinAsync(string workspacePath, string runId, bool pinned, CancellationToken cancellationToken = default)
    {
        var runs = Pin(await LoadAsync(workspacePath, cancellationToken).ConfigureAwait(false), runId, pinned);
        await _store.SaveAsync(workspacePath, runs, cancellationToken).ConfigureAwait(false);
        return runs;
    }

    /// <summary>The history with <paramref name="run"/> added in front and trimmed to the limits.</summary>
    public static IReadOnlyList<BenchmarkRunRecord> Add(IReadOnlyList<BenchmarkRunRecord> runs, BenchmarkRunRecord run, int perBenchmark = PerBenchmark)
    {
        if (run.Results.Count > MaximumResultsPerRun) run = run with { Results = [.. run.Results.Take(MaximumResultsPerRun)] };
        var all = new List<BenchmarkRunRecord> { run };
        all.AddRange(runs.Where(other => other.Id != run.Id));
        all.Sort((a, b) => b.StartedAt.CompareTo(a.StartedAt));
        return Trim(all, perBenchmark);
    }

    /// <summary>The history with one run pinned, and any other pinned run of its project unpinned; or with it unpinned.</summary>
    public static IReadOnlyList<BenchmarkRunRecord> Pin(IReadOnlyList<BenchmarkRunRecord> runs, string runId, bool pinned)
    {
        var target = runs.FirstOrDefault(run => run.Id == runId) ?? throw new InvalidOperationException("That run is no longer in the history.");
        return [.. runs.Select(run => run.Id == runId ? run with { Pinned = pinned }
            : pinned && run.Pinned && string.Equals(run.ProjectPath, target.ProjectPath, StringComparison.OrdinalIgnoreCase) ? run with { Pinned = false }
            : run)];
    }

    /// <summary>The project's pinned run, if any.</summary>
    public static BenchmarkRunRecord? BaselineOf(IEnumerable<BenchmarkRunRecord> runs, string projectPath) =>
        runs.FirstOrDefault(run => run.Pinned && string.Equals(run.ProjectPath, projectPath, StringComparison.OrdinalIgnoreCase));

    /// <summary>The results of one benchmark across the history, oldest first, for its chart.</summary>
    public static IReadOnlyList<(BenchmarkRunRecord Run, BenchmarkResult Result)> Of(IEnumerable<BenchmarkRunRecord> runs, string key) =>
        [.. runs.SelectMany(run => run.Results.Where(result => result.Key == key).Take(1).Select(result => (run, result))).OrderBy(pair => pair.run.StartedAt)];

    /// <summary>
    /// The results of <paramref name="result"/>'s benchmark across the history, oldest first, for its chart: in each run, the result of its
    /// job, or the only one of that benchmark when the run measured it in one job.
    /// </summary>
    public static IReadOnlyList<(BenchmarkRunRecord Run, BenchmarkResult Result)> Of(IEnumerable<BenchmarkRunRecord> runs, BenchmarkResult result) =>
        [.. runs.SelectMany(run =>
            {
                var same = run.Results.Where(other => other.Key == result.Key).ToList();
                var chosen = same.FirstOrDefault(other => other.Job == result.Job) ?? (same.Count == 1 ? same[0] : null);
                return chosen is null ? [] : new[] { (run, chosen) };
            }).OrderBy(pair => pair.run.StartedAt)];

    private static IReadOnlyList<BenchmarkRunRecord> Trim(List<BenchmarkRunRecord> newestFirst, int perBenchmark)
    {
        // Counted for each project and job apart: one project's runs never push out another's results of a benchmark by the same name.
        var counts = new Dictionary<(string Project, string Key, string Job), int>();
        static (string, string, string) KeyOf(BenchmarkRunRecord run, BenchmarkResult result) => (run.ProjectPath.ToUpperInvariant(), result.Key, result.Job);
        // A baseline is kept whole, and its results count towards each benchmark's limit however old they are.
        foreach (var run in newestFirst.Where(run => run.Pinned))
            foreach (var result in run.Results) counts[KeyOf(run, result)] = counts.GetValueOrDefault(KeyOf(run, result)) + 1;
        var kept = new List<BenchmarkRunRecord>();
        foreach (var run in newestFirst)
        {
            if (run.Pinned)
            {
                kept.Add(run);
                continue;
            }
            var results = new List<BenchmarkResult>();
            foreach (var result in run.Results)
            {
                var key = KeyOf(run, result);
                var count = counts.GetValueOrDefault(key);
                if (count >= perBenchmark) continue;
                counts[key] = count + 1;
                results.Add(result);
            }
            // The newest run stays even when it measured nothing: it is the one being shown, and it says why.
            if (results.Count == 0 && kept.Count > 0) continue;
            kept.Add(results.Count == run.Results.Count ? run : run with { Results = results });
        }
        // Past the limit the oldest runs go, the pinned ones last.
        while (kept.Count > MaximumRuns && kept.FindLastIndex(run => !run.Pinned) is var last and > 0) kept.RemoveAt(last);
        return kept;
    }
}
