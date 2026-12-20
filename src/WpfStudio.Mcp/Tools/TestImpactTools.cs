using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <summary>Which changes count, as the Tests pane's Run affected tests offers them.</summary>
public enum StudioAffectedBaseline
{
    /// <summary>Files saved since all tests, or the affected tests, last ran to the end; before such a run, what Git reports as changed.</summary>
    LastTestRun,
    /// <summary>Every file Git reports as changed since the last commit, staged or not, and new files.</summary>
    LastCommit,
}

/// <summary>
/// The tests the changes can affect, as Run affected tests works them out. <paramref name="Tests"/> name each test by project,
/// class and method. <paramref name="ChangedFiles"/> are the changes looked at, full paths; <paramref name="Narrowed"/> is false when the
/// search stopped narrowing and every test of the projects that depend on a change is listed. <paramref name="Status"/> says why nothing
/// is listed, or what limited the search, in the pane's words.
/// </summary>
public sealed record StudioAffectedTests(StudioAffectedBaseline Baseline, IReadOnlyList<StudioTestChoice> Tests, IReadOnlyList<string> ChangedFiles, int Projects, bool Narrowed, string? Status);

/// <summary>Run affected tests of the IDE's Tests pane, asked without running anything. Every member may be called from any thread.</summary>
public interface ITestImpactHost
{
    /// <summary>
    /// The tests the changes since <paramref name="baseline"/> can affect, with the files the editor holds unsaved counted as changed. Null
    /// <paramref name="baseline"/> means the one chosen in the Tests pane.
    /// </summary>
    /// <exception cref="InvalidOperationException">No solution is open, or the language service is not running; the message says which.</exception>
    Task<StudioAffectedTests> GetAffectedTestsAsync(StudioAffectedBaseline? baseline, CancellationToken cancellationToken);
}

/// <param name="Total">Affected tests, of which <paramref name="Tests"/> are the first.</param>
/// <param name="Projects">Test projects they are in.</param>
/// <param name="Changed">The changed files looked at, at most 50; <paramref name="ChangedFiles"/> counts them all.</param>
/// <param name="Narrowed">False when the search stopped narrowing by use and lists every test of the projects that depend on a change.</param>
/// <param name="Run">How running them went, when run was true.</param>
public sealed record AffectedTestList(string Baseline, int Total, int Projects, int ChangedFiles, bool Narrowed, IReadOnlyList<TestRow> Tests, IReadOnlyList<string> Changed,
    bool Truncated, TestRunOutcome? Run = null, string? Status = null, string? Note = null);

/// <summary>Which tests a change can affect, and running only those, as the Tests pane's Run affected tests does.</summary>
public sealed class TestImpactToolProvider(ITestImpactHost host, ITestsHost tests) : IMcpToolProvider
{
    public string Id => "test-impact";
    public string Title => "Affected tests";
    public string Summary => "Find the tests your changes can affect, as Run affected tests does, and run only those.";

    public string Instructions =>
        """
        tests_affected lists the tests that the changed files can affect: tests in a changed file, tests that use a type a changed file declares (directly or through other code), and tests of projects that depend on a project whose XAML, resources or project file changed. Unsaved edits count as changes. With run set to true it runs them through the Tests pane, as tests_run does, which needs the Build and test level. It is a quick check, not a proof: code reached through reflection, dependency injection by interface or names in strings is not seen.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new TestImpactTools(host, tests, options));
}

internal sealed class TestImpactTools(ITestImpactHost host, ITestsHost tests, StudioMcpOptions options)
{
    private const int MostChanged = 50;

    [McpServerTool(Name = "tests_affected", Title = "Tests your changes affect", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the tests that the changed files can affect, as the IDE's Run affected tests works them out with the language service: tests declared in a changed file, tests whose code uses a type a changed file declares (directly or through other code of the projects in between), and the tests of projects that depend on a project whose XAML, resources or project file changed. Files open with unsaved edits count as changed. since chooses the changes: last_test_run (files saved since all tests, or the affected tests, last ran to the end; before such a run, what Git reports) or last_commit (everything Git reports as changed); without it, what the Tests pane is set to. Each test comes with its file, line, traits and last outcome, and the changed files are listed. With run set to true the affected tests are run through the Tests pane, exactly as tests_run runs them, and the result has the totals and failures; that needs the Build and test level. Reading the list starts nothing; it is a quick check, not a proof.")]
    public async Task<AffectedTestList> Affected(
        [Description("Which changes count: last_test_run or last_commit. Leave out for what the Tests pane is set to.")] StudioAffectedBaseline? since = null,
        [Description("Also run the affected tests through the Tests pane, as tests_run does. Needs the Build and test level.")] bool run = false,
        [Description("At most this many tests in the list, 1 to 1000. Running runs them all.")] int max = 100,
        [Description("At most this many failed tests in the run's result, 1 to 100.")] int maxFailures = 20,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (run && !options.Allows(McpAccess.Build))
            throw new McpException("Running tests needs the Build and test level, which is off. Call tests_affected without run to list them. " + ToolInput.AllowBuildHint);
        var affected = await host.GetAffectedTestsAsync(since, cancellationToken).ConfigureAwait(false);
        var catalog = await tests.GetTestsAsync(cancellationToken).ConfigureAwait(false);
        var known = catalog.Tests.ToLookup(test => (test.ClassName, test.Method));
        var rows = affected.Tests.Select(choice => known[(choice.ClassName ?? "", choice.Method ?? "")].FirstOrDefault(test => ToolInput.SamePath(test.ProjectPath, choice.ProjectPath)) is { } test
                ? TestsTools.Row(test)
                : new TestRow(Path.GetFileNameWithoutExtension(choice.ProjectPath ?? ""), choice.ClassName ?? "", choice.Method ?? "", StudioTestOutcome.NotRun))
            .OrderBy(row => row.Project, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.ClassName, StringComparer.Ordinal).ThenBy(row => row.Method, StringComparer.Ordinal).ToArray();
        int most = Math.Clamp(max, 1, 1000);
        var changed = affected.ChangedFiles.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        string baseline = affected.Baseline == StudioAffectedBaseline.LastCommit ? "last_commit" : "last_test_run";
        TestRunOutcome? outcome = null;
        if (run && affected.Tests.Count > 0)
        {
            var started = await ToolInput.WithProgressAsync(narration => tests.RunAsync(affected.Tests, false, options.AllowSaveDocuments, narration, cancellationToken), progress, "Affected tests", cancellationToken).ConfigureAwait(false);
            outcome = TestsTools.Outcome(started, maxFailures);
        }
        string? note = affected.Tests.Count == 0
            ? (run ? "No test is affected, so nothing was run. " : "No test is affected. ") + (changed.Length == 0 ? "No change is known: tests_run runs all tests." : "")
            : rows.Length > most ? $"{rows.Length - most} more affected tests are not listed; raise max to see them." + (run ? " All of them were run." : "")
            : !run ? (options.Allows(McpAccess.Build) ? "Call again with run set to true to run them, or pass them to tests_run." : "You cannot run them: " + ToolInput.AllowBuildHint)
            : null;
        return new(baseline, rows.Length, affected.Projects, changed.Length, affected.Narrowed, [.. rows.Take(most)], [.. changed.Take(MostChanged)], rows.Length > most || changed.Length > MostChanged,
            outcome, ToolInput.Clip(affected.Status, 1000), note?.Trim());
    }
}
