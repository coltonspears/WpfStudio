using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts;

namespace WpfStudio.Mcp.Tools;

public enum BuildAction { Build, Rebuild, Clean, Restore }

/// <param name="ProjectPath">The project to build, or null for the whole solution.</param>
/// <param name="Configuration">One of the IDE's configurations, or null for the one selected there.</param>
/// <param name="SaveDocuments">The user lets tools save open documents; without it the build is refused while one has unsaved edits.</param>
public sealed record BuildCall(BuildAction Action, string? ProjectPath, string? Configuration, bool SaveDocuments = false);

/// <summary>How a build ended, with everything it reported.</summary>
/// <param name="Target">The solution or project file that was built.</param>
public sealed record BuildReport(BuildAction Action, string Target, string Configuration, bool Succeeded, bool Cancelled, int ExitCode, TimeSpan Duration,
    DateTimeOffset FinishedAt, IReadOnlyList<WorkspaceDiagnostic> Diagnostics);

/// <param name="Running">A build, a test run, a launch or a solution load holds the workspace.</param>
/// <param name="Activity">What the IDE's status bar says it is doing.</param>
/// <param name="Last">The last build build_run ran to its end in this session.</param>
public sealed record BuildActivity(bool Running, string? Activity, string Configuration, IReadOnlyList<string> Configurations, BuildReport? Last);

/// <summary>The IDE's build. Every member may be called from any thread.</summary>
public interface IBuildHost
{
    /// <summary>Builds through the IDE, so that its Output and Problems panes show the build, and returns when it ended.</summary>
    /// <exception cref="InvalidOperationException">Another operation holds the workspace, or nothing is open; the message says which.</exception>
    Task<BuildReport> RunAsync(BuildCall call, IProgress<StudioProgress> progress, CancellationToken cancellationToken);
    /// <summary>Cancels whatever build, test run or launch is running. False when nothing was.</summary>
    Task<bool> CancelAsync(CancellationToken cancellationToken);
    Task<BuildActivity> GetActivityAsync(CancellationToken cancellationToken);
}

public enum ProblemSeverity { Error, Warning, Info }

/// <summary>Where a problem was found: by analysing the code as it is now, by analysing XAML, or by the last build.</summary>
public enum ProblemOrigin { Live, Xaml, Build }

/// <param name="Code">The diagnostic's id, such as CS0103.</param>
/// <param name="Path">Full path of the file, when the problem is in one.</param>
/// <param name="Line">1-based.</param>
/// <param name="Column">1-based.</param>
/// <param name="Project">The project's name.</param>
public sealed record ProblemRow(ProblemSeverity Severity, string Message, string? Code = null, string? Path = null, int? Line = null, int? Column = null, string? Project = null, ProblemOrigin? Origin = null);

/// <param name="Target">The solution or project file that was built.</param>
/// <param name="Diagnostics">Errors first. When <paramref name="Truncated"/>, problems_list has the rest, with origin build.</param>
public sealed record BuildOutcome(string Operation, string Target, string Configuration, bool Succeeded, bool Cancelled, int ExitCode, double DurationSeconds, string FinishedAt,
    int Errors, int Warnings, IReadOnlyList<ProblemRow> Diagnostics, bool Truncated, string? Note = null);

/// <param name="Running">The IDE is building, testing, launching or loading; build_run and tests_run are refused until it ends.</param>
/// <param name="Configuration">The configuration selected in the IDE, which build_run uses unless told otherwise.</param>
public sealed record BuildStatus(bool Running, string Configuration, IReadOnlyList<string> Configurations, string? Activity = null, BuildOutcome? LastBuild = null, string? Note = null);

/// <summary>Building the open solution through the IDE.</summary>
public sealed class BuildToolProvider(IBuildHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "build";
    public string Title => "Build";
    public string Summary => "Build, rebuild, clean or restore the open solution or one project, and read how the build ended.";
    public string Instructions =>
        """
        You edit files with your own tools; WpfStudio reads them from disk and analyses them as you go. The loop for a change:
        1. editor_state first when the user is working in the IDE: a file listed there as dirty has edits that are not on disk yet. editor_read shows them. Only the user saves them, unless they turned on 'Agents may save open documents' (Settings > Agents (MCP)): then editor_save_all writes them, and build_run, tests_run and debug_start save first. Without it those refuse while a document has unsaved edits, and name them.
        2. After editing, problems_list (or code_diagnostics for one file) says whether the code compiles, without building. It is the fast check: use it after every edit.
        3. build_run builds for real, through the IDE, and returns the errors and warnings. tests_run then runs the tests; tests_results has the failures in full.
        4. For a failure you cannot explain from the code: debug_set_breakpoint, debug_start, then debug_state and debug_evaluate where it stops.
        build_run and tests_run run the user's code and build scripts, so they are offered only when the user allowed building and testing under Settings > Agents (MCP). Without them, problems_list is how you know your edit compiles, and the user builds.
        One build, test run or launch runs at a time, the user's included: build_status says whether one is running, and a refused call says so too. Wait for it or ask the user; build_cancel stops it.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new BuildTools(host, studio, options));
}

internal sealed class BuildTools(IBuildHost host, IStudioHost studio, StudioMcpOptions options)
{
    private const int MostDiagnostics = 200;

    [McpServerTool(Name = "build_run", Title = "Build the solution or a project", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Build)]
    [Description("Builds the open solution, or one project, through the IDE and waits for the end: the user sees the build in the Output and Problems panes. Returns whether it succeeded, the exit code, the duration, and the errors and warnings with file, line and column, errors first. When the user turned on 'Agents may save open documents', unsaved editor documents are saved first, as for the user's own build; otherwise the build is refused while a document has unsaved edits, and the refusal names them. It is refused, not queued, while another build, test run or launch is running; build_status says what is. Cancelling the call cancels the build. Use problems_list for a quick check after an edit and this when you need the real build; tests_run builds what it needs by itself.")]
    public async Task<BuildOutcome> Run(
        [Description("A project to build instead of the whole solution: its name or its path, from studio_get_workspace.")] string? project = null,
        [Description("build, rebuild (clean, then build), clean or restore (NuGet packages).")] BuildAction operation = BuildAction.Build,
        [Description("A build configuration such as Debug or Release, from build_status. Omit to use the one selected in the IDE.")] string? configuration = null,
        [Description("At most this many errors and warnings in the result, 1 to 200.")] int maxDiagnostics = 50,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string? projectPath = string.IsNullOrWhiteSpace(project) ? null : (await ToolInput.ProjectAsync(studio, project, cancellationToken).ConfigureAwait(false)).ProjectPath;
        if (string.IsNullOrWhiteSpace(configuration)) configuration = null;
        else
        {
            var known = (await host.GetActivityAsync(cancellationToken).ConfigureAwait(false)).Configurations;
            configuration = known.FirstOrDefault(c => c.Equals(configuration.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new McpException($"The solution has no configuration '{configuration.Trim()}'. It has: {string.Join(", ", known)}.");
        }
        var report = await ToolInput.WithProgressAsync(narration => host.RunAsync(new(operation, projectPath, configuration, options.AllowSaveDocuments), narration, cancellationToken),
            progress, Name(operation), cancellationToken).ConfigureAwait(false);
        return Outcome(report, Math.Clamp(maxDiagnostics, 1, MostDiagnostics));
    }

    [McpServerTool(Name = "build_cancel", Title = "Cancel the running build or test run", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Cancels the build, test run or launch that is running in the IDE, whoever started it: the same as the IDE's Cancel button. The cancelled call returns with cancelled set. Use it when a build you no longer need blocks the next one; ask the user before cancelling something you did not start.")]
    public async Task<Done> Cancel(CancellationToken cancellationToken) =>
        new(await host.CancelAsync(cancellationToken).ConfigureAwait(false) ? "Cancelling. build_status says when the IDE is free again." : "Nothing was running.");

    [McpServerTool(Name = "build_status", Title = "Build state and last build", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Says whether the IDE is building, testing, launching or loading right now, which build configurations the solution has and which is selected, and how the last build_run of this session ended, with its first errors. Use it before build_run or tests_run when a call was refused as busy. For a build the user ran, problems_list with origin build has what it reported.")]
    public async Task<BuildStatus> Status(CancellationToken cancellationToken)
    {
        var activity = await host.GetActivityAsync(cancellationToken).ConfigureAwait(false);
        string? note = options.Allows(McpAccess.Build) ? null : "You cannot start a build or a test run: " + ToolInput.AllowBuildHint + " problems_list still says whether the code compiles.";
        return new(activity.Running, activity.Configuration, activity.Configurations, activity.Running ? activity.Activity ?? "Working" : null,
            activity.Last is null ? null : Outcome(activity.Last, 20), note);
    }

    private static BuildOutcome Outcome(BuildReport report, int most)
    {
        var all = report.Diagnostics;
        int errors = all.Count(d => ToolInput.Severity(d.Severity) == ProblemSeverity.Error), warnings = all.Count(d => ToolInput.Severity(d.Severity) == ProblemSeverity.Warning);
        var rows = ToolInput.MostSevereFirst(all, d => d).Take(most).Select(d => ToolInput.Row(d)).ToArray();
        string? note = report.Cancelled ? "The build was cancelled before it finished."
            : !report.Succeeded && errors == 0 ? "The build failed without reporting an error with a code. The IDE's Output pane has the build's full text; ask the user for it, or run the build yourself in a terminal."
            : rows.Length < all.Count ? $"{all.Count - rows.Length} more are not shown. problems_list has them all, with origin build."
            : null;
        return new(Name(report.Action), report.Target, report.Configuration, report.Succeeded, report.Cancelled, report.ExitCode, Math.Round(report.Duration.TotalSeconds, 1),
            ToolInput.Time(report.FinishedAt), errors, warnings, rows, rows.Length < all.Count, note);
    }

    private static string Name(BuildAction action) => action switch { BuildAction.Rebuild => "Rebuild", BuildAction.Clean => "Clean", BuildAction.Restore => "Restore", _ => "Build" };
}
