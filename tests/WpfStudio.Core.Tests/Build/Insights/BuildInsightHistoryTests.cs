using System.Globalization;
using WpfStudio.Core.Build.Insights;
using static WpfStudio.Core.Tests.Build.Insights.BuildInsightRulesTests;

namespace WpfStudio.Core.Tests.Build.Insights;

public sealed class BuildInsightHistoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-BuildInsightTests-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Workspace => Path.Combine(_root, "My Solution", "Shop.sln");

    private BuildInsightReport At(int minute, double total, string scope = "Shop.sln", string operation = "Build", bool hasTimings = true, string? scopeKey = "all") =>
        Report(total, [Project("App", total / 2)], [("CoreCompile", total / 4)], started: Start.AddMinutes(minute), scope: scope, operation: operation, hasTimings: hasTimings, scopeKey: scopeKey) with { Workspace = Workspace };

    [Fact]
    public async Task RunsAreKeptNewestFirstAndOnlyTheLastTwenty()
    {
        var history = new BuildInsightHistory(Path.Combine(_root, "data", "build-insights"));
        for (var minute = 0; minute < 25; minute++) await history.AddAsync(At(minute, 10 + minute));

        var runs = await history.LoadAsync(Workspace);

        Assert.Equal(BuildInsightHistory.Limit, runs.Count);
        Assert.Equal(Enumerable.Range(5, 20).Reverse().Select(minute => Start.AddMinutes(minute)), runs.Select(run => run.StartedAt));
        Assert.Equal(TimeSpan.FromSeconds(34), runs[0].Total);
        Assert.Equal("App", runs[0].Projects[0].Name);
        Assert.Equal(new BuildInsightTiming("CoreCompile", TimeSpan.FromSeconds(8.5), 1), runs[0].Targets[0]);
    }

    [Fact]
    public async Task EachWorkspaceHasItsOwnFileAndAnUnreadableFileIsAnEmptyHistory()
    {
        var directory = Path.Combine(_root, "data");
        var history = new BuildInsightHistory(directory);
        await history.AddAsync(At(0, 10));

        Assert.Empty(await history.LoadAsync(Path.Combine(_root, "Other.sln")));
        Assert.NotEqual(history.FileFor(Workspace), history.FileFor(Path.Combine(_root, "Other.sln")));
        Assert.Equal(history.FileFor(Workspace), history.FileFor(Workspace.ToUpperInvariant()));
        Assert.StartsWith(directory, history.FileFor(Workspace), StringComparison.Ordinal);

        await File.WriteAllTextAsync(history.FileFor(Workspace), "{ not json");
        Assert.Empty(await history.LoadAsync(Workspace));
        // The next run starts the history again.
        Assert.Single(await history.AddAsync(At(1, 11)));
    }

    [Fact]
    public void ThePreviousRunHasTheSameScopeConfigurationAndOperationAndHasTimings()
    {
        var current = At(10, 12);
        BuildInsightReport[] runs = [current, At(9, 50, operation: "Rebuild"), At(8, 20, scope: "Shop.slnf"), At(7, 3, hasTimings: false), At(6, 11) with { Configuration = "Release" }, At(5, 10), At(4, 9)];

        Assert.Equal(Start.AddMinutes(5), BuildInsightHistory.PreviousOf(runs, current)?.StartedAt);
        Assert.Null(BuildInsightHistory.PreviousOf([current], current));
    }

    [Fact]
    public void TheScopeKeyNamesTheSetOfLoadedProjectsWhateverTheirOrder()
    {
        var folder = Path.GetDirectoryName(Workspace)!;
        string In(params string[] parts) => Path.Combine([folder, .. parts]);
        var key = BuildInsightScopeKey.For(Workspace, [In("App", "App.csproj"), In("Lib", "Lib.csproj"), In("Tools", "Tools.csproj")]);

        Assert.Equal(key, BuildInsightScopeKey.For(Workspace, [In("Tools", "Tools.csproj"), In("App", "App.csproj"), In("Lib", "Lib.csproj"), In("App", "App.csproj")]));
        Assert.Equal(key, BuildInsightScopeKey.For(Workspace, [In("TOOLS", "Tools.csproj"), In("App", "APP.csproj"), In("lib", "lib.csproj")]));
        // As many projects, but another one of them.
        Assert.NotEqual(key, BuildInsightScopeKey.For(Workspace, [In("App", "App.csproj"), In("Lib", "Lib.csproj"), In("Tests", "Tests.csproj")]));
        Assert.NotEqual(key, BuildInsightScopeKey.For(Workspace, [In("App", "App.csproj"), In("Lib", "Lib.csproj")]));
        // Relative to the workspace: the same solution in another folder has the same key, and the key holds no path.
        Assert.Equal(key, BuildInsightScopeKey.For(Path.Combine(_root, "Copy", "Shop.sln"), [Path.Combine(_root, "Copy", "Lib", "Lib.csproj"), Path.Combine(_root, "Copy", "App", "App.csproj"), Path.Combine(_root, "Copy", "Tools", "Tools.csproj")]));
        Assert.Matches("^[0-9a-f]{16}$", key);
    }

    [Fact]
    public void ARunThatLoadedOtherProjectsOrHasNoScopeKeyIsNotThePreviousOne()
    {
        var current = At(10, 12, scope: "Shop.sln (2 of 3 projects loaded)", scopeKey: "app-and-lib");
        BuildInsightReport[] runs = [current, At(9, 50, scope: "Shop.sln (2 of 3 projects loaded)", scopeKey: "app-and-tools"), At(8, 40, scope: "Shop.sln (2 of 3 projects loaded)", scopeKey: null),
            At(7, 11, scope: "Shop.sln (2 of 3 projects loaded)", scopeKey: "app-and-lib")];

        Assert.Equal(Start.AddMinutes(7), BuildInsightHistory.PreviousOf(runs, current)?.StartedAt);
        Assert.Null(BuildInsightHistory.PreviousOf([current, runs[1], runs[2]], current));
        // A run read from a history written before there were keys is compared with nothing either.
        Assert.Null(BuildInsightHistory.PreviousOf(runs, current with { ScopeKey = null }));
        // The reader passes the run's key on to its report.
        Assert.Equal("app-and-lib", BuildInsightLogReader.Read(BuildInsightLogReaderTests.Log("two-projects-first.txt"), BuildInsightLogReaderTests.Run() with { ScopeKey = "app-and-lib" }).ScopeKey);
    }

    [Fact]
    public async Task AHistoryWrittenBeforeScopeKeysStillReadsAndItsRunsAreNotCompared()
    {
        var history = new BuildInsightHistory(Path.Combine(_root, "data"));
        await history.AddAsync(At(1, 10));
        var file = history.FileFor(Workspace);
        var json = await File.ReadAllTextAsync(file);
        Assert.Contains("\"ScopeKey\":\"all\"", json, StringComparison.Ordinal);
        await File.WriteAllTextAsync(file, json.Replace(",\"ScopeKey\":\"all\"", "", StringComparison.Ordinal));

        var old = Assert.Single(await history.LoadAsync(Workspace));

        Assert.Null(old.ScopeKey);
        Assert.Equal(TimeSpan.FromSeconds(10), old.Total);
        Assert.Null(BuildInsightHistory.PreviousOf([old], At(2, 11)));
    }

    [Fact]
    public void TheComparisonListsTheTotalsAndWhatChangedMost()
    {
        var before = Report(10, [Project("App", 6), Project("Lib", 3), Project("Old", 1)], [("CoreCompile", 4), ("MarkupCompilePass1", 1), ("Copy", 0.5)]);
        var now = Report(14, [Project("App", 9), Project("Lib", 3.05), Project("New", 2)], [("CoreCompile", 5), ("MarkupCompilePass1", 3), ("Copy", 0.5)]);

        var comparison = BuildInsightCompare.Compare(before, now);

        Assert.Equal((TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(14), TimeSpan.FromSeconds(4)), (comparison.TotalBefore, comparison.TotalNow, comparison.Difference));
        Assert.Equal([("App", 3.0), ("New", 2.0), ("Old", -1.0)], comparison.Projects.Select(change => (change.Name, change.Difference.TotalSeconds)));
        Assert.Equal([("MarkupCompilePass1", 2.0), ("CoreCompile", 1.0)], comparison.Targets.Select(change => (change.Name, change.Difference.TotalSeconds)));
        Assert.Empty(BuildInsightCompare.Compare(before, now with { HasTimings = false }).Projects);
    }

    [Fact]
    public void TheCapturedSecondBuildComparesWithTheFirst()
    {
        var first = BuildInsightLogReaderTests.Read("two-projects-first.txt");
        var second = BuildInsightLogReaderTests.Read("two-projects-up-to-date.txt");

        var comparison = BuildInsightCompare.Compare(first, second);

        Assert.Equal((TimeSpan.FromMilliseconds(1800), TimeSpan.FromMilliseconds(1130)), (comparison.TotalBefore, comparison.TotalNow));
        Assert.Equal(("App", TimeSpan.FromMilliseconds(617), TimeSpan.FromMilliseconds(266)), (comparison.Projects[0].Name, comparison.Projects[0].Before, comparison.Projects[0].Now));
        Assert.All(comparison.Targets, change => Assert.True(change.Difference.Duration() >= BuildInsightCompare.MinimumChange));
    }

    [Fact]
    public void DurationsAndSharesFollowTheCultureGiven()
    {
        var german = CultureInfo.GetCultureInfo("de-DE");
        Assert.Equal("850 ms", BuildInsightFormat.Duration(TimeSpan.FromMilliseconds(850.4), CultureInfo.InvariantCulture));
        Assert.Equal("12.3 s", BuildInsightFormat.Duration(TimeSpan.FromMilliseconds(12_380), CultureInfo.InvariantCulture));
        Assert.Equal("12,3 s", BuildInsightFormat.Duration(TimeSpan.FromMilliseconds(12_380), german));
        Assert.Equal("1 min 02 s", BuildInsightFormat.Duration(TimeSpan.FromMilliseconds(62_950), CultureInfo.InvariantCulture));
        Assert.Equal("75 min 00 s", BuildInsightFormat.Duration(TimeSpan.FromMinutes(75), CultureInfo.InvariantCulture));
        Assert.Equal("-300 ms", BuildInsightFormat.Change(TimeSpan.FromMilliseconds(-300), CultureInfo.InvariantCulture));
        Assert.Equal("+1.2 s", BuildInsightFormat.Change(TimeSpan.FromMilliseconds(1_250), CultureInfo.InvariantCulture));
        Assert.Equal(("64%", "<1%", "0%", "150%"), (BuildInsightFormat.Percent(0.644, CultureInfo.InvariantCulture), BuildInsightFormat.Percent(0.001, CultureInfo.InvariantCulture),
            BuildInsightFormat.Percent(0, CultureInfo.InvariantCulture), BuildInsightFormat.Percent(1.5, CultureInfo.InvariantCulture)));
        Assert.Equal(("App", "App", "Shop.Core"), (BuildInsightFormat.ProjectName(@"C:\src\App\App.csproj"), BuildInsightFormat.ProjectName("/src/App/App.csproj"), BuildInsightFormat.ProjectName("Shop.Core.csproj")));
    }
}
