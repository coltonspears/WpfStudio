using WpfStudio.Core.Benchmarks;
using static WpfStudio.Core.Tests.Benchmarks.BenchmarkComparisonTests;

namespace WpfStudio.Core.Tests.Benchmarks;

/// <summary>The last 20 results of each benchmark, a pinned baseline that stays, and the file in the profile.</summary>
public sealed class BenchmarkHistoryTests
{
    [Fact]
    public void EachBenchmarkKeepsItsLastTwentyResultsAndARunWithNoneLeftGoes()
    {
        IReadOnlyList<BenchmarkRunRecord> runs = [];
        // Quick runs every time; Merge only in the first run.
        runs = BenchmarkHistory.Add(runs, RunOf("r00", 0, [Result("Quick", 1000), Result("Merge", 500)]));
        for (var i = 1; i < 25; i++) runs = BenchmarkHistory.Add(runs, RunOf($"r{i:00}", i, [Result("Quick", 1000 + i)]));
        Assert.Equal(21, runs.Count);
        Assert.Equal("r24", runs[0].Id);
        Assert.Equal(["r05", "r00"], runs.TakeLast(2).Select(run => run.Id));
        var quick = BenchmarkHistory.Of(runs, "Shop.Sorting.Quick");
        Assert.Equal(20, quick.Count);
        Assert.Equal((1005d, 1024d), (quick[0].Result.MeanNs, quick[^1].Result.MeanNs));
        // The oldest run keeps Merge, whose only result it is, and loses Quick, which has twenty newer ones.
        Assert.Equal(["Shop.Sorting.Merge"], runs[^1].Results.Select(result => result.Key));
        Assert.Single(BenchmarkHistory.Of(runs, "Shop.Sorting.Merge"));
    }

    [Fact]
    public void APinnedRunStaysWholeAndOnlyOneRunOfAProjectIsPinned()
    {
        IReadOnlyList<BenchmarkRunRecord> runs = [RunOf("base", 0, [Result("Quick", 900)])];
        runs = BenchmarkHistory.Pin(runs, "base", pinned: true);
        for (var i = 1; i <= 30; i++) runs = BenchmarkHistory.Add(runs, RunOf($"r{i:00}", i, [Result("Quick", 1000)]));
        var baseline = BenchmarkHistory.BaselineOf(runs, "/src/Shop.Bench/Shop.Bench.csproj");
        Assert.Equal("base", baseline?.Id);
        Assert.Single(baseline!.Results);
        // The pinned result counts towards the limit: 19 more of the newest.
        Assert.Equal(20, BenchmarkHistory.Of(runs, "Shop.Sorting.Quick").Count);

        runs = BenchmarkHistory.Pin(runs, "r30", pinned: true);
        Assert.Equal(["r30"], runs.Where(run => run.Pinned).Select(run => run.Id));
        runs = BenchmarkHistory.Pin(runs, "r30", pinned: false);
        Assert.DoesNotContain(runs, run => run.Pinned);
        Assert.Throws<InvalidOperationException>(() => BenchmarkHistory.Pin(runs, "gone", pinned: true));
    }

    [Fact]
    public void EachProjectAndEachJobKeepsItsOwnResults()
    {
        const string other = "/src/Other.Bench/Other.Bench.csproj";
        // The same benchmark, by name, in another project: twenty runs of this one must not push it out.
        IReadOnlyList<BenchmarkRunRecord> runs = [RunOf("other", 0, [Result("Quick", 50)], project: other)];
        for (var i = 1; i <= 25; i++) runs = BenchmarkHistory.Add(runs, RunOf($"r{i:00}", i, [Result("Quick", 1000 + i)]));
        Assert.Contains(runs, run => run.Id == "other" && run.Results.Count == 1);
        Assert.Equal(20, runs.Count(run => run.ProjectPath != other));

        // Two jobs of one benchmark in each run: each job keeps twenty, and the chart of one job holds only that job.
        IReadOnlyList<BenchmarkRunRecord> jobs = [];
        for (var i = 0; i < 25; i++)
            jobs = BenchmarkHistory.Add(jobs, RunOf($"j{i:00}", i, [Result("Quick", 1000 + i) with { Job = ".NET 8.0" }, Result("Quick", 2000 + i) with { Job = ".NET 9.0" }]));
        Assert.Equal(20, jobs.Count);
        Assert.All(jobs, run => Assert.Equal(2, run.Results.Count));
        var nine = BenchmarkHistory.Of(jobs, jobs[0].Results[1]);
        Assert.Equal(20, nine.Count);
        Assert.All(nine, pair => Assert.Equal(".NET 9.0", pair.Result.Job));
    }

    [Fact]
    public void TheNewestRunStaysEvenWhenItMeasuredNothingAndAVeryLargeRunIsCut()
    {
        IReadOnlyList<BenchmarkRunRecord> runs = [RunOf("a", 0, [Result("Quick", 1000)])];
        runs = BenchmarkHistory.Add(runs, RunOf("failed", 5, []) with { ExitCode = 1, Note = "The build failed." });
        Assert.Equal(["failed", "a"], runs.Select(run => run.Id));
        runs = BenchmarkHistory.Add(runs, RunOf("b", 10, [Result("Quick", 1000)]));
        Assert.Equal(["b", "a"], runs.Select(run => run.Id));

        var huge = RunOf("huge", 20, [.. Enumerable.Range(0, BenchmarkHistory.MaximumResultsPerRun + 5).Select(i => Result("M" + i, i + 1))]);
        Assert.Equal(BenchmarkHistory.MaximumResultsPerRun, BenchmarkHistory.Add([], huge)[0].Results.Count);
    }

    [Fact]
    public async Task TheHistoryIsKeptPerSolutionInTheProfileAndReadBackAsWritten()
    {
        var data = Directory.CreateTempSubdirectory("wpfstudio-benchmark-history-").FullName;
        try
        {
            var history = new BenchmarkHistory(data);
            var solution = Path.Combine(data, "repo", "Shop.sln");
            var first = RunOf("a", 0, [Result("Quick", 1000, 12.5, 4024) with { Ratio = 1, Gen0 = 0.0763 }]);
            await history.AddAsync(solution, first);
            var runs = await history.AddAsync(solution, RunOf("b", 5, [Result("Quick", 1100)]));
            Assert.Equal(["b", "a"], runs.Select(run => run.Id));
            runs = await history.PinAsync(solution, "a", pinned: true);

            var read = await new BenchmarkHistory(data).LoadAsync(solution);
            Assert.Equal(["b", "a"], read.Select(run => run.Id));
            Assert.True(read[1].Pinned);
            Assert.Equal(first.Results[0], read[1].Results[0]);
            Assert.Equal((first.Job, first.Memory, first.Filters[0], first.StartedAt), (read[1].Job, read[1].Memory, read[1].Filters[0], read[1].StartedAt));
            Assert.Empty(await history.LoadAsync(Path.Combine(data, "other", "Other.sln")));
            // Nothing is written next to the solution.
            Assert.False(Directory.Exists(Path.Combine(data, "repo")));
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }
}
