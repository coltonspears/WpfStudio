using System.Globalization;
using WpfStudio.Core.Build.Insights;
using static WpfStudio.Core.Tests.Build.Insights.BuildInsightRulesTests;

namespace WpfStudio.Core.Tests.Build.Insights;

public sealed class BuildInsightWriterTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [Fact]
    public void TheTextIsATableToPasteWithTheHeadlineAndWhatStandsOut()
    {
        var report = BuildInsightLogReaderTests.Read("two-projects-first.txt");
        var text = BuildInsightWriter.ToText(report, BuildInsightRules.Evaluate(report, Invariant), null, Invariant);
        var lines = text.Split(Environment.NewLine);

        Assert.Equal("Build of Shop.sln (Debug) succeeded in 1.8 s", lines[0]);
        Assert.Equal("2 projects: 2 built, 0 up to date, 0 failed · 1 warning, 0 errors", lines[1]);
        Assert.Equal("Restore: 951 ms", lines[2]);
        Assert.Contains("What stands out", lines);
        var projects = Array.IndexOf(lines, "Projects");
        Assert.Equal(["Project    Time  Share  State  Warnings  Errors", "-------  ------  -----  -----  --------  ------", "App      617 ms    34%  Built         1       0", "Lib      150 ms     8%  Built         0       0"],
            lines[(projects + 1)..(projects + 5)]);
        Assert.Contains("Slowest targets", lines);
        Assert.Contains("Slowest tasks", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("Compared with", StringComparison.Ordinal));
    }

    [Fact]
    public void TheTextOfACancelledBuildSaysItDidNotFinishAndHasNoTimings()
    {
        var report = BuildInsightLogReaderTests.Read("killed.txt", cancelled: true, measured: TimeSpan.FromSeconds(12));
        var text = BuildInsightWriter.ToText(report, BuildInsightRules.Evaluate(report, Invariant), null, Invariant);

        Assert.StartsWith("Build of Shop.sln (Debug) was cancelled after 12.0 s: the build did not finish", text, StringComparison.Ordinal);
        Assert.Matches(@"(?m)^Slow\s+-\s+-\s+Built\s+0\s+0\r?$", text);
        Assert.DoesNotContain("Slowest targets", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTextComparesWithThePreviousRun()
    {
        var first = BuildInsightLogReaderTests.Read("two-projects-first.txt");
        var second = BuildInsightLogReaderTests.Read("two-projects-up-to-date.txt");
        var text = BuildInsightWriter.ToText(second, [], BuildInsightCompare.Compare(first, second), Invariant);

        Assert.Contains("1.8 s then, 1.1 s now (-670 ms)", text, StringComparison.Ordinal);
        Assert.Contains("Projects that changed most", text, StringComparison.Ordinal);
        Assert.Contains("App   617 ms  266 ms  -351 ms", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCsvUsesInvariantNumbersWhateverTheCultureAndQuotesWhatNeedsIt()
    {
        var report = Report(10, [Project("App", 6.4), new BuildInsightProject("/src/A, \"B\"/=Odd.csproj", TimeSpan.FromMilliseconds(1500.4), 2, 1, 0, BuildInsightProjectState.UpToDate, [])],
            [("CoreCompile", 2.25)]);
        string csv;
        using (BuildInsightCulture.Use("de-DE")) csv = BuildInsightWriter.ToCsv(report);
        var lines = csv.Split(Environment.NewLine);

        Assert.Equal("Kind,Name,Milliseconds,Calls,Share,State,Warnings,Errors", lines[0]);
        Assert.Equal("Project,/src/App/App.csproj,6400,1,0.64,Built,0,0", lines[1]);
        Assert.Equal("Project,\"/src/A, \"\"B\"\"/=Odd.csproj\",1500,2,0.15,Up to date,1,0", lines[2]);
        Assert.Equal("Target,CoreCompile,2250,1,0.225,,,", lines[3]);
        Assert.Equal("", lines[^1]);
    }

    [Fact]
    public void ACsvFieldIsNeverReadAsAFormula() =>
        Assert.Contains("Target,'=HYPERLINK(1),", BuildInsightWriter.ToCsv(Report(1, [], [("=HYPERLINK(1)", 0.5)])), StringComparison.Ordinal);
}
