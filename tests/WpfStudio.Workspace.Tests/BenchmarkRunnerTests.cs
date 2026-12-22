using System.ComponentModel;
using System.Diagnostics;
using WpfStudio.Core.Benchmarks;
using WpfStudio.Workspace.Benchmarks;

namespace WpfStudio.Workspace.Tests;

/// <summary>The runner with a stand-in for the process: the command line it starts, the report it reads and how cancelling ends the run.</summary>
public sealed class BenchmarkRunnerTests : IDisposable
{
    private const string Report = """
        {
          "Title": "Shop.Bench.SortingBenchmarks-20261218-101010",
          "HostEnvironmentInfo": { "BenchmarkDotNetVersion": "0.14.0", "RuntimeVersion": ".NET 9.0.0", "HasAttachedDebugger": false, "Configuration": "RELEASE" },
          "Benchmarks": [
            {
              "DisplayInfo": "SortingBenchmarks.ArraySort: ShortRun(IterationCount=3, LaunchCount=1, WarmupCount=3)",
              "Namespace": "Shop.Bench", "Type": "SortingBenchmarks", "Method": "ArraySort", "Parameters": "",
              "Statistics": { "Mean": 100.0, "Median": 100.0, "StandardDeviation": 1.0, "ConfidenceInterval": { "Margin": 2.0 } },
              "Memory": { "Gen0Collections": 0, "Gen1Collections": 0, "Gen2Collections": 0, "TotalOperations": 1000, "BytesAllocatedPerOperation": 0 }
            },
            {
              "DisplayInfo": "SortingBenchmarks.LinqOrder: ShortRun(IterationCount=3, LaunchCount=1, WarmupCount=3)",
              "Namespace": "Shop.Bench", "Type": "SortingBenchmarks", "Method": "LinqOrder", "Parameters": "",
              "Statistics": { "Mean": 250.0, "Median": 250.0, "StandardDeviation": 3.0, "ConfidenceInterval": { "Margin": 5.0 } },
              "Memory": { "Gen0Collections": 12, "Gen1Collections": 0, "Gen2Collections": 0, "TotalOperations": 1000, "BytesAllocatedPerOperation": 120 }
            }
          ]
        }
        """;

    private const string EmptyReport = """{ "HostEnvironmentInfo": { "BenchmarkDotNetVersion": "0.14.0" }, "Benchmarks": [] }""";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("WpfStudio.BenchmarkRunner.");

    public void Dispose() => _folder.Delete(recursive: true);

    private string Solution => _folder.FullName;
    private string Project => Path.Combine(Solution, "Shop.Bench", "Shop.Bench.csproj");

    private BenchmarkRunRequest Request(BenchmarkJob job = BenchmarkJob.Short, bool memory = true, IReadOnlyList<string>? baselines = null) =>
        new(Project, Solution, ["Shop.Bench.SortingBenchmarks.*"], job, memory, baselines);

    public static TheoryData<BenchmarkJob, bool, string> Jobs => new()
    {
        { BenchmarkJob.Dry, false, "dry" },
        { BenchmarkJob.Short, true, "short" },
        { BenchmarkJob.Medium, true, "medium" },
        { BenchmarkJob.Default, false, "default" },
    };

    [Theory]
    [MemberData(nameof(Jobs))]
    public async Task TheRunStartsDotnetRunInReleaseWithTheJobAndMemorySwitches(BenchmarkJob job, bool memory, string jobArgument)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Project)!);
        var starter = new FakeStarter(process => process.Exit(0, Report));
        var outcome = await new BenchmarkRunner(starter).RunAsync(Request(job, memory), null, CancellationToken.None);

        var start = Assert.Single(starter.Started);
        Assert.Equal("dotnet", start.FileName);
        Assert.Equal(Path.GetDirectoryName(Project), start.WorkingDirectory);
        Assert.Equal("en", start.Environment["DOTNET_CLI_UI_LANGUAGE"]);
        string[] expected = ["run", "-c", "Release", "--project", Project, "--", "--filter", "Shop.Bench.SortingBenchmarks.*", "--job", jobArgument,
            .. memory ? new[] { "--memory" } : [], "--exporters", "json", "--artifacts", outcome.ArtifactsDirectory];
        Assert.Equal(expected, start.ArgumentList);
        Assert.Equal(Path.Combine(BenchmarkRunner.RunsDirectory(Solution), outcome.Run.Id), outcome.ArtifactsDirectory);
        Assert.Equal(job, outcome.Run.Job);
        Assert.Equal(memory, outcome.Run.Memory);
    }

    [Fact]
    public async Task TheReportIsReadWithRatiosToTheBaselineAndTheOutputIsHandedOn()
    {
        var lines = new List<string>();
        var starter = new FakeStarter(process => process.Exit(0, Report, "// * Summary *", "| Method | Mean |"));
        var outcome = await new BenchmarkRunner(starter).RunAsync(Request(baselines: ["Shop.Bench.SortingBenchmarks.ArraySort"]), line =>
        {
            lock (lines) lines.Add(line);
        }, CancellationToken.None);

        Assert.True(outcome.Run.Completed);
        Assert.Null(outcome.Problem);
        Assert.Equal(0, outcome.Run.ExitCode);
        Assert.Equal("0.14.0", outcome.Run.BenchmarkDotNetVersion);
        Assert.Equal(["ArraySort", "LinqOrder"], outcome.Run.Results.Select(result => result.Method));
        Assert.Equal(1.0, outcome.Run.Results[0].Ratio);
        Assert.Equal(2.5, outcome.Run.Results[1].Ratio);
        Assert.Equal(120d, outcome.Run.Results[1].AllocatedBytes);
        Assert.Single(outcome.ReportFiles);
        Assert.StartsWith("> dotnet run -c Release", lines[0], StringComparison.Ordinal);
        Assert.Contains("// * Summary *", lines);
        Assert.Contains("| Method | Mean |", outcome.OutputTail);
        // The run's files stay out of the repository.
        Assert.Equal("*", File.ReadAllLines(Path.Combine(Solution, ".wpfstudio", "benchmarks", ".gitignore"))[^1]);
    }

    [Fact]
    public async Task CancellingKillsTheProcessAndReturnsACancelledRun()
    {
        var starter = new FakeStarter(_ => { });
        using var cancel = new CancellationTokenSource();
        var runner = new BenchmarkRunner(starter);
        var running = runner.RunAsync(Request(), null, cancel.Token);
        Assert.True(runner.IsRunning);
        var process = Assert.Single(starter.Processes);
        Assert.False(process.Killed);

        await cancel.CancelAsync();
        // Without the kill the fake process never ends: the deadline makes that a failure, not a hang.
        var outcome = await running.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(process.Killed);
        Assert.True(process.Disposed);
        Assert.True(outcome.Run.Cancelled);
        Assert.Null(outcome.Run.ExitCode);
        Assert.False(outcome.Run.Completed);
        Assert.Contains("cancelled", outcome.Problem, StringComparison.Ordinal);
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public async Task OnlyOneRunGoesAtATime()
    {
        var starter = new FakeStarter(_ => { });
        var runner = new BenchmarkRunner(starter);
        var first = runner.RunAsync(Request(), null, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(Request(), null, CancellationToken.None));
        Assert.Single(starter.Started);

        starter.Processes[0].Exit(0, Report);
        Assert.True((await first).Run.Completed);
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public async Task ARunWithoutAReportSaysWhy()
    {
        var silent = await new BenchmarkRunner(new FakeStarter(process => process.Exit(0, null))).RunAsync(Request(), null, CancellationToken.None);
        Assert.False(silent.Run.Completed);
        Assert.Contains("BenchmarkSwitcher", silent.Problem, StringComparison.Ordinal);

        var failed = await new BenchmarkRunner(new FakeStarter(process => process.Exit(1, null))).RunAsync(Request(), null, CancellationToken.None);
        Assert.Equal(1, failed.Run.ExitCode);
        Assert.Contains("exit code 1", failed.Problem, StringComparison.Ordinal);

        var empty = await new BenchmarkRunner(new FakeStarter(process => process.Exit(0, EmptyReport))).RunAsync(Request(), null, CancellationToken.None);
        Assert.Contains("No benchmark matched", empty.Problem, StringComparison.Ordinal);

        var missing = await new BenchmarkRunner(new FakeStarter(_ => throw new Win32Exception("not found"))).RunAsync(Request(), null, CancellationToken.None);
        Assert.Null(missing.Run.ExitCode);
        Assert.Contains("dotnet could not be started", missing.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunTakesTheIdItWasGivenUnlessItsFolderIsTaken()
    {
        var runner = new BenchmarkRunner(new FakeStarter(process => process.Exit(0, Report)));
        var given = await runner.RunAsync(Request() with { RunId = "20261218-090000" }, null, CancellationToken.None);
        Assert.Equal("20261218-090000", given.Run.Id);
        var taken = await runner.RunAsync(Request() with { RunId = "20261218-090000" }, null, CancellationToken.None);
        Assert.NotEqual("20261218-090000", taken.Run.Id);
        var odd = await runner.RunAsync(Request() with { RunId = "../elsewhere" }, null, CancellationToken.None);
        Assert.Equal(BenchmarkRunner.RunsDirectory(Solution), Path.GetDirectoryName(odd.ArtifactsDirectory));
        Assert.NotEqual("../elsewhere", odd.Run.Id);
    }

    [Fact]
    public void OnlyTheNewestRunFoldersAreKept()
    {
        var runs = BenchmarkRunner.RunsDirectory(Solution);
        var names = Enumerable.Range(0, 25).Select(index => $"20261218-1000{index:00}").ToArray();
        foreach (var name in names) Directory.CreateDirectory(Path.Combine(runs, name));
        Directory.CreateDirectory(Path.Combine(runs, "mine"));

        BenchmarkRunner.Prune(runs, names[^1]);

        var left = Directory.GetDirectories(runs).Select(path => new DirectoryInfo(path).Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal([.. names.Skip(5), "mine"], left);
    }

    /// <summary>Stands in for dotnet: <c>act</c> decides, when it starts, whether it ends at once and with what.</summary>
    private sealed class FakeStarter(Action<FakeProcess> act) : IBenchmarkProcessStarter
    {
        public List<ProcessStartInfo> Started { get; } = [];
        public List<FakeProcess> Processes { get; } = [];

        public IBenchmarkProcess Start(ProcessStartInfo start, Action<string> line)
        {
            var artifacts = start.ArgumentList[start.ArgumentList.IndexOf("--artifacts") + 1];
            var process = new FakeProcess(artifacts, line);
            act(process);
            Started.Add(start);
            Processes.Add(process);
            return process;
        }
    }

    private sealed class FakeProcess(string artifacts, Action<string> line) : IBenchmarkProcess
    {
        private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Killed { get; private set; }
        public bool Disposed { get; private set; }
        public Task<int> Completion => _exit.Task;

        /// <summary>Prints the lines, writes the report BenchmarkDotNet would when there is one, and ends.</summary>
        public void Exit(int code, string? report, params string[] output)
        {
            foreach (var text in output) line(text);
            if (report is not null)
            {
                var results = Directory.CreateDirectory(Path.Combine(artifacts, "results"));
                File.WriteAllText(Path.Combine(results.FullName, "Shop.Bench.SortingBenchmarks" + BenchmarkReportReader.CompressedSuffix), report);
            }
            _exit.TrySetResult(code);
        }

        public void Kill()
        {
            Killed = true;
            _exit.TrySetResult(-1);
        }

        public void Dispose() => Disposed = true;
    }
}
