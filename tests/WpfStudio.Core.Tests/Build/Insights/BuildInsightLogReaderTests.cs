using System.Globalization;
using WpfStudio.Core.Build.Insights;

namespace WpfStudio.Core.Tests.Build.Insights;

/// <summary>
/// Reads file logs captured from real timed dotnet builds on Linux with SDK 10.0.405 (Data/*.txt; only the folder they
/// were built in was replaced by /home/dev/src). The logger arguments were those of <see cref="BuildInsightLogging"/>.
/// </summary>
public sealed class BuildInsightLogReaderTests
{
    internal static string Log(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Build", "Insights", "Data", name));

    internal static BuildInsightReport Read(string name, bool cancelled = false, TimeSpan? measured = null) =>
        BuildInsightLogReader.Read(Log(name), Run(cancelled, measured));

    /// <summary>The project references of the captured solution, as the loaded workspace reports them.</summary>
    private static readonly Dictionary<string, IReadOnlyList<string>> References = new() { ["/home/dev/src/two/App/App.csproj"] = ["/home/dev/src/two/Lib/Lib.csproj", "/home/dev/src/two/Missing/Missing.csproj"] };

    internal static BuildInsightRun Run(bool cancelled = false, TimeSpan? measured = null) =>
        new(Path.Combine(Path.GetTempPath(), "Shop.sln"), "Shop.sln", "Debug", "Build", new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero), measured ?? TimeSpan.FromSeconds(99), cancelled, References);

    [Fact]
    public void AProjectBuiltForTheFirstTimeWasCompiledAndTimed()
    {
        var report = Read("one-project-first.txt");

        Assert.Equal(BuildInsightOutcome.Succeeded, report.Outcome);
        Assert.True(report.HasTimings);
        Assert.Equal(TimeSpan.FromMilliseconds(1310), report.Total);
        var project = Assert.Single(report.Projects);
        Assert.Equal(("/home/dev/src/one/Hello/Hello.csproj", "Hello", BuildInsightProjectState.Built), (project.Path, project.Name, project.State));
        Assert.Equal((TimeSpan.FromMilliseconds(934), 7), (project.Time, project.Calls));
        Assert.Empty(project.References);
        // The restore request listed below the project, not the Restore target's own 267 ms.
        Assert.Equal(TimeSpan.FromMilliseconds(493), report.Restore);
        Assert.Contains(report.Targets, target => target.Name == "CoreCompile" && target.Calls == 1);
        Assert.Contains(report.Tasks, task => task.Name == "Csc");
        Assert.True(report.Targets.SequenceEqual(report.Targets.OrderByDescending(target => target.Time).ThenBy(target => target.Name, StringComparer.Ordinal)));
        Assert.Equal((0, 0), (report.Warnings, report.Errors));
    }

    [Fact]
    public void ASecondBuildWithNothingChangedIsUpToDate()
    {
        var report = Read("one-project-up-to-date.txt");

        Assert.Equal(BuildInsightProjectState.UpToDate, Assert.Single(report.Projects).State);
        Assert.Equal((0, 1, 0), (report.BuiltCount, report.UpToDateCount, report.FailedCount));
        Assert.Equal(TimeSpan.FromMilliseconds(1140), report.Total);
    }

    [Fact]
    public void ASolutionListsItsProjectsWithoutTheSolutionAndKnowsWhichReferencesWhich()
    {
        var report = Read("two-projects-first.txt");

        Assert.Equal(["App", "Lib"], report.Projects.Select(project => project.Name));
        var app = report.Projects[0];
        var lib = report.Projects[1];
        Assert.Equal((TimeSpan.FromMilliseconds(617), 6, BuildInsightProjectState.Built), (app.Time, app.Calls, app.State));
        Assert.Equal((TimeSpan.FromMilliseconds(150), 11, BuildInsightProjectState.Built), (lib.Time, lib.Calls, lib.State));
        // The workspace's references, without one that was not part of this build.
        Assert.Equal(["/home/dev/src/two/Lib/Lib.csproj"], app.References);
        Assert.Empty(lib.References);
        // The warning is printed again in the closing summary; it counts once.
        Assert.Equal((1, 0), (app.Warnings, app.Errors));
        Assert.Equal((1, 0), (report.Warnings, report.Errors));
        Assert.Equal(TimeSpan.FromMilliseconds(951), report.Restore);
        Assert.Equal(TimeSpan.FromMilliseconds(1800), report.Total);
    }

    [Fact]
    public void ASolutionBuiltAgainIsUpToDateInEveryProject()
    {
        var report = Read("two-projects-up-to-date.txt");

        Assert.All(report.Projects, project => Assert.Equal(BuildInsightProjectState.UpToDate, project.State));
        Assert.Equal(2, report.UpToDateCount);
        Assert.Equal(BuildInsightOutcome.Succeeded, report.Outcome);
    }

    [Fact]
    public void AFailedBuildStillHasItsTimingsAndNamesTheProjectThatFailed()
    {
        var report = Read("two-projects-failed.txt");

        Assert.Equal(BuildInsightOutcome.Failed, report.Outcome);
        Assert.True(report.HasTimings);
        var app = report.Projects.Single(project => project.Name == "App");
        Assert.Equal((BuildInsightProjectState.Failed, 1, TimeSpan.FromMilliseconds(1011)), (app.State, app.Errors, app.Time));
        Assert.Equal(BuildInsightProjectState.Built, report.Projects.Single(project => project.Name == "Lib").State);
        Assert.Equal((1, 1), (report.Errors, report.FailedCount));
        Assert.Equal(TimeSpan.FromMilliseconds(2030), report.Total);
    }

    [Fact]
    public void TimesAboveAMinuteAreRead()
    {
        var report = Read("over-a-minute.txt");

        Assert.Equal(new TimeSpan(0, 0, 1, 2, 950), report.Total);
        Assert.Equal(TimeSpan.FromMilliseconds(62685), Assert.Single(report.Projects).Time);
        Assert.Equal(new BuildInsightTiming("WaitAfterBuild", TimeSpan.FromMilliseconds(62014), 1), report.Targets[0]);
        Assert.Equal(new BuildInsightTiming("Exec", TimeSpan.FromMilliseconds(62013), 1), report.Tasks[0]);
    }

    [Fact]
    public void AKilledBuildHasNoTimingsButListsWhatItSawAndSaysItDidNotFinish()
    {
        var measured = TimeSpan.FromSeconds(12);
        var broken = Read("killed.txt", measured: measured);
        var cancelled = Read("killed.txt", cancelled: true, measured: measured);

        Assert.Equal(BuildInsightOutcome.Unfinished, broken.Outcome);
        Assert.Equal(BuildInsightOutcome.Cancelled, cancelled.Outcome);
        Assert.False(cancelled.HasTimings);
        Assert.False(cancelled.Finished);
        Assert.Equal(measured, cancelled.Total);
        var project = Assert.Single(cancelled.Projects);
        Assert.Equal("Slow", project.Name);
        Assert.Equal(TimeSpan.Zero, project.Time);
        Assert.Empty(cancelled.Targets);
        Assert.Null(cancelled.Restore);
    }

    [Fact]
    public void AWpfProjectShowsMarkupCompilationAndHidesItsTemporaryProject()
    {
        var report = Read("wpf-first.txt");

        var project = Assert.Single(report.Projects);
        Assert.Equal(("Shop", BuildInsightProjectState.Built, TimeSpan.FromMilliseconds(1061)), (project.Name, project.State, project.Time));
        Assert.Empty(project.References);
        foreach (var name in BuildInsightFormat.MarkupTargets) Assert.Contains(report.Targets, target => target.Name == name);
        Assert.Equal(TimeSpan.FromMilliseconds(153), report.Targets.Single(target => target.Name == "GenerateTemporaryTargetAssembly").Time);
        Assert.Contains(report.Targets, target => target.Name == "ResolveAssemblyReferences");

        Assert.Equal(BuildInsightProjectState.UpToDate, Assert.Single(Read("wpf-up-to-date.txt").Projects).State);
    }

    [Fact]
    public void TimingsAreFoundInALogWithTranslatedHeadings()
    {
        // Built with DOTNET_CLI_UI_LANGUAGE=de: the timed build forces English, but the summary does not depend on it.
        var report = Read("two-projects-german.txt");

        Assert.True(report.HasTimings);
        Assert.Equal(BuildInsightOutcome.Succeeded, report.Outcome);
        Assert.Equal(TimeSpan.FromMilliseconds(2050), report.Total);
        Assert.Equal(["App", "Lib"], report.Projects.Select(project => project.Name).Order());
        Assert.All(report.Projects, project => Assert.True(project.Time > TimeSpan.Zero));
        Assert.Contains(report.Targets, target => target.Name == "CoreCompile" && target.Calls == 2);
        Assert.Equal(TimeSpan.FromMilliseconds(744), report.Restore);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("ar-SA")]
    [InlineData("")]
    public void TheCurrentCultureChangesNothing(string culture)
    {
        var expected = Read("two-projects-first.txt");
        using (BuildInsightCulture.Use(culture))
        {
            var report = Read("two-projects-first.txt");
            Assert.Equal(expected.Total, report.Total);
            Assert.Equal(expected.Projects.Select(project => (project.Path, project.Time, project.State)), report.Projects.Select(project => (project.Path, project.Time, project.State)));
            Assert.Equal(expected.Targets, report.Targets);
        }
    }

    [Fact]
    public void WindowsLineEndingsReadTheSame()
    {
        var unix = Read("two-projects-failed.txt");
        var windows = BuildInsightLogReader.Read(Log("two-projects-failed.txt").Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal), Run());

        Assert.Equal(unix.Projects.Select(project => (project.Path, project.Time, project.State, project.Errors)), windows.Projects.Select(project => (project.Path, project.Time, project.State, project.Errors)));
        Assert.Equal((unix.Total, unix.Outcome, unix.Errors), (windows.Total, windows.Outcome, windows.Errors));
    }

    [Fact]
    public void AnEmptyLogIsAnUnfinishedBuildWithNothingInIt()
    {
        var report = BuildInsightLogReader.Read("", Run(measured: TimeSpan.FromSeconds(3)));

        Assert.Equal((BuildInsightOutcome.Unfinished, false, TimeSpan.FromSeconds(3)), (report.Outcome, report.HasTimings, report.Total));
        Assert.Empty(report.Projects);
    }
}

/// <summary>Sets the current culture and UI culture of the test thread for a while.</summary>
internal sealed class BuildInsightCulture : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture, _ui = CultureInfo.CurrentUICulture;

    private BuildInsightCulture(string name)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
    }

    public static BuildInsightCulture Use(string name) => new(name);

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _ui;
    }
}
