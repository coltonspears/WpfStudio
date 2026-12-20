using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <summary>A target or task of a timed build: its time added over every project, how often it ran, and its share of the build's wall time.</summary>
public sealed record StudioBuildTimingStep(string Name, TimeSpan Time, int Calls, double Share);

/// <summary>A project of a timed build. Its time includes waiting for the projects it references, so projects do not add up to the build.</summary>
/// <param name="State">built, up_to_date, failed or not_compiled.</param>
public sealed record StudioBuildTimingProject(string Name, string Path, TimeSpan Time, double Share, string State, int Warnings, int Errors);

/// <summary>
/// The timing report of the newest timed build of the workspace (Build > Build with timing report), as its overlay shows it.
/// <paramref name="Findings"/> are the report's plain statements with their suggestions; <paramref name="Comparison"/> how it compares with
/// the previous timed build of the same scope, configuration and operation, when there is one.
/// </summary>
public sealed record StudioBuildTiming(string Scope, string Configuration, string Operation, DateTimeOffset StartedAt, TimeSpan Total, string Outcome, bool HasTimings,
    TimeSpan? Restore, IReadOnlyList<StudioBuildTimingProject> Projects, IReadOnlyList<StudioBuildTimingStep> Targets, IReadOnlyList<StudioBuildTimingStep> Tasks,
    int Warnings, int Errors, IReadOnlyList<string> Findings, string? Comparison, int EarlierRuns);

/// <summary>A project of the open workspace and the projects it references.</summary>
public sealed record StudioProjectNode(string Name, string Path, IReadOnlyList<string> References);

/// <summary>
/// A reference a project file makes itself. <paramref name="Verdict"/> is used, appears_unused, cannot_tell or not_checked, as the
/// Project dependencies view marks it; <paramref name="Reason"/> says why it cannot tell.
/// </summary>
public sealed record StudioDependency(string Kind, string Name, string Version, IReadOnlyList<string> Frameworks, string Verdict, string? Reason, string? ProjectPath);

/// <summary>One way a package reaches the project, in one target framework's restore graph: from a reference of the project file down to the package.</summary>
public sealed record StudioDependencyPath(string Framework, IReadOnlyList<string> Steps);

/// <summary>
/// What the Project dependencies view shows for one project. <paramref name="Brought"/> are the packages and projects its references bring in,
/// with versions. <paramref name="Why"/> are the ways the asked-for package reaches it, shortest first; <paramref name="WhyTruncated"/> says there are more.
/// </summary>
public sealed record StudioProjectDependencies(string Project, string ProjectPath, IReadOnlyList<string> Frameworks, IReadOnlyList<StudioDependency> References,
    IReadOnlyList<string> Brought, bool Checked, string? Note, string? CheckStatus, IReadOnlyList<StudioDependencyPath>? Why = null, bool WhyTruncated = false);

/// <summary>
/// A setting of the Project properties form: <paramref name="Source"/> says where the value comes from (not_set, project, inherited from
/// Directory.Build.props, conditioned, complex); <paramref name="Note"/> why the form shows it read-only, when it does.
/// </summary>
public sealed record StudioProjectProperty(string Page, string Name, string Label, string? Value, string Source, string? Note);

/// <param name="LaunchProfiles">The names of the launch profiles in Properties/launchSettings.json, the default first.</param>
public sealed record StudioProjectProperties(string Project, string ProjectPath, bool SdkStyle, IReadOnlyList<StudioProjectProperty> Properties, IReadOnlyList<string> LaunchProfiles, string? LaunchNote);

/// <summary>
/// The build timing report, the Project dependencies view and the Project properties form, read as the IDE's own views read them. Every
/// member may be called from any thread, and throws <see cref="InvalidOperationException"/> with a sentence for the model when it cannot answer.
/// </summary>
public interface IProjectInsightHost
{
    /// <summary>The newest timed build of the open workspace, from the history the timing report keeps; null when there is none.</summary>
    Task<StudioBuildTiming?> GetBuildTimingAsync(CancellationToken cancellationToken);
    /// <summary>Every loaded project and the projects it references.</summary>
    Task<IReadOnlyList<StudioProjectNode>> GetProjectGraphAsync(CancellationToken cancellationToken);
    /// <summary>
    /// One project's references read from its last restore; with <paramref name="check"/>, each checked against what its code and XAML use,
    /// as the view does. With <paramref name="why"/>, the ways that package or project reaches it.
    /// </summary>
    Task<StudioProjectDependencies> GetProjectDependenciesAsync(string projectPath, bool check, string? why, CancellationToken cancellationToken);
    /// <summary>The settings of the project file as the Project properties form reads them, from disk.</summary>
    Task<StudioProjectProperties> GetProjectPropertiesAsync(string projectPath, CancellationToken cancellationToken);
}

/// <param name="Seconds">Time added over every project, rounded to the millisecond.</param>
/// <param name="Percent">Share of the build's wall time; more than 100 for work that ran side by side.</param>
public sealed record BuildTimingStep(string Name, double Seconds, double Percent, int Calls);

/// <summary>A task of the build, as <see cref="BuildTimingStep"/> is a target: a type of its own, so that each list has its own schema.</summary>
public sealed record BuildTimingTask(string Name, double Seconds, double Percent, int Calls);

public sealed record BuildTimingProject(string Name, double Seconds, double Percent, string State, string Path, int? Warnings = null, int? Errors = null);

/// <param name="Outcome">succeeded, failed, cancelled or unfinished.</param>
/// <param name="HasTimings">False when MSBuild wrote no performance summary (a cancelled or broken-off build): projects are listed without times.</param>
/// <param name="EarlierRuns">Older timed builds kept for this workspace; the timing report's History lists them.</param>
public sealed record BuildTimingReport(string Started, string Scope, string Configuration, string Operation, string Outcome, double Seconds, bool HasTimings,
    IReadOnlyList<BuildTimingProject> Projects, IReadOnlyList<BuildTimingStep> Targets, IReadOnlyList<BuildTimingTask> Tasks, int Warnings, int Errors,
    double? RestoreSeconds = null, IReadOnlyList<string>? Findings = null, string? Comparison = null, int? EarlierRuns = null, bool Truncated = false, string? Note = null);

public sealed record ProjectGraphRow(string Name, string Path, IReadOnlyList<string> References, IReadOnlyList<string> ReferencedBy);

/// <param name="Verdict">used, appears_unused, cannot_tell or not_checked.</param>
public sealed record DependencyRow(string Kind, string Name, string Version, string Verdict, IReadOnlyList<string>? Frameworks = null, string? Reason = null, string? Path = null);

/// <param name="Projects">With no project given: every project and its project references, both ways.</param>
/// <param name="References">The project's own references with whether each is used.</param>
/// <param name="Brought">What its references bring in, package or project with version, at most max.</param>
/// <param name="Why">The ways the asked-for package reaches the project, shortest first.</param>
public sealed record ProjectDependencyList(string? Project = null, IReadOnlyList<string>? Frameworks = null, IReadOnlyList<DependencyRow>? References = null, int? BroughtTotal = null,
    IReadOnlyList<string>? Brought = null, IReadOnlyList<string>? Why = null, IReadOnlyList<ProjectGraphRow>? Projects = null, bool Truncated = false, string? Note = null);

public sealed record ProjectSettingRow(string Page, string Name, string Label, string Source, string? Value = null, string? Note = null);

public sealed record ProjectSettingList(string Project, string Path, string Format, IReadOnlyList<ProjectSettingRow> Properties, IReadOnlyList<string>? LaunchProfiles = null, string? Note = null);

/// <summary>Where the build's time went, what each project depends on and why, and the settings of a project, as the IDE's views show them.</summary>
public sealed class ProjectInsightToolProvider(IProjectInsightHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "project-insight";
    public string Title => "Build timing and project structure";
    public string Summary => "Read the last build's timing report, the project graph with each project's references and why a package is there, and a project's settings.";

    public string Instructions =>
        """
        build_timing reads the timing report of the newest Build with timing report; it never builds. project_dependencies without a project lists the project graph; with one, its references, whether each is used, and with package, why that package is there. project_properties reads a project's settings as its Properties form shows them; it changes nothing.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new ProjectInsightTools(host, studio));
}

internal sealed class ProjectInsightTools(IProjectInsightHost host, IStudioHost studio)
{
    [McpServerTool(Name = "build_timing", Title = "Where the last build's time went", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads the timing report of the newest timed build of the open solution (Build > Build with timing report, which the user runs; this tool never builds): how it ended and how long it took, each project with its time, share of the build and whether it was built, up to date or failed, the slowest targets and tasks added over every project, the report's findings with their suggestions, and how it compares with the previous timed build of the same scope. A project's time includes waiting for the projects it references. Use it to answer why a build is slow.")]
    public async Task<BuildTimingReport> Timing(
        [Description("At most this many projects, and as many targets and tasks, 1 to 200. Slowest first.")] int max = 20,
        CancellationToken cancellationToken = default)
    {
        var timing = await host.GetBuildTimingAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new McpException("No timed build of this solution is kept. Ask the user to run Build > Build with timing report, then call build_timing again; build_run does not record timings.");
        int most = Math.Clamp(max, 1, 200);
        var projects = timing.Projects.OrderByDescending(p => p.Time).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var targets = timing.Targets.OrderByDescending(t => t.Time).ToArray();
        var tasks = timing.Tasks.OrderByDescending(t => t.Time).ToArray();
        bool truncated = projects.Length > most || targets.Length > most || tasks.Length > most;
        return new(ToolInput.Time(timing.StartedAt), timing.Scope, timing.Configuration, timing.Operation, timing.Outcome, Seconds(timing.Total), timing.HasTimings,
            [.. projects.Take(most).Select(p => new BuildTimingProject(p.Name, Seconds(p.Time), Percent(p.Share), p.State, p.Path, p.Warnings > 0 ? p.Warnings : null, p.Errors > 0 ? p.Errors : null))],
            [.. targets.Take(most).Select(Step)], [.. tasks.Take(most).Select(task => new BuildTimingTask(task.Name, Seconds(task.Time), Percent(task.Share), task.Calls))], timing.Warnings, timing.Errors,
            timing.Restore is { } restore ? Seconds(restore) : null, timing.Findings.Count == 0 ? null : [.. timing.Findings.Take(20).Select(f => ToolInput.Clip(f, 600)!)],
            ToolInput.Clip(timing.Comparison, 1000), timing.EarlierRuns > 0 ? timing.EarlierRuns : null, truncated,
            !timing.HasTimings ? "MSBuild wrote no performance summary for this build (it was cancelled or did not finish), so only the projects are listed. Ask the user for a new timed build."
            : truncated ? "Only the slowest are listed; raise max to see more." : null);
    }

    [McpServerTool(Name = "project_dependencies", Title = "Project graph and why a package is referenced", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads what the IDE's Project dependencies view shows. Without project: every loaded project with the projects it references and the projects that reference it. With project: its own project and package references with the versions restore chose, and whether each is used, appears unused or cannot be told (and why), checked against what its compiled code and XAML use; and the packages and projects those references bring in, from its last restore (obj/project.assets.json). With package as well: every way that package reaches the project, shortest first, per target framework. It reads restore output and asks the language service; it restores nothing and changes nothing. Use by reflection or by name at run time is never visible, so check before removing a reference that appears unused.")]
    public async Task<ProjectDependencyList> Dependencies(
        [Description("The project: its name, file name or path. Leave out for the project graph.")] string? project = null,
        [Description("A package or project name: list the ways it reaches the project.")] string? package = null,
        [Description("Check each reference against what the code uses. Takes a moment for a large project.")] bool checkUse = true,
        [Description("At most this many references, brought-in packages and paths, 1 to 500.")] int max = 100,
        CancellationToken cancellationToken = default)
    {
        int most = Math.Clamp(max, 1, 500);
        if (string.IsNullOrWhiteSpace(project))
        {
            if (!string.IsNullOrWhiteSpace(package)) throw new McpException("package needs project: the project whose references to follow.");
            var graph = await host.GetProjectGraphAsync(cancellationToken).ConfigureAwait(false);
            if (graph.Count == 0) throw new McpException(ToolInput.NoWorkspace);
            var rows = graph.OrderBy(node => node.Name, StringComparer.OrdinalIgnoreCase).Select(node => new ProjectGraphRow(node.Name, node.Path,
                [.. node.References.Select(Name).Order(StringComparer.OrdinalIgnoreCase)],
                [.. graph.Where(other => other.References.Any(reference => ToolInput.SamePath(reference, node.Path))).Select(other => other.Name).Order(StringComparer.OrdinalIgnoreCase)])).ToArray();
            return new(Projects: [.. rows.Take(most)], Truncated: rows.Length > most, Note: rows.Length > most ? $"{rows.Length - most} more projects are not listed; raise max." : null);
        }
        var chosen = await ToolInput.ProjectAsync(studio, project, cancellationToken).ConfigureAwait(false);
        string? wanted = string.IsNullOrWhiteSpace(package) ? null : package.Trim();
        var found = await host.GetProjectDependenciesAsync(chosen.ProjectPath, checkUse, wanted, cancellationToken).ConfigureAwait(false);
        var references = found.References.OrderBy(r => r.Kind, StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var why = found.Why?.Take(most).Select(path => (found.Frameworks.Count > 1 ? path.Framework + ": " : "") + (path.Steps.Count == 1 ? path.Steps[0] + " (the project file references it)" : string.Join(" → ", path.Steps))).ToArray();
        var notes = new List<string>();
        if (found.Note is { } note) notes.Add(note);
        if (found.CheckStatus is { } status) notes.Add(status);
        if (wanted is not null && why is { Length: 0 }) notes.Add($"{wanted} is not in the project's restore graph" + (found.References.Count > 0 ? ", or only references the SDK adds bring it in." : "."));
        if (wanted is not null && found.WhyTruncated) notes.Add("There are more ways than these; the shortest are listed.");
        bool truncated = references.Length > most || found.Brought.Count > most || found.WhyTruncated;
        if (references.Length > most || found.Brought.Count > most) notes.Add("Some lists were cut; raise max to see more.");
        if (checkUse && references.Any(r => r.Verdict == "appears_unused")) notes.Add("Use by reflection or by name at run time is not visible: check before removing a reference that appears unused.");
        return new(found.Project, found.Frameworks,
            [.. references.Take(most).Select(r => new DependencyRow(r.Kind.ToLowerInvariant(), r.Name, r.Version, r.Verdict, r.Frameworks.Count == 0 || r.Frameworks.Count == found.Frameworks.Count ? null : r.Frameworks, ToolInput.Clip(r.Reason, 500), r.ProjectPath))],
            found.Brought.Count, [.. found.Brought.Take(most)], why, Truncated: truncated, Note: notes.Count == 0 ? null : string.Join(" ", notes));
    }

    [McpServerTool(Name = "project_properties", Title = "A project's settings", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads a project's settings as the IDE's Project properties form shows them, from the project file on disk: target frameworks, output type, assembly name, root namespace, nullable, language version, warnings, platform, package, publish and signing settings, each with its page, its value and where the value comes from (project: set in the project file; inherited: from Directory.Build.props; conditioned: set under a condition such as a configuration, shown read-only; complex: written with markup or comments, shown read-only; not_set: the SDK's default applies). Also the names of its launch profiles. It changes nothing; credentials (in a URL, a connection string or a command-line option) are never returned.")]
    public async Task<ProjectSettingList> Properties(
        [Description("The project: its name, file name or path.")] string project,
        [Description("Only settings of this page: Application, Build, Package, Publish or Signing.")] string? page = null,
        [Description("Also list the settings the project does not set, where the SDK's default applies.")] bool includeNotSet = false,
        CancellationToken cancellationToken = default)
    {
        var chosen = await ToolInput.ProjectAsync(studio, project, cancellationToken).ConfigureAwait(false);
        var read = await host.GetProjectPropertiesAsync(chosen.ProjectPath, cancellationToken).ConfigureAwait(false);
        string? onPage = string.IsNullOrWhiteSpace(page) ? null : page.Trim();
        if (onPage is not null && !read.Properties.Any(p => p.Page.Equals(onPage, StringComparison.OrdinalIgnoreCase)))
            throw new McpException($"The form has no page '{onPage}'. Its pages are: {string.Join(", ", read.Properties.Select(p => p.Page).Distinct(StringComparer.OrdinalIgnoreCase))}.");
        var rows = read.Properties.Where(p => (onPage is null || p.Page.Equals(onPage, StringComparison.OrdinalIgnoreCase)) && (includeNotSet || p.Source != "not_set"))
            .Select(p => new ProjectSettingRow(p.Page, p.Name, p.Label, p.Source, ToolInput.Clip(WithoutCredentials(p.Value), 1000), ToolInput.Clip(WithoutCredentials(p.Note), 500))).ToArray();
        return new(read.Project, read.ProjectPath, read.SdkStyle ? "sdk" : "legacy", rows, read.LaunchProfiles.Count == 0 ? null : [.. read.LaunchProfiles.Take(50)],
            read.LaunchNote ?? (rows.Length == 0 ? "Nothing on this page is set in the project; includeNotSet lists the defaults." : null));
    }

    /// <summary>
    /// A value with every credential it may carry replaced by <see cref="ApiClientTools.Redacted"/>, so that none reaches the model: the user
    /// information of each URL (<c>scheme://user:password@host</c>, found by its structure, whatever characters it holds), the values of
    /// connection-string and NuGet keys that hold a secret or a login (<c>Password=</c>, <c>Pwd=</c>, <c>User ID=</c>, <c>AccountKey=</c>,
    /// <c>ClearTextPassword=</c>…), and the values of command-line options that pass one (<c>--password</c>, <c>--api-key</c>, <c>--token</c>…).
    /// </summary>
    internal static string? WithoutCredentials(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        string result = WithoutUserInformation(value);
        result = SecretPair.Replace(result, match => match.Groups["value"].Length == 0 ? match.Value
            : match.Value[..(match.Groups["value"].Index - match.Index)] + ApiClientTools.Redacted);
        return SecretOption.Replace(result, match => match.Groups["flag"].Value + match.Groups["separator"].Value + ApiClientTools.Redacted);
    }

    /// <summary>
    /// Each URL's user information replaced: everything between <c>://</c> and the last <c>@</c> before the authority ends, at the first
    /// <c>/</c>, <c>?</c>, <c>#</c> or line break. A password may hold any character, an <c>@</c> or a <c>;</c> included, so the authority is
    /// found by where it ends, never by which characters it may hold. Erring this way can hide text that is not a credential, never show one.
    /// </summary>
    private static string WithoutUserInformation(string value)
    {
        var text = new System.Text.StringBuilder(value.Length);
        int copied = 0;
        foreach (System.Text.RegularExpressions.Match scheme in UrlScheme.Matches(value))
        {
            int start = scheme.Index + scheme.Length;
            if (start < copied) continue;
            int end = value.IndexOfAny(['/', '?', '#', '\r', '\n'], start);
            if (end < 0) end = value.Length;
            int at = value.LastIndexOf('@', end - 1, end - start);
            if (at < start) continue;
            text.Append(value, copied, start - copied).Append(ApiClientTools.Redacted);
            copied = at;
        }
        return copied == 0 ? value : text.Append(value, copied, value.Length - copied).ToString();
    }

    private static readonly System.Text.RegularExpressions.Regex UrlScheme = new(@"[A-Za-z][A-Za-z0-9+.\-]*://", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary><c>Key=value</c> as connection strings, MSBuild <c>-p:</c> arguments and NuGet settings write it, for keys that hold a secret or a login.</summary>
    private static readonly System.Text.RegularExpressions.Regex SecretPair = new(
        @"(?<![A-Za-z0-9_])(?:cleartextpassword|password|pwd|user\s*id|uid|account\s*key|shared\s*access\s*(?:key|signature)|client\s*secret|api[\s_-]?key|access[\s_-]?token|token|secret)\s*=\s*(?<value>""[^""]*""|'[^']*'|[^;\r\n]*)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>A command-line option that passes a secret, with its value after a space or <c>=</c>.</summary>
    private static readonly System.Text.RegularExpressions.Regex SecretOption = new(
        @"(?<flag>(?<![A-Za-z0-9_-])--?(?:password|pwd|api-?key|access-token|token|client-secret|secret))(?<separator>\s*=\s*|\s+)(?<value>""[^""]*""|'[^']*'|\S+)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static BuildTimingStep Step(StudioBuildTimingStep step) => new(step.Name, Seconds(step.Time), Percent(step.Share), step.Calls);
    private static double Seconds(TimeSpan time) => Math.Round(time.TotalSeconds, 3);
    private static double Percent(double share) => Math.Round(share * 100, 1);
    private static string Name(string path) => Path.GetFileNameWithoutExtension(path);
}
