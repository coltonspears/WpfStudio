using System.Text.Json.Serialization;

namespace WpfStudio.Core.Build.Insights;

/// <summary>How a timed build ended, as far as its log and the IDE can tell.</summary>
public enum BuildInsightOutcome
{
    Succeeded,
    Failed,
    /// <summary>The user stopped it. MSBuild writes its timings when a build ends, so a cancelled build has none.</summary>
    Cancelled,
    /// <summary>The log stops before MSBuild's closing summary: the process ended without finishing the build.</summary>
    Unfinished
}

/// <summary>What the build did with a project, read from whether its compile step ran.</summary>
public enum BuildInsightProjectState
{
    /// <summary>The compiler ran for it.</summary>
    Built,
    /// <summary>MSBuild skipped its compile step because every output was newer than every input.</summary>
    UpToDate,
    /// <summary>It reported an error, or MSBuild said it failed.</summary>
    Failed,
    /// <summary>No compile step was seen: the build only asked it questions, or stopped before it got there.</summary>
    NotCompiled
}

/// <summary>A target or task in MSBuild's performance summary: its time added over every project, and how often it ran.</summary>
public sealed record BuildInsightTiming(string Name, TimeSpan Time, int Calls);

/// <summary>
/// A project of a timed build. <paramref name="Time"/> is what MSBuild's project summary reports: it includes the time
/// the project waited while the projects it references were built, so the times of projects do not add up to the build.
/// <paramref name="References"/> are the projects this one asked MSBuild to build or query during this build.
/// </summary>
public sealed record BuildInsightProject(string Path, TimeSpan Time, int Calls, int Warnings, int Errors, BuildInsightProjectState State, IReadOnlyList<string> References)
{
    [JsonIgnore]
    public string Name => BuildInsightFormat.ProjectName(Path);
}

/// <summary>
/// What one timed build measured. <paramref name="Scope"/> and <paramref name="Configuration"/> say what was built, and
/// with <paramref name="Operation"/> and <paramref name="ScopeKey"/> (which projects were loaded, see
/// <see cref="BuildInsightScopeKey"/>) they decide which earlier run it is compared with; a run without a key (stored
/// before there was one) is compared with none. <paramref name="TargetsCutAt"/> and <paramref name="TasksCutAt"/> are set
/// when only the slowest targets or tasks are listed: a name not listed took at most that time (see
/// <see cref="BuildInsightTimings"/>); without them the lists are complete. <paramref name="HasTimings"/> is
/// false when MSBuild wrote no performance summary (a cancelled or broken-off build): the projects and diagnostics seen
/// until then are still listed, without times.
/// </summary>
public sealed record BuildInsightReport(
    string Workspace, string Scope, string Configuration, string Operation, DateTimeOffset StartedAt, TimeSpan Total,
    BuildInsightOutcome Outcome, bool HasTimings, TimeSpan? Restore,
    IReadOnlyList<BuildInsightProject> Projects, IReadOnlyList<BuildInsightTiming> Targets, IReadOnlyList<BuildInsightTiming> Tasks,
    int Warnings, int Errors, string? ScopeKey = null, TimeSpan? TargetsCutAt = null, TimeSpan? TasksCutAt = null)
{
    [JsonIgnore]
    public int BuiltCount => Projects.Count(project => project.State == BuildInsightProjectState.Built);

    [JsonIgnore]
    public int UpToDateCount => Projects.Count(project => project.State == BuildInsightProjectState.UpToDate);

    [JsonIgnore]
    public int FailedCount => Projects.Count(project => project.State == BuildInsightProjectState.Failed);

    /// <summary>MSBuild reached its closing summary, whether the build succeeded or failed.</summary>
    [JsonIgnore]
    public bool Finished => Outcome is BuildInsightOutcome.Succeeded or BuildInsightOutcome.Failed;

    /// <summary>The share of the build's wall time that <paramref name="time"/> is, from 0; more than 1 for work that ran side by side.</summary>
    public double ShareOf(TimeSpan time) => Total > TimeSpan.Zero ? time / Total : 0;
}

/// <summary>
/// What the IDE knows about a timed build besides its log: what was built, when, and how long it took by the clock.
/// <paramref name="References"/> are the project references of each project file as the loaded workspace has them: at
/// normal verbosity MSBuild does not log a project's calls into the projects it references. <paramref name="ScopeKey"/>
/// identifies the loaded projects (<see cref="BuildInsightScopeKey"/>).
/// </summary>
public sealed record BuildInsightRun(string Workspace, string Scope, string Configuration, string Operation, DateTimeOffset StartedAt, TimeSpan Measured, bool Cancelled,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? References = null, string? ScopeKey = null);

/// <summary>One plain statement about a build, with the number behind it and, where one is well established, one safe suggestion.</summary>
public sealed record BuildInsightFinding(string Rule, string Text, string? Suggestion = null);

/// <summary>
/// How the time of a project or target changed from one run to the next. When a run's list was cut and no longer holds
/// the name, its time is only known to be at most the cut's: <paramref name="BeforeAtMost"/> or <paramref name="NowAtMost"/>
/// says so, and <see cref="Before"/> or <see cref="Now"/> holds that bound.
/// </summary>
public sealed record BuildInsightChange(string Name, TimeSpan Before, TimeSpan Now, bool BeforeAtMost = false, bool NowAtMost = false)
{
    /// <summary>The change; with a bound on one side, the least it can be (zero when even its direction is unknown).</summary>
    public TimeSpan Difference => BeforeAtMost ? Max(Now - Before, TimeSpan.Zero) : NowAtMost ? Min(Now - Before, TimeSpan.Zero) : Now - Before;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}

/// <summary>A timed build next to the previous timed build of the same scope, configuration and operation.</summary>
public sealed record BuildInsightComparison(BuildInsightReport Previous, TimeSpan TotalBefore, TimeSpan TotalNow, IReadOnlyList<BuildInsightChange> Projects, IReadOnlyList<BuildInsightChange> Targets)
{
    public TimeSpan Difference => TotalNow - TotalBefore;
}
