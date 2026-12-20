using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts;

namespace WpfStudio.Mcp.Tools;

public enum StudioTestOutcome { NotRun, Running, Passed, Skipped, Failed }

/// <summary>What one run of a test did. <paramref name="Case"/> tells the runs of a parameterized test apart; it is empty for a plain one.</summary>
public sealed record StudioTestResult(string Case, StudioTestOutcome Outcome, TimeSpan Duration, string Message, string StackTrace, string Output);

/// <summary>A test method and what it did when it last ran.</summary>
/// <param name="ClassName">The full name of its class.</param>
/// <param name="Path">Where it is declared, when the language service found it.</param>
/// <param name="Traits">Its traits as the Tests pane shows them ("Category: Slow"): xUnit Trait, NUnit Category and Property, MSTest TestCategory, TestProperty and Priority.</param>
public sealed record StudioTest(string ProjectPath, string ClassName, string Method, string? Path, int? Line, StudioTestOutcome Outcome, IReadOnlyList<StudioTestResult> Results, IReadOnlyList<string>? Traits = null);

/// <param name="Status">What the Tests pane says: the counts, or why there are no tests.</param>
public sealed record StudioTestCatalog(IReadOnlyList<StudioTest> Tests, bool Running, string Status);

/// <summary>Tests to run. What is null stands for all there are: a project, a class in it, or one method.</summary>
public sealed record StudioTestChoice(string? ProjectPath = null, string? ClassName = null, string? Method = null);

/// <param name="Completed">The tests ran. False when the build failed, the run was cancelled or it never started; <paramref name="Status"/> says which.</param>
/// <param name="Tests">The chosen tests with what they did; after a repeated run, what they did in its last run.</param>
/// <param name="BuildErrors">What the build reported when it failed, so that no test ran.</param>
/// <param name="Repeat">How often each test passed, when the tests ran more than once.</param>
public sealed record StudioTestRun(bool Completed, string Status, TimeSpan Duration, IReadOnlyList<StudioTest> Tests, IReadOnlyList<WorkspaceDiagnostic> BuildErrors, StudioTestRepeat? Repeat = null);

/// <summary>How often one test, or one case of it, passed when the same tests ran again and again.</summary>
/// <param name="Case">The case of a parameterized test; empty for a plain one.</param>
/// <param name="Runs">The runs that ended.</param>
/// <param name="FirstFailure">The message of its first failure; null when it never failed.</param>
/// <param name="FirstFailedRun">The run of that failure, counted from 1; 0 when it never failed.</param>
public sealed record StudioTestPassCount(string ProjectPath, string ClassName, string Method, string Case, int Runs, int Passed, int Failed, int Skipped, string? FirstFailure, int FirstFailedRun);

/// <summary>The same tests run again and again after one build.</summary>
/// <param name="Requested">The runs asked for.</param>
/// <param name="Runs">The runs that ended; fewer when it stopped at a failure or was cancelled.</param>
/// <param name="FailedRun">The first run in which a test failed, counted from 1; 0 when none did.</param>
/// <param name="Tests">Each test's pass count, the lowest pass rate first.</param>
public sealed record StudioTestRepeat(int Requested, int Runs, int FailedRun, IReadOnlyList<StudioTestPassCount> Tests);

/// <summary>The IDE's Tests pane. Every member may be called from any thread.</summary>
public interface ITestsHost
{
    /// <summary>The solution's tests as the Tests pane lists them, read anew when sources changed.</summary>
    Task<StudioTestCatalog> GetTestsAsync(CancellationToken cancellationToken);
    /// <summary>Builds what is needed and runs the chosen tests through the Tests pane; returns when the run ended.</summary>
    /// <exception cref="InvalidOperationException">Another operation holds the workspace, or nothing can run; the message says which.</exception>
    /// <param name="saveDocuments">The user lets tools save open documents; without it the run is refused while one has unsaved edits.</param>
    Task<StudioTestRun> RunAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken cancellationToken);

    /// <summary>
    /// Builds once and runs the chosen tests <paramref name="repeat"/> times through the Tests pane, stopping after the first run in which a
    /// test failed when <paramref name="stopOnFailure"/>; returns when the runs ended, with each test's pass count in <see cref="StudioTestRun.Repeat"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">As for <see cref="RunAsync"/>.</exception>
    Task<StudioTestRun> RunRepeatedAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, int repeat, bool stopOnFailure, bool saveDocuments, IProgress<StudioProgress> progress,
        CancellationToken cancellationToken);

    /// <summary>Stops the test run. False when none was running.</summary>
    Task<bool> CancelAsync(CancellationToken cancellationToken);
}

/// <param name="Project">The test project's name.</param>
/// <param name="Path">Full path of the file the test is declared in.</param>
/// <param name="Line">1-based.</param>
/// <param name="Traits">Its traits, as "Name: Value".</param>
public sealed record TestRow(string Project, string ClassName, string Method, StudioTestOutcome Outcome, string? Path = null, int? Line = null, IReadOnlyList<string>? Traits = null);

/// <param name="Total">Tests matching the filters, of which <paramref name="Tests"/> is one page.</param>
public sealed record TestList(int Total, int Passed, int Failed, int Skipped, int NotRun, bool Running, IReadOnlyList<TestRow> Tests, int? NextOffset = null, string? Note = null);

/// <param name="Case">The arguments of one run of a parameterized test.</param>
/// <param name="Stack">The first lines of the stack trace; tests_results with test has all of it.</param>
public sealed record TestFailure(string Project, string ClassName, string Method, string? Case = null, string? Message = null, string? Stack = null, string? Path = null, int? Line = null);

/// <param name="Completed">The tests ran to the end. False when the build failed, the run was cancelled, or it is still running because wait was false.</param>
/// <param name="Total">Results of the chosen tests; a parameterized test counts once per case. After a repeated run, those of its last run.</param>
/// <param name="BuildErrors">Why no test ran, when the build before the run failed.</param>
/// <param name="Runs">With repeat: the runs that ended.</param>
/// <param name="FailedRun">With repeat: the first run in which a test failed.</param>
/// <param name="PassCounts">With repeat: how often each test passed, those that did not pass every time first.</param>
public sealed record TestRunOutcome(bool Completed, string Status, int Total, int Passed, int Failed, int Skipped, int NotRun, double DurationSeconds,
    IReadOnlyList<TestFailure> Failures, bool Truncated, IReadOnlyList<ProblemRow>? BuildErrors = null, string? Note = null, int? Runs = null, int? FailedRun = null,
    IReadOnlyList<TestPassCount>? PassCounts = null);

/// <summary>How often a test, or one case of it, passed in a repeated run.</summary>
/// <param name="FirstFailure">The message of its first failure, shortened.</param>
/// <param name="FirstFailedRun">The run of that failure, counted from 1.</param>
public sealed record TestPassCount(string Project, string ClassName, string Method, int Passed, int Runs, string? Case = null, int Failed = 0, int Skipped = 0, string? FirstFailure = null,
    int? FirstFailedRun = null);

/// <param name="Output">What the test wrote, when asked for one test.</param>
public sealed record TestResultRow(string Project, string ClassName, string Method, StudioTestOutcome Outcome, double DurationMs, string? Case = null, string? Message = null, string? Stack = null, string? Output = null);

/// <param name="Running">A test run is going on; results arrive as tests finish.</param>
/// <param name="Total">Results matching the filters, of which <paramref name="Results"/> is one page.</param>
public sealed record TestResultPage(bool Running, string Status, int Total, int Passed, int Failed, int Skipped, IReadOnlyList<TestResultRow> Results, int? NextOffset = null, string? Note = null);

/// <summary>Listing and running the solution's tests through the IDE's Tests pane.</summary>
public sealed class TestsToolProvider(ITestsHost host) : IMcpToolProvider
{
    public string Id => "tests";
    public string Title => "Tests";
    public string Summary => "List the solution's xUnit, NUnit and MSTest tests, run all or some of them, and read what failed and why.";

    public string Instructions =>
        """
        tests_list knows the tests from the source, without a build, so a test you just wrote is there. tests_run builds what the chosen tests need, runs them with dotnet test and returns the failures; the user watches the same run in the Tests pane. After fixing, tests_run with failedOnly runs just what failed.
        tests_results reads what each test did when it last ran, whoever ran it, and with test set to Class.Method the whole message, stack trace and output of one.
        For a test that fails now and then, tests_run with repeat runs the same tests up to 100 times after one build and returns how often each passed; stopOnFailure false runs every time instead of stopping at the first failure.
        tests_run is offered only when the user allowed building and testing under Settings > Agents.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new TestsTools(host, options));
}

internal sealed class TestsTools(ITestsHost host, StudioMcpOptions options)
{
    private const int MaximumRepeat = 100;
    // The tests of a repeated run whose pass counts are returned, those that did not pass every time first.
    private const int MaximumPassCounts = 100;

    [McpServerTool(Name = "tests_list", Title = "List the solution's tests", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the test methods of the open solution as the IDE's Tests pane has them: project, class, method, the file and line of the declaration, its traits (\"Category: Slow\") and what each did when it last ran (passed, failed, skipped, not_run). They are found in the source, so no build is needed and a test written a moment ago is listed. Filter by project, class, text or outcome, and page. Use it to find the names tests_run takes.")]
    public async Task<TestList> List(
        [Description("Only tests of this test project: its name or its path.")] string? project = null,
        [Description("Only tests of this class: its name, with or without namespace (CartTests or Shop.Tests.CartTests).")] string? className = null,
        [Description("Only tests whose Class.Method contains this text.")] string? text = null,
        [Description("Only tests whose last outcome is this: passed, failed, skipped, not_run or running.")] StudioTestOutcome? outcome = null,
        [Description("Skip this many tests; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many tests, 1 to 500.")] int limit = 100,
        [Description("Only tests with this trait: \"Name: Value\" as listed, or a name alone (Category) for any value.")] string? trait = null,
        CancellationToken cancellationToken = default)
    {
        var catalog = await host.GetTestsAsync(cancellationToken).ConfigureAwait(false);
        string? projectPath = string.IsNullOrWhiteSpace(project) ? null : ProjectOf(catalog, project);
        var matching = catalog.Tests.Where(test =>
            (projectPath is null || ToolInput.SamePath(test.ProjectPath, projectPath))
            && (string.IsNullOrWhiteSpace(className) || IsClass(test.ClassName, className.Trim()))
            && (string.IsNullOrWhiteSpace(text) || $"{test.ClassName}.{test.Method}".Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
            && (outcome is null || test.Outcome == outcome)
            && (string.IsNullOrWhiteSpace(trait) || HasTrait(test, trait.Trim()))).ToArray();
        var (page, next) = ToolInput.Page(matching, offset, limit, 500);
        string? note = catalog.Tests.Count == 0 ? catalog.Status
            : matching.Length == 0 ? "No test matches these filters."
            : null;
        return new(matching.Length, Count(matching, StudioTestOutcome.Passed), Count(matching, StudioTestOutcome.Failed), Count(matching, StudioTestOutcome.Skipped), Count(matching, StudioTestOutcome.NotRun),
            catalog.Running, [.. page.Select(Row)], next, note);
    }

    [McpServerTool(Name = "tests_run", Title = "Run tests", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Build)]
    [Description("Runs tests of the open solution through the IDE's Tests pane, where the user sees the same run: all of them, or those of the given projects, classes or methods, or only those that failed last time. It builds what the tests need and runs them; unsaved documents are saved first when the user turned on 'Agents may save open documents', and otherwise the run is refused while a document has unsaved edits, naming them; nothing runs when that build fails, and the build's errors are returned instead. By default it waits for the end and returns the totals, the duration, and for each failed test its message and the first lines of its stack trace. It is refused, not queued, while another build, test run or launch is running. Cancelling the call stops the run; so does tests_cancel.")]
    public async Task<TestRunOutcome> Run(
        [Description("Run the tests of these test projects: names or paths. With classes or methods, it only narrows where those are looked for.")] string[]? projects = null,
        [Description("Run the tests of these classes: names with or without namespace.")] string[]? classes = null,
        [Description("Run these test methods: Class.Method, with or without namespace, as tests_list prints them. A bare method name runs every test of that name.")] string[]? methods = null,
        [Description("Of the chosen tests (all, when nothing else is given), run only those that failed when they last ran.")] bool failedOnly = false,
        [Description("Wait for the run to end. With false the call returns once the run has started, and tests_results says how it is going.")] bool wait = true,
        [Description("At most this many failed tests in the result, 1 to 100. tests_results has the rest.")] int maxFailures = 20,
        [Description("Run the chosen tests this many times, 1 to 100, after one build, to catch a test that fails now and then. Above 1 the answer has each test's pass count, those that did not pass every time first, and the failures of the last run.")] int repeat = 1,
        [Description("With repeat above 1: stop after the first run in which a test failed (true, as Run until failure does), or run every time to see how often each test passes (false).")] bool stopOnFailure = true,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (repeat is < 1 or > MaximumRepeat) throw new McpException($"repeat is from 1 to {MaximumRepeat}.");
        var catalog = await host.GetTestsAsync(cancellationToken).ConfigureAwait(false);
        var choices = Choices(catalog, projects, classes, methods);
        if (failedOnly && !catalog.Tests.Any(test => test.Outcome == StudioTestOutcome.Failed && choices.Any(choice => Covers(choice, test))))
            throw new McpException("None of the chosen tests failed when it last ran, so failedOnly has nothing to run. tests_results shows what each test did.");
        if (!wait)
        {
            // The run outlives this call, so it must not end with it. A refusal comes at once and is still this call's answer.
            var started = Start(new Progress<StudioProgress>(), CancellationToken.None);
            if (await Task.WhenAny(started, Task.Delay(TimeSpan.FromSeconds(2), cancellationToken)).ConfigureAwait(false) == started) return Outcome(await started.ConfigureAwait(false), maxFailures);
            _ = started.ContinueWith(static run => _ = run.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return new(false, "The tests are being built and run.", 0, 0, 0, 0, 0, 0, [], false, Note: "The run goes on in the IDE. tests_results says how far it is and what failed; tests_cancel stops it.");
        }
        var run = await ToolInput.WithProgressAsync(narration => Start(narration, cancellationToken), progress, "Tests", cancellationToken).ConfigureAwait(false);
        return Outcome(run, maxFailures);

        Task<StudioTestRun> Start(IProgress<StudioProgress> narration, CancellationToken token) => repeat > 1
            ? host.RunRepeatedAsync(choices, failedOnly, repeat, stopOnFailure, options.AllowSaveDocuments, narration, token)
            : host.RunAsync(choices, failedOnly, options.AllowSaveDocuments, narration, token);
    }

    [McpServerTool(Name = "tests_results", Title = "Results of the last test run", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads what the tests did when they last ran, as the IDE's Tests pane shows it, whether you or the user ran them: outcome and duration of each, failures first, with the message of a failed one. Filter by outcome, class or text, and page. Give test (Class.Method) to get everything about one test: the whole message, its stack trace and what it wrote to the output. While a run is going on, running is true and the results so far are returned.")]
    public async Task<TestResultPage> Results(
        [Description("One test, as Class.Method with or without namespace: returns its full message, stack trace and output.")] string? test = null,
        [Description("Only results with this outcome: failed, passed or skipped.")] StudioTestOutcome? outcome = null,
        [Description("Only results of this class: its name, with or without namespace.")] string? className = null,
        [Description("Only results whose Class.Method or message contains this text.")] string? text = null,
        [Description("Skip this many results; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many results, 1 to 200.")] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var catalog = await host.GetTestsAsync(cancellationToken).ConfigureAwait(false);
        bool one = !string.IsNullOrWhiteSpace(test);
        var tests = one ? Methods(catalog.Tests, test!.Trim()) : catalog.Tests;
        if (one && tests.Count == 0) throw new McpException($"No test is named '{test!.Trim()}'. Name it as Class.Method; tests_list shows the names.");
        var matching = tests.SelectMany(t => t.Results.Select(result => (Test: t, Result: result))).Where(row =>
                row.Result.Outcome is StudioTestOutcome.Passed or StudioTestOutcome.Failed or StudioTestOutcome.Skipped
                && (outcome is null || row.Result.Outcome == outcome)
                && (string.IsNullOrWhiteSpace(className) || IsClass(row.Test.ClassName, className.Trim()))
                && (string.IsNullOrWhiteSpace(text) || $"{row.Test.ClassName}.{row.Test.Method}".Contains(text.Trim(), StringComparison.OrdinalIgnoreCase) || row.Result.Message.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(row => (int)row.Result.Outcome).ThenBy(row => row.Test.ClassName, StringComparer.Ordinal).ThenBy(row => row.Test.Method, StringComparer.Ordinal).ThenBy(row => row.Result.Case, StringComparer.Ordinal)
            .ToArray();
        var (page, next) = ToolInput.Page(matching, offset, limit, 200);
        string? note = matching.Length > 0 ? null
            : one ? "This test has not run in this session. tests_run runs it."
            : tests.All(t => t.Results.Count == 0) ? "No test has run in this session. " + (options.Allows(McpAccess.Build) ? "tests_run runs them." : "You cannot run them: " + ToolInput.AllowBuildHint)
            : "No result matches these filters.";
        return new(catalog.Running, catalog.Status, matching.Length, matching.Count(r => r.Result.Outcome == StudioTestOutcome.Passed), matching.Count(r => r.Result.Outcome == StudioTestOutcome.Failed),
            matching.Count(r => r.Result.Outcome == StudioTestOutcome.Skipped),
            [.. page.Select(row => new TestResultRow(ProjectName(row.Test.ProjectPath), row.Test.ClassName, row.Test.Method, row.Result.Outcome, Math.Round(row.Result.Duration.TotalMilliseconds, 1),
                Empty(row.Result.Case), ToolInput.Clip(Empty(row.Result.Message), one ? 20000 : 500),
                row.Result.Outcome != StudioTestOutcome.Failed ? null : ToolInput.FirstLines(row.Result.StackTrace, one ? 200 : 5),
                one ? ToolInput.Clip(Empty(row.Result.Output), 20000) : null))], next, note);
    }

    [McpServerTool(Name = "tests_cancel", Title = "Stop the test run", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Stops the test run that is going on in the IDE, including the build before it, whoever started it. Tests that already finished keep their results; tests_results shows them. Use it when a run hangs or is no longer needed.")]
    public async Task<Done> Cancel(CancellationToken cancellationToken) =>
        new(await host.CancelAsync(cancellationToken).ConfigureAwait(false) ? "The test run is being stopped." : "No test run was going on.");

    /// <summary>A test as tests_list and tests_affected show it.</summary>
    internal static TestRow Row(StudioTest test) => new(ProjectName(test.ProjectPath), test.ClassName, test.Method, test.Outcome, test.Path, test.Line, test.Traits is { Count: > 0 } traits ? [.. traits.Take(20)] : null);

    /// <summary>A trait by "Name: Value", or by its name alone for any value.</summary>
    private static bool HasTrait(StudioTest test, string wanted) => test.Traits is { } traits && traits.Any(trait =>
        trait.Equals(wanted, StringComparison.OrdinalIgnoreCase) || (!wanted.Contains(':') && trait.StartsWith(wanted + ":", StringComparison.OrdinalIgnoreCase)));

    internal static TestRunOutcome Outcome(StudioTestRun run, int maxFailures)
    {
        var results = run.Tests.SelectMany(test => test.Results.Select(result => (Test: test, Result: result))).ToArray();
        var failed = results.Where(row => row.Result.Outcome == StudioTestOutcome.Failed).ToArray();
        var shown = failed.Take(Math.Clamp(maxFailures, 1, 100)).Select(row => new TestFailure(ProjectName(row.Test.ProjectPath), row.Test.ClassName, row.Test.Method, Empty(row.Result.Case),
            ToolInput.Clip(Empty(row.Result.Message), 1000), ToolInput.FirstLines(row.Result.StackTrace, 8), row.Test.Path, row.Test.Line)).ToArray();
        var buildErrors = run.BuildErrors.Count == 0 ? null
            : ToolInput.MostSevereFirst(run.BuildErrors, d => d).Take(30).Select(d => ToolInput.Row(d)).ToArray();
        string? note = buildErrors is not null ? "The build failed, so no test ran. Fix the errors (build_run or problems_list show them all) and run again."
            : !run.Completed ? null
            : shown.Length < failed.Length ? $"{failed.Length - shown.Length} more failed tests are not shown. tests_results with outcome failed lists them all."
            : failed.Length > 0 ? "tests_results with test set to Class.Method has the whole message, stack trace and output of one test."
            : null;
        TestPassCount[]? counts = run.Repeat is { } repeat ? [.. repeat.Tests.Take(MaximumPassCounts).Select(test => new TestPassCount(ProjectName(test.ProjectPath), test.ClassName, test.Method,
            test.Passed, test.Runs, Empty(test.Case), test.Failed, test.Skipped, ToolInput.Clip(Empty(test.FirstFailure), 500), test.FirstFailedRun > 0 ? test.FirstFailedRun : null))] : null;
        if (run.Repeat is { } repeated && repeated.Tests.Count > MaximumPassCounts)
            note = (note is null ? "" : note + " ") + $"The pass counts of {repeated.Tests.Count - MaximumPassCounts} more tests, which passed more often, are not shown.";
        return new(run.Completed, run.Status, results.Length, results.Count(r => r.Result.Outcome == StudioTestOutcome.Passed), failed.Length, results.Count(r => r.Result.Outcome == StudioTestOutcome.Skipped),
            run.Tests.Count(test => test.Results.Count == 0), Math.Round(run.Duration.TotalSeconds, 1), shown, shown.Length < failed.Length, buildErrors, note,
            run.Repeat?.Runs, run.Repeat is { FailedRun: > 0 } stopped ? stopped.FailedRun : null, counts);
    }

    /// <summary>What to run, from the names a model gave. Every name must match something, so that a typo is not a run of nothing.</summary>
    private static IReadOnlyList<StudioTestChoice> Choices(StudioTestCatalog catalog, string[]? projects, string[]? classes, string[]? methods)
    {
        projects = Given(projects);
        classes = Given(classes);
        methods = Given(methods);
        if (projects.Length + classes.Length + methods.Length == 0) return [new()];
        if (catalog.Tests.Count == 0) throw new McpException($"The tests are not known, so none can be chosen by name: {catalog.Status} Call tests_run without projects, classes and methods to run them all.");
        var inProjects = projects.Select(project => ProjectOf(catalog, project)).ToArray();
        var pool = inProjects.Length == 0 ? catalog.Tests : [.. catalog.Tests.Where(test => inProjects.Any(path => ToolInput.SamePath(path, test.ProjectPath)))];
        if (classes.Length + methods.Length == 0) return [.. inProjects.Select(path => new StudioTestChoice(path))];
        var choices = new List<StudioTestChoice>();
        foreach (string name in classes)
        {
            var found = pool.Where(test => IsClass(test.ClassName, name)).Select(test => new StudioTestChoice(test.ProjectPath, test.ClassName)).Distinct().ToArray();
            if (found.Length == 0) throw new McpException($"No test class is named '{name}'{(inProjects.Length > 0 ? " in the given projects" : "")}. tests_list shows the classes.");
            choices.AddRange(found);
        }
        foreach (string name in methods)
        {
            var found = Methods(pool, name).Select(test => new StudioTestChoice(test.ProjectPath, test.ClassName, test.Method)).Distinct().ToArray();
            if (found.Length == 0) throw new McpException($"No test is named '{name}'{(inProjects.Length > 0 ? " in the given projects" : "")}. Name it as Class.Method; tests_list shows the names.");
            choices.AddRange(found);
        }
        return [.. choices.Distinct()];
    }

    private static string[] Given(string[]? names) => names is null ? [] : [.. names.Select(name => (name ?? "").Trim()).Where(name => name.Length > 0)];

    /// <summary>The tests a name stands for: Class.Method with as much of the namespace as was written, or every test of a bare method name.</summary>
    private static IReadOnlyList<StudioTest> Methods(IReadOnlyList<StudioTest> tests, string name)
    {
        int open = name.IndexOf('(');
        if (open > 0) name = name[..open];
        int dot = name.LastIndexOf('.');
        string method = name[(dot + 1)..];
        string? type = dot > 0 ? name[..dot] : null;
        return [.. tests.Where(test => test.Method == method && (type is null || IsClass(test.ClassName, type)))];
    }

    /// <summary>A class by its full name or by the end of it. Nested types are written with a plus by test adapters and with a dot by people.</summary>
    private static bool IsClass(string className, string wanted)
    {
        string written = className.Replace('+', '.');
        wanted = wanted.Replace('+', '.');
        return written.Equals(wanted, StringComparison.Ordinal) || written.EndsWith("." + wanted, StringComparison.Ordinal);
    }

    private static bool Covers(StudioTestChoice choice, StudioTest test) => (choice.ProjectPath is null || ToolInput.SamePath(choice.ProjectPath, test.ProjectPath))
        && (choice.ClassName is null || choice.ClassName == test.ClassName) && (choice.Method is null || choice.Method == test.Method);

    private static string ProjectOf(StudioTestCatalog catalog, string project)
    {
        string wanted = project.Trim();
        var paths = catalog.Tests.Select(test => test.ProjectPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var found = paths.Where(path => ProjectName(path).Equals(wanted, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).Equals(wanted, StringComparison.OrdinalIgnoreCase) || ToolInput.SamePath(path, wanted)).ToArray();
        return found.Length switch
        {
            1 => found[0],
            0 => throw new McpException(paths.Length == 0 ? $"No test project is known: {catalog.Status}" : $"No test project is named '{wanted}'. The projects with tests are: {string.Join(", ", paths.Select(ProjectName))}."),
            _ => throw new McpException($"{found.Length} test projects are named '{wanted}'. Pass the path of the one you mean: {string.Join(", ", found)}."),
        };
    }

    private static string ProjectName(string path) => Path.GetFileNameWithoutExtension(path);
    private static string? Empty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
    private static int Count(IEnumerable<StudioTest> tests, StudioTestOutcome outcome) => tests.Count(test => test.Outcome == outcome);
}
