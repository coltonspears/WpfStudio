using System.Globalization;
using WpfStudio.Core.Build.Insights;

namespace WpfStudio.Core.Tests.Build.Insights;

public sealed class BuildInsightRulesTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    internal static BuildInsightProject Project(string name, double seconds, BuildInsightProjectState state = BuildInsightProjectState.Built, params string[] references) =>
        new($"/src/{name}/{name}.csproj", TimeSpan.FromSeconds(seconds), 1, 0, 0, state, references);

    internal static BuildInsightReport Report(double total, BuildInsightProject[] projects, (string Name, double Seconds)[]? targets = null, double? restore = null,
        BuildInsightOutcome outcome = BuildInsightOutcome.Succeeded, bool hasTimings = true, DateTimeOffset? started = null, string scope = "Shop.sln", string operation = "Build", string? scopeKey = "all") =>
        new("/src/Shop.sln", scope, "Debug", operation, started ?? new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromSeconds(total), outcome, hasTimings,
            restore is { } value ? TimeSpan.FromSeconds(value) : null, projects,
            [.. (targets ?? []).Select(target => new BuildInsightTiming(target.Name, TimeSpan.FromSeconds(target.Seconds), 1)).OrderByDescending(target => target.Time)], [], 0, 0, scopeKey);

    private static BuildInsightFinding Only(BuildInsightReport report, string rule) => Assert.Single(BuildInsightRules.Evaluate(report, Invariant), finding => finding.Rule == rule);

    [Fact]
    public void OneProjectTakingMoreThanHalfIsNamedWithItsShare()
    {
        var finding = Only(Report(10, [Project("App", 6.4), Project("Lib", 2)]), "DominantProject");

        Assert.Equal("App took 6.4 s, 64% of the build.", finding.Text);
        Assert.Contains("Ctrl+B", finding.Suggestion);
    }

    [Fact]
    public void ADominantProjectWithReferencesSaysItsTimeIncludesWaitingForThem()
    {
        var finding = Only(Report(10, [Project("App", 9, references: ["/src/Lib/Lib.csproj", "/src/Data/Data.csproj"]), Project("Lib", 2), Project("Data", 1)]), "DominantProject");

        Assert.Equal("App took 9.0 s, 90% of the build, counting the time it waited for the 2 projects it references.", finding.Text);
    }

    [Fact]
    public void HalfOrASingleProjectIsNotDominant()
    {
        Assert.DoesNotContain(BuildInsightRules.Evaluate(Report(10, [Project("App", 5), Project("Lib", 5)]), Invariant), finding => finding.Rule == "DominantProject");
        Assert.DoesNotContain(BuildInsightRules.Evaluate(Report(10, [Project("App", 9.5)]), Invariant), finding => finding.Rule == "DominantProject");
    }

    [Fact]
    public void XamlMarkupCompilationAboveAQuarterIsBrokenDownIntoItsParts()
    {
        var finding = Only(Report(10, [Project("App", 4)], [("MarkupCompilePass1", 1.2), ("GenerateTemporaryTargetAssembly", 1.5), ("MarkupCompilePass2", 0.3), ("CoreCompile", 2)]), "Markup");

        Assert.Equal("XAML markup compilation took 3.0 s, 30% of the build: first pass 1.2 s, temporary assembly 1.5 s, second pass 300 ms.", finding.Text);
        Assert.Null(finding.Suggestion);
        Assert.DoesNotContain(BuildInsightRules.Evaluate(Report(10, [Project("App", 4)], [("MarkupCompilePass1", 2.5)]), Invariant), item => item.Rule == "Markup");
    }

    [Fact]
    public void ReferenceResolutionIsNamedWhenItIsLargeInShareAndInTime()
    {
        Assert.Equal("Reference resolution (ResolveAssemblyReferences) took 2.5 s, 25% of the build.",
            Only(Report(10, [Project("App", 4)], [("ResolveAssemblyReferences", 2.5)]), "References").Text);
        // A large share of a short build is not worth a statement.
        Assert.DoesNotContain(BuildInsightRules.Evaluate(Report(2, [Project("App", 1)], [("ResolveAssemblyReferences", 0.9)]), Invariant), item => item.Rule == "References");
    }

    [Fact]
    public void CopyingFilesIsNamedWhenItTakesAFifth()
    {
        Assert.Equal("Copying files to the output folders took 2.5 s, 25% of the build.",
            Only(Report(10, [Project("App", 4)], [("_CopyFilesMarkedCopyLocal", 2), ("CopyFilesToOutputDirectory", 0.5)]), "Copying").Text);
    }

    [Fact]
    public void ARestoreLongerThanTheRestOfTheBuildIsNamed()
    {
        Assert.Equal("The package restore took 6.0 s, longer than the rest of the build (4.0 s).", Only(Report(10, [Project("App", 4)], restore: 6), "Restore").Text);
        Assert.DoesNotContain(BuildInsightRules.Evaluate(Report(10, [Project("App", 4)], restore: 5), Invariant), item => item.Rule == "Restore");
        Assert.DoesNotContain(BuildInsightRules.Evaluate(Report(1.5, [Project("App", 1)], restore: 0.9), Invariant), item => item.Rule == "Restore");
    }

    [Fact]
    public void ABuildThatCompiledNothingSaysWhereTheTimeWent()
    {
        Assert.Equal("Nothing was compiled: all 2 projects were up to date. The 1.1 s went to checking them.",
            Only(Report(1.13, [Project("App", 0.3, BuildInsightProjectState.UpToDate), Project("Lib", 0.1, BuildInsightProjectState.UpToDate)]), "NothingCompiled").Text);
        Assert.DoesNotContain(BuildInsightRules.Evaluate(Report(1, [Project("App", 0.3, BuildInsightProjectState.UpToDate), Project("Lib", 0.1)]), Invariant), item => item.Rule == "NothingCompiled");
    }

    [Fact]
    public void WhenNoRuleAppliesNothingStandsOut()
    {
        var finding = Assert.Single(BuildInsightRules.Evaluate(Report(10, [Project("App", 4), Project("Lib", 3)], [("CoreCompile", 3)], restore: 1), Invariant));

        Assert.Equal("NothingStandsOut", finding.Rule);
        Assert.StartsWith("Nothing stands out: no project took more than half of the 10.0 s", finding.Text, StringComparison.Ordinal);
        Assert.Null(finding.Suggestion);
    }

    [Fact]
    public void ABuildWithoutTimingsSaysWhyAndNothingElse()
    {
        var cancelled = Assert.Single(BuildInsightRules.Evaluate(Report(12, [Project("App", 0)], outcome: BuildInsightOutcome.Cancelled, hasTimings: false), Invariant));
        var broken = Assert.Single(BuildInsightRules.Evaluate(Report(12, [Project("App", 0)], outcome: BuildInsightOutcome.Unfinished, hasTimings: false), Invariant));

        Assert.Equal("The build was cancelled after 12.0 s. MSBuild writes its timings when a build ends, so only the projects and diagnostics seen until then are listed.", cancelled.Text);
        Assert.StartsWith("The build did not finish: it stopped after 12.0 s", broken.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRulesReadTheCapturedBuilds()
    {
        Assert.Contains(BuildInsightRules.Evaluate(BuildInsightLogReaderTests.Read("two-projects-up-to-date.txt"), Invariant), finding => finding.Rule == "NothingCompiled");
        // The 62 s wait is in a target of the only project; no rule is about a target of the user's own.
        Assert.Equal("NothingStandsOut", Assert.Single(BuildInsightRules.Evaluate(BuildInsightLogReaderTests.Read("over-a-minute.txt"), Invariant)).Rule);
        // A first build of a small solution: App's 617 ms are 34% of the 1.8 s, and the 951 ms restore is below a second.
        Assert.Equal("NothingStandsOut", Assert.Single(BuildInsightRules.Evaluate(BuildInsightLogReaderTests.Read("two-projects-first.txt"), Invariant)).Rule);
    }
}
