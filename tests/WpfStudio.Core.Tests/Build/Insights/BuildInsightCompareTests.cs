using System.Globalization;
using System.Text.RegularExpressions;
using WpfStudio.Core.Build.Insights;
using static WpfStudio.Core.Tests.Build.Insights.BuildInsightRulesTests;

namespace WpfStudio.Core.Tests.Build.Insights;

/// <summary>Comparisons of builds with more targets than a stored run keeps.</summary>
public sealed class BuildInsightCompareTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-BuildInsightCompareTests-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Workspace => Path.Combine(_root, "Shop.sln");

    /// <summary>150 targets of 1.5 s down to 10 ms, 10 ms apart, plus <paramref name="extra"/>; as the reader makes them, slowest first.</summary>
    private BuildInsightReport Run(int minute, params (string Name, double Seconds)[] extra) =>
        Report(60, [Project("App", 30)], [.. Enumerable.Range(0, 150).Select(i => ($"Target{i:000}", (150 - i) * 0.01)), .. extra], started: Start.AddMinutes(minute)) with { Workspace = Workspace };

    private static (string, double, bool, bool)[] Seen(IEnumerable<BuildInsightChange> changes) =>
        [.. changes.Select(change => (change.Name, Math.Round(change.Difference.TotalSeconds, 3), change.BeforeAtMost, change.NowAtMost))];

    [Fact]
    public async Task TwoIdenticalRunsWithMoreTargetsThanAreStoredShowNoTargetChanges()
    {
        var history = new BuildInsightHistory(Path.Combine(_root, "data"));
        await history.AddAsync(Run(0));
        var fresh = Run(1);
        Assert.Equal(150, fresh.Targets.Count);

        var runs = await history.AddAsync(fresh);
        var previous = BuildInsightHistory.PreviousOf(runs, fresh);

        Assert.NotNull(previous);
        Assert.Equal(BuildInsightHistory.StoredTimings, previous.Targets.Count);
        Assert.Empty(BuildInsightCompare.Compare(previous, fresh).Targets);
        Assert.Empty(BuildInsightCompare.Compare(previous, runs[0]).Targets);
    }

    [Fact]
    public async Task ATargetThatAppearsOrDisappearsAboveTheCutIsStillReportedAsTheLeastItCanHaveChanged()
    {
        var history = new BuildInsightHistory(Path.Combine(_root, "data"));
        var runs = await history.AddAsync(Run(0, ("Gone", 5)));
        var fresh = Run(1, ("New", 4));

        var comparison = BuildInsightCompare.Compare(Assert.Single(runs), fresh);

        // Both lists keep Gone or New and Target000 to Target058; Target059, at 910 ms, is the slowest one dropped.
        Assert.Equal([("Gone", -4.09, false, true), ("New", 3.09, true, false)], Seen(comparison.Targets));
        var gone = comparison.Targets[0];
        Assert.Equal(("5.0 s", "≤ 910 ms", "-4.0 s or more"), (BuildInsightFormat.Duration(gone.Before, gone.BeforeAtMost, CultureInfo.InvariantCulture),
            BuildInsightFormat.Duration(gone.Now, gone.NowAtMost, CultureInfo.InvariantCulture), BuildInsightFormat.Change(gone, CultureInfo.InvariantCulture)));
        Assert.Contains("≤ 910 ms", BuildInsightWriter.ToText(fresh, [], comparison, CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void ANameMissingFromACutListIsNotCountedAsNoTime()
    {
        // Target100 took 500 ms before and is not in the earlier, cut list; now it is listed at 300 ms. Before, it took at
        // most 910 ms: it may have got faster or slower, so it is no change. Target149 is missing from a complete list.
        var earlier = Run(0) with { Targets = [.. Run(0).Targets.Take(60)], TargetsCutAt = TimeSpan.FromMilliseconds(910) };
        var later = Run(1) with { Targets = [new("Target100", TimeSpan.FromMilliseconds(300), 1), new("Brand new", TimeSpan.FromMilliseconds(200), 1), .. Run(1).Targets.Take(58)] };

        var comparison = BuildInsightCompare.Compare(earlier, later);

        Assert.DoesNotContain(comparison.Targets, change => change.Name == "Target100");
        Assert.DoesNotContain(comparison.Targets, change => change.Name == "Brand new");
        Assert.Equal(["Target058", "Target059"], comparison.Targets.Select(change => change.Name).Order(StringComparer.Ordinal));
        Assert.All(comparison.Targets, change => Assert.False(change.BeforeAtMost || change.NowAtMost));
    }

    [Fact]
    public async Task AReportReopenedFromHistoryComparesAsItDidRightAfterItsBuild()
    {
        var history = new BuildInsightHistory(Path.Combine(_root, "data"));
        await history.AddAsync(Run(0, ("Gone", 5)) with { Targets = [.. Run(0, ("Gone", 5)).Targets.Select(target => target.Name == "Target010" ? target with { Time = TimeSpan.FromSeconds(3) } : target)] });
        var fresh = Run(1, ("New", 4));

        var runs = await history.AddAsync(fresh);
        var previous = BuildInsightHistory.PreviousOf(runs, fresh)!;
        var reopened = runs[0];

        Assert.Equal(fresh.StartedAt, reopened.StartedAt);
        Assert.Equal(BuildInsightHistory.StoredTimings, reopened.Targets.Count);
        var afterBuild = BuildInsightCompare.Compare(previous, fresh);
        Assert.Equal(afterBuild.Targets, BuildInsightCompare.Compare(previous, reopened).Targets);
        Assert.Equal(afterBuild.Projects, BuildInsightCompare.Compare(previous, reopened).Projects);
        Assert.Contains(afterBuild.Targets, change => change.Name == "Target010");
    }

    [Fact]
    public async Task ARunStoredBeforeCutsWereRecordedIsTreatedAsCutAtItsFastestTarget()
    {
        var history = new BuildInsightHistory(Path.Combine(_root, "data"));
        await history.AddAsync(Run(0));
        var file = history.FileFor(Workspace);
        var json = await File.ReadAllTextAsync(file);
        Assert.Contains("\"TargetsCutAt\"", json, StringComparison.Ordinal);
        // What the file looked like before: no cut times, no version.
        await File.WriteAllTextAsync(file, Regex.Replace(json, ",\"(TargetsCutAt|TasksCutAt|Version)\":(\"[^\"]*\"|null|\\d+)", ""));

        var old = Assert.Single(await history.LoadAsync(Workspace));

        // Target059, the last of the 60 it kept: anything dropped took at most that.
        Assert.Equal(910, Math.Round(old.TargetsCutAt!.Value.TotalMilliseconds));
        Assert.Null(old.TasksCutAt);
        Assert.Empty(BuildInsightCompare.Compare(old, Run(1)).Targets);
    }

    [Fact]
    public void ACutKeepsTheSlowestAndTheTimeOfTheSlowestDropped()
    {
        BuildInsightTiming[] timings = [new("A", TimeSpan.FromSeconds(5), 1), new("B", TimeSpan.FromSeconds(4), 1), new("C", TimeSpan.FromSeconds(3), 1), new("D", TimeSpan.FromSeconds(2), 1)];

        var (kept, cut) = BuildInsightTimings.Keep(timings, 2, null);

        Assert.Equal(["A", "B"], kept.Select(timing => timing.Name));
        Assert.Equal(TimeSpan.FromSeconds(3), cut);
        Assert.Equal((kept, cut), BuildInsightTimings.Keep(kept, 2, cut));
        Assert.Equal(TimeSpan.FromSeconds(3.5), BuildInsightTimings.Keep(timings, 3, TimeSpan.FromSeconds(3.5)).CutAt);
        Assert.Equal((timings, (TimeSpan?)null), BuildInsightTimings.Keep(timings, 4, null));
    }

    [Fact]
    public void TheReaderSaysWhenItListsOnlyTheSlowestTargets()
    {
        var report = BuildInsightLogReaderTests.Read("wpf-first.txt");

        Assert.True(report.Targets.Count <= BuildInsightLogReader.MaxTimings);
        Assert.Equal(report.Targets.Count == BuildInsightLogReader.MaxTimings, report.TargetsCutAt is not null);
    }
}
