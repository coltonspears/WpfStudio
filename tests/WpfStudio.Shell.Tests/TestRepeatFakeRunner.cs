using System.Diagnostics;
using System.Xml.Linq;
using WpfStudio.App.Features.Testing;
using WpfStudio.Workspace;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Stands in for dotnet build and dotnet test through <see cref="BuildService.SubstituteProcesses"/>, so that no process starts: a build
/// succeeds, and a test run writes the results file dotnet test's trx logger writes, for the tests its filter names, each with what
/// <see cref="Outcome"/> says it did in that run. The runs are counted from 1 for each runner.
/// </summary>
internal sealed class TestRepeatFakeRunner(params string[] tests)
{
    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private readonly List<string[]> _asked = [];
    private int _builds, _runs;

    /// <summary>What a test did in a run; each passes unless this says otherwise.</summary>
    public Func<string, int, TestOutcome> Outcome { get; init; } = (_, _) => TestOutcome.Passed;
    /// <summary>The run that waits until it is stopped; 0 for none.</summary>
    public int WaitsInRun { get; init; }
    /// <summary>Set once the run that waits is waiting.</summary>
    public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Builds => Volatile.Read(ref _builds);
    public int Runs => Volatile.Read(ref _runs);

    /// <summary>The tests each run was asked for.</summary>
    public IReadOnlyList<string[]> Asked
    {
        get
        {
            lock (_asked) return [.. _asked];
        }
    }

    public IDisposable Substitute() => BuildService.SubstituteProcesses(RunAsync);

    private async Task<int> RunAsync(ProcessStartInfo start, Action<string, bool> line, CancellationToken cancellationToken)
    {
        var arguments = start.ArgumentList;
        if (arguments.Count == 0 || arguments[0] != "test")
        {
            Interlocked.Increment(ref _builds);
            return 0;
        }
        int run = Interlocked.Increment(ref _runs);
        int filter = arguments.IndexOf("--filter");
        var terms = filter < 0 ? null : arguments[filter + 1].Split('|');
        var chosen = tests.Where(test => terms is null || terms.Contains("FullyQualifiedName=" + test, StringComparer.Ordinal)).ToArray();
        lock (_asked) _asked.Add(chosen);
        if (run == WaitsInRun)
        {
            Waiting.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        var outcomes = chosen.Select(test => (Test: test, Outcome: Outcome(test, run))).ToArray();
        var directory = arguments[arguments.IndexOf("--results-directory") + 1];
        Directory.CreateDirectory(directory);
        var report = new XDocument(new XElement(Trx + "TestRun", new XElement(Trx + "Results", outcomes.Select(one => Result(one.Test, one.Outcome, run)))));
        await File.WriteAllTextAsync(Path.Combine(directory, "results.trx"), report.ToString(), CancellationToken.None);
        line($"Run {run}: {outcomes.Length} tests", false);
        return outcomes.Any(one => one.Outcome == TestOutcome.Failed) ? 1 : 0;
    }

    private static XElement Result(string test, TestOutcome outcome, int run)
    {
        var result = new XElement(Trx + "UnitTestResult", new XAttribute("testName", test),
            new XAttribute("outcome", outcome switch { TestOutcome.Failed => "Failed", TestOutcome.Skipped => "NotExecuted", _ => "Passed" }),
            new XAttribute("duration", "00:00:00.0100000"));
        if (outcome == TestOutcome.Failed)
            result.Add(new XElement(Trx + "Output", new XElement(Trx + "ErrorInfo",
                new XElement(Trx + "Message", $"{test} failed in run {run}"), new XElement(Trx + "StackTrace", $"at {test}() in CartTests.cs:line 9"))));
        return result;
    }
}

/// <summary>
/// A solution of one test project, Shop, with three tests, opened without the language service: the Tests pane knows the tests from a
/// first run of all of them, as it does on a machine where the language service is not running.
/// </summary>
internal static class TestRepeatShell
{
    public static readonly string[] Tests = ["Shop.CartTests.Adds", "Shop.CartTests.Saves", "Shop.OrderTests.Ships"];

    public static async Task<string> OpenAsync(ShellTestContext test)
    {
        var project = await test.CreateFileAsync("Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        test.Shell.Workspace = new(project, "Test", [], []);
        return project;
    }

    /// <summary>Runs all tests once, so that the list has them.</summary>
    public static async Task RunAllOnceAsync(TestsViewModel tests, Func<string, int, TestOutcome>? outcome = null)
    {
        var runner = new TestRepeatFakeRunner(Tests) { Outcome = outcome ?? ((_, _) => TestOutcome.Passed) };
        using (runner.Substitute()) await tests.RunAllCommand.ExecuteAsync(null);
        Assert.Equal((1, 1), (runner.Builds, runner.Runs));
        Assert.Equal(3, tests.Projects.SelectMany(row => row.Methods()).Count());
    }

    public static TestNode Row(TestsViewModel tests, string name) => tests.Projects.SelectMany(row => row.Methods()).Single(row => row.Name == name);
    public static TestNode Class(TestsViewModel tests, string name) => tests.Projects.SelectMany(row => row.Children).Single(row => row.Name == name);
    /// <summary>The tests the list shows, as "CartTests.Adds".</summary>
    public static string[] Shown(TestsViewModel tests) => [.. tests.Projects.SelectMany(row => row.Children).SelectMany(type => type.Children.Select(row => type.Name + "." + row.Name))];

    public static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }
}
