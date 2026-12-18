namespace WpfStudio.Core.Build.Insights;

/// <summary>
/// "What stands out": plain statements about a timed build, each from one rule with a fixed threshold, each naming the
/// number behind it. A rule says only what the measurements show; a suggestion is added only where one is well
/// established and safe. When no rule applies, that is said too.
/// </summary>
public static class BuildInsightRules
{
    /// <summary>One project's time above this share of the build.</summary>
    public const double DominantProjectShare = 0.5;
    /// <summary>XAML markup compilation (both passes and the temporary assembly) above this share.</summary>
    public const double MarkupShare = 0.25;
    /// <summary>Reference resolution above this share, and at least <see cref="MinimumNotable"/>.</summary>
    public const double ReferenceShare = 0.2;
    /// <summary>Copying files to the output folders above this share, and at least <see cref="MinimumNotable"/>.</summary>
    public const double CopyShare = 0.2;
    /// <summary>A part of the build shorter than this is not worth a statement, whatever its share.</summary>
    public static readonly TimeSpan MinimumNotable = TimeSpan.FromSeconds(1);
    /// <summary>The restore is compared with the rest of the build only from this length.</summary>
    public static readonly TimeSpan MinimumRestore = TimeSpan.FromSeconds(1);

    public static IReadOnlyList<BuildInsightFinding> Evaluate(BuildInsightReport report, IFormatProvider? culture = null)
    {
        string Time(TimeSpan time) => BuildInsightFormat.Duration(time, culture);
        string Share(TimeSpan time) => BuildInsightFormat.Percent(report.ShareOf(time), culture);
        if (!report.HasTimings)
            return [new("NoTimings", report.Outcome == BuildInsightOutcome.Cancelled
                ? $"The build was cancelled after {Time(report.Total)}. MSBuild writes its timings when a build ends, so only the projects and diagnostics seen until then are listed."
                : $"The build did not finish: it stopped after {Time(report.Total)}, before MSBuild wrote its timings. Only the projects and diagnostics seen until then are listed.")];

        var findings = new List<BuildInsightFinding>();
        TimeSpan Target(string name) => report.Targets.FirstOrDefault(target => target.Name == name)?.Time ?? TimeSpan.Zero;

        if (report.Projects.Count > 1 && report.Projects.MaxBy(project => project.Time) is { } top && report.ShareOf(top.Time) > DominantProjectShare)
        {
            var waited = top.References.Count switch
            {
                0 => "",
                1 => ", counting the time it waited for the project it references",
                var count => $", counting the time it waited for the {count} projects it references",
            };
            findings.Add(new("DominantProject", $"{top.Name} took {Time(top.Time)}, {Share(top.Time)} of the build{waited}.",
                "While you work in one project, Ctrl+B (Build > Build and the project's name) builds that project and the projects it references, not the whole solution."));
        }

        var markup = BuildInsightFormat.MarkupTargets.Select(Target).Aggregate(TimeSpan.Zero, (sum, time) => sum + time);
        if (markup > TimeSpan.Zero && report.ShareOf(markup) > MarkupShare)
            findings.Add(new("Markup", $"XAML markup compilation took {Time(markup)}, {Share(markup)} of the build: first pass {Time(Target("MarkupCompilePass1"))}, " +
                $"temporary assembly {Time(Target("GenerateTemporaryTargetAssembly"))}, second pass {Time(Target("MarkupCompilePass2"))}."));

        var references = Target("ResolveAssemblyReferences");
        if (references >= MinimumNotable && report.ShareOf(references) > ReferenceShare)
            findings.Add(new("References", $"Reference resolution (ResolveAssemblyReferences) took {Time(references)}, {Share(references)} of the build."));

        var copying = BuildInsightFormat.CopyTargets.Select(Target).Aggregate(TimeSpan.Zero, (sum, time) => sum + time);
        if (copying >= MinimumNotable && report.ShareOf(copying) > CopyShare)
            findings.Add(new("Copying", $"Copying files to the output folders took {Time(copying)}, {Share(copying)} of the build."));

        if (report.Restore is { } restore && restore >= MinimumRestore && restore > report.Total - restore)
            findings.Add(new("Restore", $"The package restore took {Time(restore)}, longer than the rest of the build ({Time(report.Total - restore)})."));

        var compiled = report.Projects.Where(project => project.State is BuildInsightProjectState.Built or BuildInsightProjectState.UpToDate).ToArray();
        if (report.Finished && compiled.Length > 0 && compiled.All(project => project.State == BuildInsightProjectState.UpToDate))
            findings.Add(new("NothingCompiled", compiled.Length == 1
                ? $"Nothing was compiled: {compiled[0].Name} was up to date. The {Time(report.Total)} went to checking it."
                : $"Nothing was compiled: all {compiled.Length} projects were up to date. The {Time(report.Total)} went to checking them."));

        if (findings.Count == 0)
            findings.Add(new("NothingStandsOut", $"Nothing stands out: no project took more than half of the {Time(report.Total)}, and neither XAML markup compilation, " +
                "reference resolution, copying files nor the restore took an unusual share of it."));
        return findings;
    }
}
