using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts;

namespace WpfStudio.Mcp.Tools;

public sealed record StudioProblem(WorkspaceDiagnostic Diagnostic, ProblemOrigin Origin);

/// <summary>What the Problems pane holds.</summary>
/// <param name="AnalysisComplete">Live analysis had nothing left to do when the list was read.</param>
/// <param name="Pending">What analysis was still doing, when it was not complete.</param>
/// <param name="LastBuildAt">When the build ended whose rows are in the list.</param>
public sealed record StudioProblems(IReadOnlyList<StudioProblem> Problems, bool AnalysisComplete, string? Pending, DateTimeOffset? LastBuildAt);

/// <param name="FromEditor">The file is open in the editor and its text there was analysed; otherwise the file on disk.</param>
/// <param name="Unsaved">The editor's text has edits that are not on disk.</param>
/// <param name="Status">Why the analysis is partial or missing, when it is.</param>
public sealed record StudioFileDiagnostics(IReadOnlyList<WorkspaceDiagnostic> Diagnostics, bool FromEditor, bool Unsaved, string? Status);

/// <summary>The IDE's Problems pane and its analysis of one file. Every member may be called from any thread.</summary>
public interface IProblemsHost
{
    /// <summary>Waits up to <paramref name="wait"/> for live analysis to finish what it has to do, then reads the Problems pane.</summary>
    Task<StudioProblems> GetProblemsAsync(TimeSpan wait, CancellationToken cancellationToken);
    /// <summary>Analyses one C# or XAML file now.</summary>
    /// <exception cref="InvalidOperationException">The file cannot be analysed; the message says why.</exception>
    Task<StudioFileDiagnostics> AnalyzeFileAsync(string path, CancellationToken cancellationToken);
}

/// <param name="Total">Rows matching the filters, of which <paramref name="Problems"/> is one page.</param>
/// <param name="AnalysisComplete">False when live analysis was still working: rows may be missing or stale, so ask again.</param>
/// <param name="LastBuild">When the build ended that the rows with origin build come from. They stay until the next build.</param>
public sealed record ProblemList(int Total, int Errors, int Warnings, IReadOnlyList<ProblemRow> Problems, bool AnalysisComplete, int? NextOffset = null, string? LastBuild = null, string? Note = null);

/// <param name="Source">editor: the text open in the IDE, with any unsaved edits. disk: the file as saved.</param>
/// <param name="UnsavedEdits">The editor's text differs from the file on disk.</param>
public sealed record FileProblems(string Path, string Source, bool UnsavedEdits, int Errors, int Warnings, IReadOnlyList<ProblemRow> Problems, bool Truncated, string? Note = null);

/// <summary>Reading what the IDE's analysis says about the code, without building it.</summary>
public sealed class ProblemsToolProvider(IProblemsHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "problems";
    public string Title => "Problems";
    public string Summary => "Read the errors and warnings the IDE finds while code is edited, for the whole solution or one file, without building.";

    public string Instructions =>
        """
        problems_list is the IDE's Problems pane. Its rows come from three places, named by origin: live (C# compile errors of every loaded project, analysed as files change, including files that are not open), xaml (XAML analysis) and build (what the last build reported; these stay until the next build, so they can be stale after you edit).
        After an edit, call problems_list: it waits a few seconds for analysis to settle and says in analysisComplete whether it did. No error rows with analysisComplete true means the C# compiles. Warnings from analyzers and some XAML compile errors only a build finds.
        code_diagnostics analyses one file now and returns everything about it, warnings and suggestions included.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new ProblemsTools(host, studio));
}

internal sealed class ProblemsTools(IProblemsHost host, IStudioHost studio)
{
    [McpServerTool(Name = "problems_list", Title = "Errors and warnings of the solution", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists what the IDE's Problems pane holds: compile errors found by live analysis of the whole solution (files that are not open included), XAML diagnostics, and what the last build reported. Each row has severity, code, message, file, line, column, project and its origin (live, xaml or build). This is the tool to call after editing files to learn whether the code still compiles, without running a build: it first waits up to waitForAnalysisMs for the analysis of your edit to finish, and analysisComplete says whether it did. Errors come first; filter and page for more.")]
    public async Task<ProblemList> List(
        [Description("Only rows of this severity: error, warning or info. Omit for all, errors first.")] ProblemSeverity? severity = null,
        [Description("Only rows in this file, or below this folder: a full path, or one relative to the folder of the open solution.")] string? file = null,
        [Description("Only rows of this project: its name or its path, from studio_get_workspace.")] string? project = null,
        [Description("Only rows with this diagnostic code, such as CS0103.")] string? code = null,
        [Description("Only rows whose message contains this text.")] string? text = null,
        [Description("Only rows of this origin: live, xaml or build.")] ProblemOrigin? origin = null,
        [Description("Skip this many rows; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many rows, 1 to 200.")] int limit = 50,
        [Description("Wait up to this long for live analysis to finish before reading, 0 to 60000. 0 reads at once.")] int waitForAnalysisMs = 5000,
        CancellationToken cancellationToken = default)
    {
        if (waitForAnalysisMs is < 0 or > 60000) throw new McpException("waitForAnalysisMs must be between 0 and 60000.");
        string? under = string.IsNullOrWhiteSpace(file) ? null : await ToolInput.FilePathAsync(studio, file, cancellationToken).ConfigureAwait(false);
        var ofProject = string.IsNullOrWhiteSpace(project) ? null : await ToolInput.ProjectAsync(studio, project, cancellationToken).ConfigureAwait(false);
        var problems = await host.GetProblemsAsync(TimeSpan.FromMilliseconds(waitForAnalysisMs), cancellationToken).ConfigureAwait(false);

        var matching = ToolInput.MostSevereFirst(problems.Problems.Where(problem =>
            (severity is null || ToolInput.Severity(problem.Diagnostic.Severity) == severity)
            && (origin is null || problem.Origin == origin)
            && (under is null || ToolInput.IsAtOrUnder(problem.Diagnostic.Path, under))
            && (ofProject is null || ToolInput.SamePath(problem.Diagnostic.ProjectPath, ofProject.ProjectPath) || ofProject.Name.Equals(problem.Diagnostic.ProjectName, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(code) || code.Trim().Equals(problem.Diagnostic.Id, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(text) || problem.Diagnostic.Message.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))), problem => problem.Diagnostic).ToArray();
        var (page, next) = ToolInput.Page(matching, offset, limit, 200);
        bool filtered = severity is not null || origin is not null || under is not null || ofProject is not null || !string.IsNullOrWhiteSpace(code) || !string.IsNullOrWhiteSpace(text);
        string? note = !problems.AnalysisComplete
                ? $"Analysis was still working after {waitForAnalysisMs} ms ({problems.Pending ?? "analysing"}), so rows may be missing or out of date. Call again, with a longer waitForAnalysisMs if needed."
            : matching.Length == 0 && filtered ? "Nothing matches these filters."
            : matching.Length == 0 ? "The Problems pane is empty: live analysis finds no compile error in the loaded projects. A build can still find what only it checks."
            : null;
        return new(matching.Length, matching.Count(p => ToolInput.Severity(p.Diagnostic.Severity) == ProblemSeverity.Error), matching.Count(p => ToolInput.Severity(p.Diagnostic.Severity) == ProblemSeverity.Warning),
            [.. page.Select(p => ToolInput.Row(p.Diagnostic, p.Origin))], problems.AnalysisComplete, next, problems.LastBuildAt is { } built ? ToolInput.Time(built) : null, note);
    }

    [McpServerTool(Name = "code_diagnostics", Title = "Errors and warnings of one file", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Analyses one C# or XAML file now and returns its diagnostics: errors, warnings and suggestions with code, message, line and column. The text analysed is the editor's when the file is open in the IDE (unsaved edits included), otherwise the file on disk as it is at this moment; source says which. Use it right after editing a file for a complete answer about that file; problems_list covers the whole solution, but for files that are not open only their errors.")]
    public async Task<FileProblems> Diagnostics(
        [Description("A .cs or .xaml file: a full path, or one relative to the folder of the open solution.")] string path,
        [Description("At most this many rows, 1 to 500. Errors come first.")] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        string full = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        string extension = Path.GetExtension(full);
        if (!extension.Equals(".cs", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".xaml", StringComparison.OrdinalIgnoreCase))
            throw new McpException($"Only C# (.cs) and XAML (.xaml) files are analysed, and {Path.GetFileName(full)} is neither. For other files, build_run reports what the build finds.");
        var result = await host.AnalyzeFileAsync(full, cancellationToken).ConfigureAwait(false);
        var rows = ToolInput.MostSevereFirst(result.Diagnostics, d => d).Take(Math.Clamp(limit, 1, 500)).Select(d => ToolInput.Row(d with { Path = null })).ToArray();
        bool truncated = rows.Length < result.Diagnostics.Count;
        string? note = result.Status is { Length: > 0 } status ? status
            : truncated ? $"{result.Diagnostics.Count - rows.Length} more are not shown; raise limit to see them."
            : result.Diagnostics.Count == 0 ? "No diagnostics: this file compiles as it is." : null;
        return new(full, result.FromEditor ? "editor" : "disk", result.Unsaved,
            result.Diagnostics.Count(d => ToolInput.Severity(d.Severity) == ProblemSeverity.Error), result.Diagnostics.Count(d => ToolInput.Severity(d.Severity) == ProblemSeverity.Warning), rows, truncated, note);
    }
}
