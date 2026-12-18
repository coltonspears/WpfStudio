using WpfStudio.Core.Benchmarks;

namespace WpfStudio.Core.Tests.Benchmarks;

/// <summary>Which change counts: beyond the threshold and outside both error intervals; allocations apart; new and removed benchmarks.</summary>
public sealed class BenchmarkComparisonTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    internal static BenchmarkResult Result(string method, double? mean, double? error = 0, double? allocated = null, string parameters = "", string type = "Sorting") =>
        new("Shop", type, method, parameters, "ShortRun", ".NET 9.0", mean, error, null, mean, allocated, null, null, null);

    internal static BenchmarkRunRecord RunOf(string id, int minutes, IReadOnlyList<BenchmarkResult> results, string[]? filters = null, string project = "/src/Shop.Bench/Shop.Bench.csproj",
        bool pinned = false, bool cancelled = false) =>
        new(id, Start.AddMinutes(minutes), project, filters ?? ["*"], BenchmarkJob.Short, true, TimeSpan.FromMinutes(1), cancelled, cancelled ? null : 0, results, pinned);

    [Theory]
    [InlineData(1000, 1150, 0.10, BenchmarkChangeKind.Slower)]
    [InlineData(1000, 1150, 0.20, BenchmarkChangeKind.Same)]
    [InlineData(1000, 860, 0.10, BenchmarkChangeKind.Faster)]
    [InlineData(1000, 960, 0.05, BenchmarkChangeKind.Same)]
    [InlineData(1000, 1600, 0.50, BenchmarkChangeKind.Slower)]
    public void AChangeCountsOnlyBeyondTheThreshold(double before, double now, double threshold, BenchmarkChangeKind expected)
    {
        var change = BenchmarkComparer.CompareOne(Result("Quick", before), Result("Quick", now), threshold);
        Assert.Equal(expected, change.Kind);
        Assert.Equal((now - before) / before, change.MeanChange!.Value, 9);
    }

    [Fact]
    public void AChangeWithinTheCombinedErrorIntervalsIsTheSameHoweverLarge()
    {
        // 30% slower, but 1000 ± 200 and 1300 ± 150 overlap: the noise could explain it.
        Assert.Equal(BenchmarkChangeKind.Same, BenchmarkComparer.CompareOne(Result("Quick", 1000, 200), Result("Quick", 1300, 150), 0.10).Kind);
        // Apart by more than both errors: it counts.
        Assert.Equal(BenchmarkChangeKind.Slower, BenchmarkComparer.CompareOne(Result("Quick", 1000, 100), Result("Quick", 1300, 150), 0.10).Kind);
        Assert.Equal(BenchmarkChangeKind.Same, BenchmarkComparer.CompareOne(Result("Quick", 1300, 150), Result("Quick", 1000, 200), 0.10).Kind);
        Assert.Equal(BenchmarkChangeKind.Faster, BenchmarkComparer.CompareOne(Result("Quick", 1300, 50), Result("Quick", 1000, 50), 0.10).Kind);
        // Without an error interval a result counts as exact.
        Assert.Equal(BenchmarkChangeKind.Slower, BenchmarkComparer.CompareOne(Result("Quick", 1000, null), Result("Quick", 1200, null), 0.10).Kind);
    }

    [Fact]
    public void AllocationsAreComparedApartAndAnyIncreaseIsShown()
    {
        var more = BenchmarkComparer.CompareOne(Result("Quick", 1000, allocated: 4024), Result("Quick", 1000, allocated: 4048), 0.10);
        Assert.Equal((BenchmarkChangeKind.Same, BenchmarkAllocationChange.More, 24d), (more.Kind, more.Allocation, more.AllocatedChange));
        Assert.True(more.IsRegression);
        var less = BenchmarkComparer.CompareOne(Result("Quick", 1000, allocated: 64), Result("Quick", 1000, allocated: 0), 0.10);
        Assert.Equal((BenchmarkAllocationChange.Less, -64d), (less.Allocation, less.AllocatedChange));
        Assert.False(less.IsRegression);
        Assert.Equal(BenchmarkAllocationChange.None, BenchmarkComparer.CompareOne(Result("Quick", 1000, allocated: 64), Result("Quick", 1000, allocated: 64), 0.10).Allocation);
        Assert.Equal(BenchmarkAllocationChange.None, BenchmarkComparer.CompareOne(Result("Quick", 1000), Result("Quick", 1000), 0.10).Allocation);
        Assert.Equal(BenchmarkAllocationChange.Unknown, BenchmarkComparer.CompareOne(Result("Quick", 1000), Result("Quick", 1000, allocated: 64), 0.10).Allocation);
        // A benchmark that failed in one run has no time to compare.
        Assert.Equal(BenchmarkChangeKind.Unknown, BenchmarkComparer.CompareOne(Result("Quick", null), Result("Quick", 1000), 0.10).Kind);
    }

    [Fact]
    public void TheRunBeforeIsTheLatestOfTheProjectThatMeasuredWhatThisOneChoseAndGivesNewAndRemovedBenchmarks()
    {
        var first = RunOf("a", 0, [Result("Quick", 1000), Result("Merge", 2000), Result("Heap", 3000, type: "Heaps")]);
        var other = RunOf("b", 5, [Result("Quick", 10)], project: "/src/Other/Other.csproj");
        var heaps = RunOf("c", 10, [Result("Heap", 3000, type: "Heaps")], filters: ["Shop.Heaps.*"]);
        var now = RunOf("d", 20, [Result("Quick", 1500), Result("Radix", 700)], filters: ["Shop.Sorting.*"]);
        var comparison = BenchmarkComparer.Compare(now, [heaps, other, first, now], BenchmarkCompareMode.Previous, 0.10);
        Assert.Same(first, comparison.Against);
        Assert.Equal([("Shop.Sorting.Quick", BenchmarkChangeKind.Slower), ("Shop.Sorting.Radix", BenchmarkChangeKind.New), ("Shop.Sorting.Merge", BenchmarkChangeKind.Removed)],
            comparison.Changes.Select(change => (change.Key, change.Kind)));
        Assert.Equal((1, 0), (comparison.Slower, comparison.Faster));
        Assert.Equal(["Shop.Sorting.Quick"], comparison.Regressions.Select(change => change.Key));
        Assert.Equal(2000, comparison.Of("Shop.Sorting.Merge")!.Result.MeanNs);

        // A run that was stopped did not get to the rest: nothing is called removed.
        var stopped = RunOf("e", 30, [Result("Quick", 1000)], filters: ["Shop.Sorting.*"], cancelled: true);
        Assert.DoesNotContain(BenchmarkComparer.Compare(stopped, [first, now], BenchmarkCompareMode.Previous, 0.10).Changes, change => change.Kind == BenchmarkChangeKind.Removed);
        // The first run of a project has nothing before it: everything is new.
        var alone = BenchmarkComparer.Compare(first, [first, other], BenchmarkCompareMode.Previous, 0.10);
        Assert.Null(alone.Against);
        Assert.All(alone.Changes, change => Assert.Equal(BenchmarkChangeKind.New, change.Kind));
    }

    [Fact]
    public void APinnedRunIsTheBaselineWhateverRanInBetweenAndParametersTellBenchmarksApart()
    {
        var pinned = RunOf("a", 0, [Result("Quick", 1000, parameters: "N=10"), Result("Quick", 50_000, parameters: "N=1000")], pinned: true);
        var between = RunOf("b", 10, [Result("Quick", 2000, parameters: "N=10"), Result("Quick", 100_000, parameters: "N=1000")]);
        var now = RunOf("c", 20, [Result("Quick", 2000, parameters: "N=10"), Result("Quick", 50_100, parameters: "N=1000")]);
        var comparison = BenchmarkComparer.Compare(now, [now, between, pinned], BenchmarkCompareMode.Baseline, 0.10);
        Assert.Same(pinned, comparison.Against);
        Assert.Equal([BenchmarkChangeKind.Slower, BenchmarkChangeKind.Same], comparison.Changes.Select(change => change.Kind));
        Assert.Same(between, BenchmarkComparer.AgainstOf(now, [now, between, pinned], BenchmarkCompareMode.Previous));
        Assert.Null(BenchmarkComparer.AgainstOf(now, [now, between], BenchmarkCompareMode.Baseline));
    }

    [Fact]
    public void EachJobOfABenchmarkIsComparedWithTheSameJobAndASingleJobWithAnyOther()
    {
        static BenchmarkResult InJob(BenchmarkResult result, string job) => result with { Job = job };
        var before = RunOf("a", 0, [InJob(Result("Quick", 1000), ".NET 8.0"), InJob(Result("Quick", 1000), ".NET 9.0"), InJob(Result("Merge", 2000), ".NET 8.0"), InJob(Result("Merge", 2000), ".NET 9.0")]);
        var nowEight = InJob(Result("Quick", 1000), ".NET 8.0");
        var nowNine = InJob(Result("Quick", 1600), ".NET 9.0");
        var now = RunOf("b", 10, [nowEight, nowNine, InJob(Result("Merge", 2000), ".NET 8.0")]);
        var comparison = BenchmarkComparer.Compare(now, before, BenchmarkCompareMode.Previous, 0.10);
        Assert.Equal([("Shop.Sorting.Quick [.NET 8.0]", BenchmarkChangeKind.Same), ("Shop.Sorting.Quick [.NET 9.0]", BenchmarkChangeKind.Slower),
            ("Shop.Sorting.Merge", BenchmarkChangeKind.Same), ("Shop.Sorting.Merge [.NET 9.0]", BenchmarkChangeKind.Removed)],
            comparison.Changes.Select(change => (change.Key, change.Kind)));
        Assert.Equal(BenchmarkChangeKind.Same, comparison.Of(nowEight)!.Kind);
        Assert.Equal(BenchmarkChangeKind.Slower, comparison.Of(nowNine)!.Kind);
        Assert.Equal(1000, comparison.Of(nowNine)!.Before!.MeanNs);

        // One job on each side: a Default run compares with a Short one.
        var single = BenchmarkComparer.Compare(RunOf("c", 20, [InJob(Result("Quick", 1500), "DefaultJob")]), RunOf("d", 0, [Result("Quick", 1000)]), BenchmarkCompareMode.Previous, 0.10);
        Assert.Equal([("Shop.Sorting.Quick", BenchmarkChangeKind.Slower)], single.Changes.Select(change => (change.Key, change.Kind)));
    }

    [Fact]
    public void TheExportsHoldTheTableAndTheRawNumbers()
    {
        var before = RunOf("a", 0, [Result("Quick", 1000, allocated: 0), Result("Merge", 2000, allocated: 1024)]);
        var now = RunOf("b", 5, [Result("Quick", 1500, allocated: 32), Result("Merge|Pipe", 2000, allocated: 1024, parameters: "Text=a,b")]);
        var comparison = BenchmarkComparer.Compare(now, before, BenchmarkCompareMode.Previous, 0.10);
        var markdown = BenchmarkExport.ToMarkdown(now, comparison);
        var lines = markdown.Split('\n', StringSplitOptions.TrimEntries);
        Assert.Equal("| Method | Params | Mean | Error | StdDev | Median | Gen0 | Allocated | Change | Alloc change |", lines[2]);
        Assert.Equal("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |", lines[3]);
        Assert.Equal("| Sorting.Quick |  | 1.500 \u03BCs | 0.0000 ns |  | 1.500 \u03BCs |  | 32 B | \u25B2 +50.0% | +32 B |", lines[4]);
        Assert.Equal("| Sorting.Merge\\|Pipe | Text=a,b | 2.000 \u03BCs | 0.0000 ns |  | 2.000 \u03BCs |  | 1.00 KB | new |  |", lines[5]);

        var csv = BenchmarkExport.ToCsv(now, comparison).Split('\n', StringSplitOptions.TrimEntries);
        Assert.StartsWith("Type,Method,Params,Job,Runtime,Mean (ns)", csv[0], StringComparison.Ordinal);
        Assert.Equal("Shop.Sorting,Quick,,ShortRun,.NET 9.0,1500,0,,1500,32,,,,,50,32", csv[1]);
        Assert.Equal("Shop.Sorting,Merge|Pipe,\"Text=a,b\",ShortRun,.NET 9.0,2000,0,,2000,1024,,,,,,", csv[2]);
    }
}
