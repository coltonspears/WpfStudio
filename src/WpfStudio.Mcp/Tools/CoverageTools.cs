using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <summary>One line a coverage run measured. <paramref name="Hits"/> 0 means no test ran it.</summary>
public sealed record StudioCoverageLine(int Number, int Hits, int CoveredBranches = 0, int Branches = 0);

/// <param name="Assembly">The assembly whose code the file holds, as the collector named it.</param>
/// <param name="IsLocal">The file is on this machine; a file from a package or another machine is not.</param>
public sealed record StudioCoverageFile(string Path, string? Assembly, bool IsLocal, IReadOnlyList<StudioCoverageLine> Lines);

/// <param name="Notes">Why some project has no coverage, and which files were edited since the run, in words.</param>
public sealed record StudioCoverage(DateTimeOffset RanAt, string Collector, IReadOnlyList<StudioCoverageFile> Files, IReadOnlyList<string> Notes);

/// <param name="Ran">Tests ran. False when nothing could run; <paramref name="Status"/> says why.</param>
/// <param name="Collected">The run produced a new result, which the IDE now shows.</param>
public sealed record StudioCoverageRun(bool Ran, bool Collected, bool Cancelled, string Status, IReadOnlyList<string> Notes);

/// <summary>Code coverage as the Tests pane's coverage view has it. Every member may be called from any thread.</summary>
public interface ICoverageHost
{
    /// <summary>The coverage result the IDE shows, the last run's or the one kept from an earlier session; null when there is none.</summary>
    Task<StudioCoverage?> GetCoverageAsync(CancellationToken cancellationToken);
    /// <summary>Whether the file changed since the run measured it, so that its line numbers may have moved.</summary>
    Task<bool> IsEditedSinceAsync(string path, CancellationToken cancellationToken);
    /// <summary>Runs the chosen tests with coverage, as "Run all tests with coverage" does, and returns when the result is merged.</summary>
    /// <exception cref="InvalidOperationException">Another operation holds the workspace, or nothing can run; the message says which.</exception>
    Task<StudioCoverageRun> RunAsync(IReadOnlyList<StudioTestChoice> choices, bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken cancellationToken);
}

/// <param name="Percent">Lines covered of the lines that can be, 0 to 100, one decimal.</param>
public sealed record CoverageCounts(int Covered, int Coverable, double Percent, int? CoveredBranches = null, int? Branches = null);

public sealed record CoverageProjectRow(string Project, int Covered, int Coverable, double Percent, int Files);

public sealed record CoverageFileRow(string Path, int Covered, int Coverable, double Percent, string? Project = null);

/// <param name="Files">The least covered files first, one page.</param>
public sealed record CoverageSummary(string RanAt, string Collector, CoverageCounts Total, IReadOnlyList<CoverageProjectRow> Projects, int TotalFiles, IReadOnlyList<CoverageFileRow> Files,
    int? NextOffset = null, IReadOnlyList<string>? Notes = null, string? Note = null);

/// <summary>Lines Start to End, inclusive, 1-based.</summary>
public sealed record LineRange(int Start, int End)
{
    /// <summary>"12" or "12-30": short enough that hundreds of ranges stay readable.</summary>
    public override string ToString() => Start == End ? Start.ToString(System.Globalization.CultureInfo.InvariantCulture) : FormattableString.Invariant($"{Start}-{End}");
}

/// <param name="Uncovered">Lines no test ran, as ranges such as "12-30" or "41", 1-based and inclusive.</param>
/// <param name="Partial">Lines that ran without every branch taken, written the same way.</param>
/// <param name="Edited">The file changed since the run, so these line numbers may no longer match it.</param>
public sealed record CoverageFileResult(string Path, CoverageCounts Counts, IReadOnlyList<string> Uncovered, IReadOnlyList<string> Partial, bool Edited, bool Truncated, string? Project = null, string? Note = null);

public sealed record CoverageRunOutcome(bool Ran, bool Collected, bool Cancelled, string Status, CoverageCounts? Total = null, IReadOnlyList<string>? Notes = null, string? Note = null);

/// <summary>Running tests with coverage and reading which lines they reached, through the coverage view of the IDE's Tests pane.</summary>
public sealed class CoverageToolProvider(ICoverageHost host, ITestsHost tests, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "coverage";
    public string Title => "Code coverage";
    public string Summary => "Run tests with coverage and read which lines they reached: per project, per file, and the lines of a file no test ran.";

    public string Instructions =>
        """
        coverage_run runs tests with coverage as the IDE's "Run all tests with coverage" does; the user sees the result in the Tests pane and beside the code. coverage_summary reads the result the IDE holds, whoever ran it, by project and by file, least covered first; coverage_file gives the lines of one file that no test ran, as ranges, so you can read that code with editor_read and write the tests it lacks.
        coverage_run is offered only when the user allowed building and testing under Settings > Agents.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new CoverageTools(host, tests, studio, options));
}

internal sealed class CoverageTools(ICoverageHost host, ITestsHost tests, IStudioHost studio, StudioMcpOptions options)
{
    private const string NoResult = "There is no coverage result yet. ";

    [McpServerTool(Name = "coverage_run", Title = "Run tests with coverage", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Build)]
    [Description("Runs tests with code coverage through the IDE's Tests pane, as its 'Run all tests with coverage' does: all of them, or those named. It builds what the tests need, runs them with the coverage collector each test project uses, merges what they wrote and shows it in the Tests pane and beside the code. Unsaved documents are saved first when the user turned on 'Agents may save open documents'; otherwise the run is refused while a document has unsaved edits. It waits for the end, reporting progress, and returns the total line coverage; coverage_summary and coverage_file read the details. It is refused, not queued, while another build, test run or launch is going on. Cancelling the call stops the run.")]
    public async Task<CoverageRunOutcome> Run(
        [Description("Run only these tests: test project names, classes (with or without namespace) or methods as Class.Method, as tests_list prints them. Leave out to run every test.")] string[]? tests = null,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var choices = await ChoicesAsync(tests, cancellationToken).ConfigureAwait(false);
        var run = await ToolInput.WithProgressAsync(narration => host.RunAsync(choices, options.AllowSaveDocuments, narration, cancellationToken), progress, "Coverage", cancellationToken).ConfigureAwait(false);
        CoverageCounts? total = null;
        if (run.Collected && await host.GetCoverageAsync(cancellationToken).ConfigureAwait(false) is { } result) total = Counts(result.Files.Where(f => f.IsLocal).SelectMany(f => f.Lines));
        string? note = run.Collected ? "coverage_summary lists the projects and the least covered files; coverage_file gives the lines of one file no test ran."
            : run.Cancelled ? "The run was stopped. The coverage the IDE shows, if any, is from before it."
            : !run.Ran ? null
            : "No coverage was collected. notes say why; a test project needs a coverage collector such as coverlet.collector.";
        return new(run.Ran, run.Collected, run.Cancelled, run.Status, total, run.Notes.Count == 0 ? null : [.. run.Notes.Take(20).Select(n => ToolInput.Clip(n, 500)!)], note);
    }

    [McpServerTool(Name = "coverage_summary", Title = "Coverage by project and file", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads the coverage result the IDE holds, from the last run with coverage whoever started it: when it ran, the total line coverage, coverage per project, and per file, least covered first. Filter files by project or by text in their path, and page. Only files on this machine are listed. Use coverage_file for the lines of one file that no test ran.")]
    public async Task<CoverageSummary> Summary(
        [Description("Only files of this project, as the result names it (the assembly name).")] string? project = null,
        [Description("Only files whose path contains this text.")] string? path = null,
        [Description("Skip this many files; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many files, 1 to 500.")] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var result = await RequireAsync(cancellationToken).ConfigureAwait(false);
        var local = result.Files.Where(f => f.IsLocal && f.Lines.Count > 0).ToArray();
        var projects = local.GroupBy(f => f.Assembly ?? "(unknown)", StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var c = Counts(group.SelectMany(f => f.Lines));
                return new CoverageProjectRow(group.Key, c.Covered, c.Coverable, c.Percent, group.Count());
            })
            .OrderBy(p => p.Project, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!string.IsNullOrWhiteSpace(project) && !projects.Any(p => p.Project.Equals(project.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new McpException($"The coverage result has no project named '{project.Trim()}'. Its projects are: {string.Join(", ", projects.Select(p => p.Project))}.");
        var files = local.Where(f => (string.IsNullOrWhiteSpace(project) || string.Equals(f.Assembly, project.Trim(), StringComparison.OrdinalIgnoreCase))
                && (string.IsNullOrWhiteSpace(path) || f.Path.Contains(path.Trim(), StringComparison.OrdinalIgnoreCase)))
            .Select(f =>
            {
                var c = Counts(f.Lines);
                return new CoverageFileRow(f.Path, c.Covered, c.Coverable, c.Percent, f.Assembly);
            })
            .OrderBy(f => f.Percent).ThenByDescending(f => f.Coverable - f.Covered).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var (page, next) = ToolInput.Page(files, offset, limit, 500);
        string? note = local.Length == 0 ? "The result measured no file on this machine."
            : files.Length == 0 ? "No file matches these filters."
            : null;
        return new(ToolInput.Time(result.RanAt), result.Collector, Counts(local.SelectMany(f => f.Lines)), projects, files.Length, page, next,
            result.Notes.Count == 0 ? null : [.. result.Notes.Take(20).Select(n => ToolInput.Clip(n, 500)!)], note);
    }

    [McpServerTool(Name = "coverage_file", Title = "Lines of a file no test ran", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads one file's coverage from the result the IDE holds: its line coverage, the lines no test ran as ranges, and the lines that ran without every branch taken. edited is true when the file changed since the run, so the line numbers may have moved: run coverage again before relying on them. Use it to find the code that still needs tests.")]
    public async Task<CoverageFileResult> OneFile(
        [Description("A source file: a full path, or one relative to the folder of the open solution.")] string path,
        CancellationToken cancellationToken = default)
    {
        string full = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        var result = await RequireAsync(cancellationToken).ConfigureAwait(false);
        var file = result.Files.FirstOrDefault(f => ToolInput.SamePath(f.Path, full))
            ?? throw new McpException($"The last coverage run did not measure {Path.GetFileName(full)}: no test project's run loaded its code, or it holds no executable lines. coverage_summary lists the files it measured.");
        bool edited = await host.IsEditedSinceAsync(full, cancellationToken).ConfigureAwait(false);
        var lines = file.Lines.OrderBy(l => l.Number).ToArray();
        var uncovered = Ranges(lines, l => l.Hits == 0).ToArray();
        var partial = Ranges(lines, l => l.Hits > 0 && l.CoveredBranches < l.Branches).ToArray();
        const int Most = 500;
        bool truncated = uncovered.Length > Most || partial.Length > Most;
        string? note = edited ? "The file changed since this run, so these line numbers may no longer match it. Run coverage_run again to measure it as it is."
            : uncovered.Length == 0 && partial.Length == 0 ? "Every line of this file that can be measured ran."
            : truncated ? $"Only the first {Most} ranges of each kind are listed." : null;
        return new(file.Path, Counts(lines), [.. uncovered.Take(Most).Select(r => r.ToString())], [.. partial.Take(Most).Select(r => r.ToString())], edited, truncated, file.Assembly, note);
    }

    private async Task<StudioCoverage> RequireAsync(CancellationToken cancellationToken) =>
        await host.GetCoverageAsync(cancellationToken).ConfigureAwait(false)
        ?? throw new McpException(NoResult + (options.Allows(McpAccess.Build) ? "coverage_run runs the tests with coverage." : "Ask the user to run tests with coverage in the Tests pane. " + ToolInput.AllowBuildHint));

    /// <summary>The tests a model named. Every name must match, so that a typo is not a run of nothing.</summary>
    private async Task<IReadOnlyList<StudioTestChoice>> ChoicesAsync(string[]? names, CancellationToken cancellationToken)
    {
        var given = (names ?? []).Select(n => (n ?? "").Trim()).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        if (given.Length == 0) return [new()];
        var catalog = await tests.GetTestsAsync(cancellationToken).ConfigureAwait(false);
        if (catalog.Tests.Count == 0) throw new McpException($"The tests are not known, so none can be chosen by name: {catalog.Status} Call coverage_run without tests to run them all.");
        var choices = new List<StudioTestChoice>();
        foreach (string name in given)
        {
            var projects = catalog.Tests.Select(t => t.ProjectPath).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(p => Path.GetFileNameWithoutExtension(p).Equals(name, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(p).Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (projects.Length > 0)
            {
                choices.AddRange(projects.Select(p => new StudioTestChoice(p)));
                continue;
            }
            var classes = catalog.Tests.Where(t => IsClass(t.ClassName, name)).Select(t => new StudioTestChoice(t.ProjectPath, t.ClassName)).Distinct().ToArray();
            if (classes.Length > 0)
            {
                choices.AddRange(classes);
                continue;
            }
            string bare = name.Contains('(', StringComparison.Ordinal) ? name[..name.IndexOf('(', StringComparison.Ordinal)] : name;
            int dot = bare.LastIndexOf('.');
            string method = bare[(dot + 1)..];
            string? type = dot > 0 ? bare[..dot] : null;
            var methods = catalog.Tests.Where(t => t.Method == method && (type is null || IsClass(t.ClassName, type))).Select(t => new StudioTestChoice(t.ProjectPath, t.ClassName, t.Method)).Distinct().ToArray();
            if (methods.Length == 0) throw new McpException($"No test project, class or test is named '{name}'. tests_list shows the names.");
            choices.AddRange(methods);
        }
        return [.. choices.Distinct()];
    }

    private static bool IsClass(string className, string wanted)
    {
        string written = className.Replace('+', '.');
        wanted = wanted.Replace('+', '.');
        return written.Equals(wanted, StringComparison.Ordinal) || written.EndsWith("." + wanted, StringComparison.Ordinal);
    }

    internal static CoverageCounts Counts(IEnumerable<StudioCoverageLine> lines)
    {
        int covered = 0, coverable = 0, coveredBranches = 0, branches = 0;
        foreach (var line in lines)
        {
            coverable++;
            if (line.Hits > 0) covered++;
            coveredBranches += Math.Min(line.CoveredBranches, line.Branches);
            branches += line.Branches;
        }
        double percent = coverable == 0 ? 100 : Math.Round(100.0 * covered / coverable, 1);
        return new(covered, coverable, percent, branches == 0 ? null : coveredBranches, branches == 0 ? null : branches);
    }

    /// <summary>
    /// The lines that match as ranges. Only a measured line that does not match ends a range: the blank lines, comments and braces
    /// between two that match hold no code, so they do not split it.
    /// </summary>
    internal static IEnumerable<LineRange> Ranges(IReadOnlyList<StudioCoverageLine> lines, Func<StudioCoverageLine, bool> matches)
    {
        LineRange? open = null;
        foreach (var line in lines.OrderBy(l => l.Number))
        {
            if (!matches(line))
            {
                if (open is { } ended) yield return ended;
                open = null;
                continue;
            }
            open = open is { } range ? range with { End = line.Number } : new(line.Number, line.Number);
        }
        if (open is { } last) yield return last;
    }
}
