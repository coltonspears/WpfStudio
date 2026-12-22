namespace WpfStudio.Workspace.Testing;

/// <summary>
/// How one test, or one case of it, did across the runs of a repeated run.
/// </summary>
/// <param name="Runs">The runs that ended, in each of which the test should have passed.</param>
/// <param name="FirstFailure">What it said the first time it failed; null when it never did.</param>
/// <param name="FirstFailedRun">The run that first failure was in, counted from 1; 0 when it never failed.</param>
public sealed record TestRepeatLine(string ProjectPath, string ClassName, string Method, string Case, int Runs, int Passed, int Failed, int Skipped, TestResult? FirstFailure,
    int FirstFailedRun)
{
    /// <summary>Runs it has no result in, as when a test before it ended the test process.</summary>
    public int Missing => Math.Max(0, Runs - Passed - Failed - Skipped);
    public bool PassedEveryTime => Passed == Runs;
    public double PassRate => Runs == 0 ? 0 : (double)Passed / Runs;

    /// <summary>The class without its namespace, then the test and its case: "Orders.SavesTwice(n: 1)".</summary>
    public string Name
    {
        get
        {
            int dot = TestPlaylistFile.LastDot(ClassName);
            var type = ClassName[(dot + 1)..].Replace('+', '.');
            var test = Case.StartsWith('(') ? Method + Case : Case.Length > 0 ? Case : Method;
            return type.Length > 0 ? type + "." + test : test;
        }
    }

    /// <summary>As the flaky check lists it: "Orders.SavesTwice: passed 7 of 10".</summary>
    public string Text => $"{Name}: passed {Passed} of {Runs}";

    /// <summary>What the runs that did not pass did: "2 failed · 1 skipped, first failed in run 3".</summary>
    public string Detail => string.Join(" · ", new[] { (Failed, "failed"), (Skipped, "skipped"), (Missing, "without a result") }.Where(part => part.Item1 > 0).Select(part => $"{part.Item1} {part.Item2}"))
        + (FirstFailedRun > 0 ? $", first failed in run {FirstFailedRun}" : "");
}

/// <summary>
/// What each test did across the runs of a repeated run: Run until failure, or a flaky check. A run counts once it ended; one stopped
/// part-way is dropped with what it found, so that a test it did not get to is not counted against it. Not thread-safe: one run at a time
/// adds to it, from one thread.
/// </summary>
public sealed class TestRepeatTally
{
    private sealed class Counts(string projectPath, TestResult first)
    {
        public string ProjectPath { get; } = projectPath;
        public TestResult First { get; } = first;
        public int Passed, Failed, Skipped, FirstFailedRun;
        public TestResult? FirstFailure;
    }

    private readonly Dictionary<string, Counts> _tests = new(StringComparer.Ordinal);
    // The run going on: the worst result of each test, as when it ran for two frameworks.
    private readonly Dictionary<string, (string ProjectPath, TestResult Result)> _run = new(StringComparer.Ordinal);

    /// <summary>The runs that ended.</summary>
    public int Runs { get; private set; }
    /// <summary>The first run with a failed test, counted from 1; 0 while none has had one.</summary>
    public int FirstFailedRun { get; private set; }

    /// <summary>Takes in what the tests of <paramref name="projectPath"/> did in the run going on.</summary>
    public void Add(string projectPath, IEnumerable<TestResult> results)
    {
        foreach (var result in results)
        {
            var key = KeyOf(projectPath, result);
            if (!_run.TryGetValue(key, out var known) || result.Outcome > known.Result.Outcome) _run[key] = (projectPath, result);
        }
    }

    /// <summary>Ends the run going on. One that was stopped part-way is dropped.</summary>
    /// <returns>Whether a test failed in it.</returns>
    public bool EndRun(bool completed)
    {
        if (!completed)
        {
            _run.Clear();
            return false;
        }
        Runs++;
        bool failed = false;
        foreach (var (key, (projectPath, result)) in _run)
        {
            if (!_tests.TryGetValue(key, out var counts)) _tests[key] = counts = new(projectPath, result);
            switch (result.Outcome)
            {
                case TestOutcome.Passed:
                    counts.Passed++;
                    break;
                case TestOutcome.Skipped:
                    counts.Skipped++;
                    break;
                case TestOutcome.Failed:
                    counts.Failed++;
                    failed = true;
                    if (counts.FirstFailure is null)
                    {
                        counts.FirstFailure = result;
                        counts.FirstFailedRun = Runs;
                    }
                    break;
            }
        }
        _run.Clear();
        if (failed && FirstFailedRun == 0) FirstFailedRun = Runs;
        return failed;
    }

    /// <summary>Every test that had a result, the lowest pass rate first.</summary>
    public IReadOnlyList<TestRepeatLine> Lines() => [.. _tests.Values.Select(Line).OrderBy(line => line.PassRate).ThenBy(line => line.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(line => line.ProjectPath, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The tests that did not pass every time, the lowest pass rate first. One that was skipped every time never ran, and is not among them.</summary>
    public IReadOnlyList<TestRepeatLine> NotAlwaysPassed() => [.. Lines().Where(line => !line.PassedEveryTime && line.Skipped < line.Runs)];

    private TestRepeatLine Line(Counts counts) => new(counts.ProjectPath, counts.First.ClassName, counts.First.Method, counts.First.Case, Runs, counts.Passed, counts.Failed,
        counts.Skipped, counts.FirstFailure, counts.FirstFailedRun);

    private static string KeyOf(string projectPath, TestResult result) => string.Join('\n', projectPath.ToUpperInvariant(), result.ClassName, result.Method, result.Case);
}
