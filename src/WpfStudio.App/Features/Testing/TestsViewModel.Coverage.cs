using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>
/// Runs with coverage. Each is an ordinary run of the same tests, whose results fill the list as any run does; while it lasts, every test
/// project's run also asks for coverage, and what each wrote is collected here for the coverage view to merge.
/// </summary>
public sealed partial class TestsViewModel
{
    /// <summary>What the test projects of one run with coverage wrote, in the order they ran.</summary>
    public sealed class CoverageCollection
    {
        public List<(string ProjectPath, TestCoverage Coverage)> Runs { get; } = [];
        /// <summary>Stopped before every project ran, so what was written is not the whole of it.</summary>
        public bool IsCancelled { get; internal set; }
    }

    // Set only while a run with coverage goes on; a plain run never sees it.
    private CoverageCollection? _coverage;

    /// <summary>Runs <paramref name="row"/>'s tests, or every test when there is no row, with coverage. Null when nothing ran.</summary>
    public Task<CoverageCollection?> RunWithCoverageAsync(TestNode? row) => CoveredAsync(row is null ? () => Everything : () => [KeyOf(row)]);

    public Task<CoverageCollection?> RunFailedWithCoverageAsync()
    {
        var failed = _all.SelectMany(project => project.Methods()).Where(test => test.Counts.Failed > 0).Select(KeyOf).ToArray();
        if (failed.Length == 0) { _host.ReportStatus("No test failed when they last ran"); return Task.FromResult<CoverageCollection?>(null); }
        return CoveredAsync(() => failed);
    }

    /// <summary>The test around <paramref name="line"/>, or every test in the file when the line is in none, with coverage.</summary>
    public Task<CoverageCollection?> RunAtWithCoverageAsync(string path, int line) => CoveredAsync(() =>
    {
        var inFile = _all.SelectMany(project => project.Methods()).Where(test => test.Entry is { } entry && entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray();
        var around = inFile.Where(test => test.Entry!.StartLine <= line && test.Entry.EndLine >= line).ToArray();
        return (around.Length > 0 ? around : inFile).Select(KeyOf).ToArray();
    });

    private async Task<CoverageCollection?> CoveredAsync(Func<IReadOnlyList<TestKey>> choose)
    {
        // A run that is already going on would take the request as its own.
        if (IsHostBusy || IsRunning) { _host.ReportStatus("Wait for the current workspace operation to finish"); return null; }
        var collection = new CoverageCollection();
        _coverage = collection;
        try { await RunAsync(choose, debug: false, default); }
        finally { if (ReferenceEquals(_coverage, collection)) _coverage = null; }
        return collection.Runs.Count == 0 ? null : collection;
    }

    private CoverageOptions? CoverageFor() => _coverage is null ? null : new();

    private void Collect(TestTarget target, TestRunResult result)
    {
        if (_coverage is not { } collection) return;
        collection.IsCancelled |= result.Cancelled;
        if (result.Coverage is { } coverage) collection.Runs.Add((target.Path, coverage));
    }
}
