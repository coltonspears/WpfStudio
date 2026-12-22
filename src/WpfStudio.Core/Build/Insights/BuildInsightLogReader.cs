using System.Globalization;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Build.Insights;

/// <summary>
/// Reads the file log of a timed build (see <see cref="BuildInsightLogging"/>): MSBuild's performance summary for the
/// times, and the normal-verbosity messages before it for what happened to each project.
/// <para>
/// The timed build runs with an English user interface, and the messages are read in English. The performance summary
/// is also found when its headings are translated, by its shape: its four tables (evaluation, projects, targets, tasks)
/// always come last and in that order. Numbers are read without the current culture, with either decimal separator.
/// </para>
/// </summary>
public static partial class BuildInsightLogReader
{
    /// <summary>Most targets and tasks a report keeps; MSBuild lists every one, most of them at 0 ms.</summary>
    public const int MaxTimings = 200;

    public static BuildInsightReport Read(string log, BuildInsightRun run)
    {
        var lines = log.Split('\n');
        for (var i = 0; i < lines.Length; i++) lines[i] = lines[i].TrimEnd('\r');
        if (lines.Length > 0) lines[0] = lines[0].TrimStart('\uFEFF');
        var summary = FindSummary(lines);
        var body = ReadBody(lines, summary?.Start ?? lines.Length);
        var trailer = summary is { } found ? ReadTrailer(lines, found.End) : default;

        // A project's own summary rows are added up: MSBuild lists a project once per set of global properties (each
        // target framework of a multi-targeted project, for one).
        var times = new Dictionary<string, (TimeSpan Time, int Calls)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in summary?.Projects ?? [])
        {
            if (!IsProject(row.Name)) continue;
            var path = OwnerOf(row.Name);
            // The temporary project of XAML markup compilation is built inside its owner's GenerateTemporaryTargetAssembly
            // target, whose time the owner's already includes.
            if (!path.Equals(row.Name, StringComparison.Ordinal)) continue;
            times[path] = times.TryGetValue(path, out var known) ? (known.Time + row.Time, known.Calls + row.Calls) : (row.Time, row.Calls);
        }
        var order = body.Order.Concat(times.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var built = order.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var projects = order.Select(path =>
        {
            body.Facts.TryGetValue(path, out var facts);
            times.TryGetValue(path, out var time);
            var warnings = facts?.Warnings.Count ?? 0;
            var errors = facts?.Errors.Count ?? 0;
            var state = facts is null ? BuildInsightProjectState.NotCompiled
                : facts.Failed || errors > 0 ? BuildInsightProjectState.Failed
                : facts.Compiled ? BuildInsightProjectState.Built
                : facts.CompileSkipped ? BuildInsightProjectState.UpToDate
                : BuildInsightProjectState.NotCompiled;
            // Only references that were part of this build: those are the ones it could have waited for.
            IReadOnlyList<string> references = [.. (facts?.References ?? []).Concat(run.References?.GetValueOrDefault(path) ?? [])
                .Where(reference => !reference.Equals(path, StringComparison.OrdinalIgnoreCase) && built.Contains(reference)).Distinct(StringComparer.OrdinalIgnoreCase)];
            return new BuildInsightProject(path, time.Time, time.Calls, warnings, errors, state, references);
        }).OrderByDescending(project => project.Time).ToArray();

        var (targets, targetsCut) = BuildInsightTimings.Keep(Merge(summary?.Targets), MaxTimings, null);
        var (tasks, tasksCut) = BuildInsightTimings.Keep(Merge(summary?.Tasks), MaxTimings, null);
        var restore = summary?.RestorePhase ?? targets.FirstOrDefault(target => target.Name == "Restore")?.Time;
        var outcome = run.Cancelled ? BuildInsightOutcome.Cancelled
            : trailer.Succeeded is { } succeeded ? (succeeded ? BuildInsightOutcome.Succeeded : BuildInsightOutcome.Failed)
            // The closing summary in another language: the build finished, and its errors say how.
            : summary is not null ? (body.Errors.Count > 0 ? BuildInsightOutcome.Failed : BuildInsightOutcome.Succeeded)
            : BuildInsightOutcome.Unfinished;
        return new BuildInsightReport(run.Workspace, run.Scope, run.Configuration, run.Operation, run.StartedAt, trailer.Elapsed ?? run.Measured,
            outcome, summary is not null, restore, projects, targets, tasks, body.Warnings.Count, body.Errors.Count, run.ScopeKey, targetsCut, tasksCut);
    }

    private static BuildInsightTiming[] Merge(IReadOnlyList<Row>? rows) => rows is null ? [] :
        [.. rows.GroupBy(row => row.Name, StringComparer.Ordinal)
            .Select(group => new BuildInsightTiming(group.Key, TimeSpan.FromTicks(group.Sum(row => row.Time.Ticks)), group.Sum(row => row.Calls)))
            .OrderByDescending(timing => timing.Time).ThenBy(timing => timing.Name, StringComparer.Ordinal)];

    /// <summary>A file MSBuild builds as a project: a project file, not a solution or the metaproject made from one.</summary>
    private static bool IsProject(string path) =>
        path.EndsWith("proj", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".metaproj", StringComparison.OrdinalIgnoreCase);

    /// <summary>The project a path stands for: XAML markup compilation builds a copy named <c>Owner_random_wpftmp.csproj</c> next to its owner.</summary>
    private static string OwnerOf(string path) => TemporaryProject().Match(path) is { Success: true } match
        ? match.Groups["owner"].Value + match.Groups["extension"].Value : path;

    private sealed class ProjectFacts
    {
        public bool Compiled, CompileSkipped, Failed;
        public HashSet<string> Warnings { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Errors { get; } = new(StringComparer.Ordinal);
        public List<string> References { get; } = [];
    }

    private sealed record Body(List<string> Order, Dictionary<string, ProjectFacts> Facts, HashSet<string> Warnings, HashSet<string> Errors);

    /// <summary>
    /// The messages before the performance summary. With several nodes the file logger prefixes a line with the id of
    /// the project instance it belongs to ("3>" or "1:7>") whenever that changes; lines without one continue the last.
    /// </summary>
    private static Body ReadBody(string[] lines, int end)
    {
        var contexts = new Dictionary<int, string>();
        var body = new Body([], new(StringComparer.OrdinalIgnoreCase), new(StringComparer.Ordinal), new(StringComparer.Ordinal));
        var compileHeader = new HashSet<int>();
        var current = -1;
        ProjectFacts? Facts(string path)
        {
            if (!IsProject(path)) return null;
            path = OwnerOf(path);
            if (body.Facts.TryGetValue(path, out var facts)) return facts;
            body.Order.Add(path);
            return body.Facts[path] = new ProjectFacts();
        }
        for (var i = 0; i < end; i++)
        {
            var line = lines[i];
            // The first project line follows the verbosity notice on the same line.
            if (i < 3 && line.Length > 0 && !char.IsWhiteSpace(line[0]) && GluedContext().Match(line) is { Success: true } glued) line = line[glued.Index..];
            var text = line;
            if (Context().Match(line) is { Success: true } prefix)
            {
                current = int.Parse(prefix.Groups["id"].Value, CultureInfo.InvariantCulture);
                text = line[prefix.Length..];
            }
            var trimmed = text.Trim();
            if (trimmed.Length == 0) continue;
            contexts.TryGetValue(current, out var project);

            // The line after a CoreCompile heading says whether the compiler runs: MSBuild either says it skips the
            // target, naming it in quotes in any language, or starts the compiler.
            if (compileHeader.Remove(current) && project is not null && Facts(project) is { } compiling)
            {
                if (trimmed.Contains("\"CoreCompile\"", StringComparison.Ordinal)) compiling.CompileSkipped = true;
                else compiling.Compiled = true;
            }
            if (trimmed == "CoreCompile:")
            {
                compileHeader.Add(current);
                continue;
            }

            if (ProjectStart().Match(trimmed) is { Success: true } start)
            {
                var parent = start.Groups["parent"].Value;
                if (!start.Groups["child"].Success)
                {
                    contexts[current] = parent;
                    Facts(parent);
                    continue;
                }
                var child = start.Groups["child"].Value;
                contexts[int.Parse(start.Groups["id"].Value, CultureInfo.InvariantCulture)] = child;
                var childFacts = Facts(child);
                if (Facts(parent) is { } parentFacts && childFacts is not null)
                {
                    var reference = OwnerOf(child);
                    if (!parentFacts.References.Contains(reference, StringComparer.OrdinalIgnoreCase)) parentFacts.References.Add(reference);
                }
                continue;
            }
            if (ProjectDone().Match(trimmed) is { Success: true } done)
            {
                if (Facts(done.Groups["path"].Value) is { } finished && done.Groups["failed"].Success) finished.Failed = true;
                continue;
            }
            if (Diagnostic().Match(trimmed) is { Success: true } diagnostic)
            {
                var error = diagnostic.Groups["severity"].Value.Equals("error", StringComparison.OrdinalIgnoreCase);
                var key = diagnostic.Groups["text"].Value.Trim();
                (error ? body.Errors : body.Warnings).Add(key + "|" + OwnerOf(diagnostic.Groups["project"].Value));
                if (diagnostic.Groups["project"].Success && Facts(diagnostic.Groups["project"].Value) is { } owner) (error ? owner.Errors : owner.Warnings).Add(key);
            }
        }
        // A compile heading at the very end of a broken-off log: the compiler had started.
        foreach (var context in compileHeader)
            if (contexts.TryGetValue(context, out var started) && Facts(started) is { } facts) facts.Compiled = true;
        return body;
    }

    /// <param name="Column">Where the time ends on the line. Times are right-aligned, so a row's own rows end further right.</param>
    private readonly record struct Row(string Name, TimeSpan Time, int Calls, int Column);

    private sealed record Summary(int Start, int End, IReadOnlyList<Row> Projects, IReadOnlyList<Row> Targets, IReadOnlyList<Row> Tasks, TimeSpan? RestorePhase);

    /// <summary>
    /// The performance summary: a heading at the start of a line, ending in a colon, followed by rows of
    /// "time ms name count calls". Its tables come in a fixed order, so they are told apart by position from the last.
    /// </summary>
    private static Summary? FindSummary(string[] lines)
    {
        var tables = new List<(int Heading, int End, List<Row> Rows)>();
        var last = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0 || char.IsWhiteSpace(line[0]) || !line.TrimEnd().EndsWith(':') || i + 1 >= lines.Length || ParseRow(lines[i + 1]) is null) continue;
            var rows = new List<Row>();
            var j = i + 1;
            for (; j < lines.Length && ParseRow(lines[j]) is { } row; j++) rows.Add(row);
            tables.Add((i, j, rows));
            last = j;
            i = j - 1;
        }
        if (tables.Count < 3) return null;
        // Projects, targets and tasks are the last three; an evaluation table before them is not used.
        var projects = tables[^3].Rows;
        var targets = tables[^2].Rows;
        var tasks = tables[^1].Rows;
        // In the projects table a project's own rows are indented below it, by a dozen columns; only the projects
        // themselves are read. A time of six digits or more pushes its row's end a little to the right.
        var column = projects.Count == 0 ? 0 : projects.Min(row => row.Column);
        bool Own(Row row) => row.Column <= column + 6;
        // The evaluation table, when there is one, directly precedes them; the messages end where the first table starts.
        var start = tables[^3].Heading;
        if (tables.Count > 3 && Enumerable.Range(tables[^4].End, start - tables[^4].End).All(i => lines[i].Trim().Length == 0)) start = tables[^4].Heading;
        // The restore runs before the build, as a request of its own that the projects table lists below the project or
        // solution built: that row covers the whole restore, while the Restore target's own row leaves out the targets
        // it depends on, such as reading the restore graph.
        var restores = projects.Where(row => !Own(row) && row.Name == "Restore").ToArray();
        return new Summary(start, last,
            [.. projects.Where(Own)], targets, tasks, restores.Length == 0 ? null : TimeSpan.FromTicks(restores.Sum(row => row.Time.Ticks)));
    }

    private static Row? ParseRow(string line)
    {
        if (SummaryRow().Match(line) is not { Success: true } match) return null;
        var milliseconds = double.Parse(match.Groups["ms"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);
        return new Row(match.Groups["name"].Value.Trim(), TimeSpan.FromMilliseconds(milliseconds),
            int.Parse(match.Groups["calls"].Value, CultureInfo.InvariantCulture), match.Groups["ms"].Index + match.Groups["ms"].Length);
    }

    private readonly record struct Trailer(bool? Succeeded, TimeSpan? Elapsed);

    /// <summary>After the summary: "Build succeeded." or "Build FAILED.", the diagnostics again, and the elapsed time.</summary>
    private static Trailer ReadTrailer(string[] lines, int start)
    {
        bool? succeeded = null;
        TimeSpan? elapsed = null;
        for (var i = start; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line == "Build succeeded.") succeeded = true;
            else if (line == "Build FAILED.") succeeded = false;
            // "Time Elapsed 00:01:02.95": the label may be translated and the separator may be a comma.
            else if (!char.IsWhiteSpace(lines[i].FirstOrDefault(' ')) && Elapsed().Match(line) is { Success: true } time)
                elapsed = new TimeSpan(0, int.Parse(time.Groups["h"].Value, CultureInfo.InvariantCulture), int.Parse(time.Groups["m"].Value, CultureInfo.InvariantCulture),
                    int.Parse(time.Groups["s"].Value, CultureInfo.InvariantCulture))
                    + TimeSpan.FromSeconds(time.Groups["f"].Success ? double.Parse("0." + time.Groups["f"].Value, CultureInfo.InvariantCulture) : 0);
        }
        return new(succeeded, elapsed);
    }

    [GeneratedRegex(@"^\s*(?<id>\d+)(?::\d+)?>")]
    private static partial Regex Context();

    [GeneratedRegex(@"\s{2,}(?=\d+(?::\d+)?>Project "")")]
    private static partial Regex GluedContext();

    [GeneratedRegex(@"^Project ""(?<parent>[^""]+)""(?: \([\d:]+\) is building ""(?<child>[^""]+)"" \((?<id>\d+)(?::\d+)?\))? on node \d+ \(.*\)\.?$")]
    private static partial Regex ProjectStart();

    [GeneratedRegex(@"^Done Building Project ""(?<path>[^""]+)"" \(.*?\)(?<failed> -- FAILED)?\.$")]
    private static partial Regex ProjectDone();

    [GeneratedRegex(@"^(?<text>.*?:\s*(?<severity>\berror|\bwarning)(?:\s+[A-Za-z]+\d+)?\s*:.*?)(?:\s+\[(?<project>[^\]]+)\])?$", RegexOptions.IgnoreCase)]
    private static partial Regex Diagnostic();

    [GeneratedRegex(@"^\s*(?<ms>\d+(?:[.,]\d+)?)\s*ms\s+(?<name>\S.*?)\s+(?<calls>\d+)\s+\S+\s*$")]
    private static partial Regex SummaryRow();

    [GeneratedRegex(@"(?<h>\d+):(?<m>\d{2}):(?<s>\d{2})(?:[.,](?<f>\d+))?$")]
    private static partial Regex Elapsed();

    [GeneratedRegex(@"^(?<owner>.+)_[A-Za-z0-9]+_wpftmp(?<extension>\.\w+proj)$", RegexOptions.IgnoreCase)]
    private static partial Regex TemporaryProject();
}
