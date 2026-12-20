using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts;

namespace WpfStudio.Mcp.Tools;

/// <summary>The rows of the Code metrics view, from the whole project down to one member.</summary>
public enum StudioCodeMetricLevel { Project, Namespace, Type, Member }

/// <summary>
/// One row of the Code metrics view with the numbers it shows. <paramref name="Container"/> is the namespace of a type or the type of a
/// member. <paramref name="Attention"/> is the view's reason to mark the row ("too complex", "hard to maintain") under the user's thresholds.
/// </summary>
public sealed record StudioCodeMetric(StudioCodeMetricLevel Level, string Name, string? Kind, string Project, string? Container, string? Path, int Line,
    int Maintainability, int Complexity, int? DepthOfInheritance, int Coupling, int SourceLines, int ExecutableLines, string? Attention);

/// <summary>A row of the Hotspots tab: complexity times the commits that changed its file in the period.</summary>
public sealed record StudioCodeHotspot(StudioCodeMetricLevel Level, string Name, string? Path, int Line, int Complexity, int Changes, DateTimeOffset LastChanged, long Score);

/// <summary>
/// What Calculate in the Code metrics view measured. <paramref name="Problems"/> are projects that could not be measured, one sentence each.
/// <paramref name="Hotspots"/> is null when they were not asked for or the change history could not be read; <paramref name="HotspotsNote"/> then says why.
/// </summary>
public sealed record StudioCodeMetrics(IReadOnlyList<StudioCodeMetric> Metrics, int FilesMeasured, int GeneratedFilesSkipped, IReadOnlyList<string> Problems,
    IReadOnlyList<StudioCodeHotspot>? Hotspots = null, string? HotspotsNote = null, int? Commits = null);

/// <summary>
/// The language service's views of a type and a member, and the Code metrics view, as the IDE's own commands use them. Every member may be
/// called from any thread, and throws <see cref="InvalidOperationException"/> with a sentence for the model when it cannot answer.
/// </summary>
public interface ICodeInsightHost
{
    /// <summary>The hierarchy Code > Type hierarchy shows for the type at the place, or the type of the member there.</summary>
    Task<TypeHierarchyResult> GetTypeHierarchyAsync(CodePosition position, CancellationToken cancellationToken);
    /// <summary>The calls to the member at the place, as Find callers lists them.</summary>
    Task<CallHierarchyResult> FindCallersAsync(CodePosition position, CancellationToken cancellationToken);
    /// <summary>
    /// Measures the C# projects as the Code metrics view's Calculate does: the solution when <paramref name="projectPath"/> is null, or one
    /// project, or the types of one file (<paramref name="filePath"/>, whose project is found when none is given). With
    /// <paramref name="hotspots"/>, also reads the last twelve months of Git history and ranks members and types as the Hotspots tab does.
    /// </summary>
    Task<StudioCodeMetrics> GetCodeMetricsAsync(string? projectPath, string? filePath, bool hotspots, CancellationToken cancellationToken);
}

public enum StudioFixAllScope { Document, Project, Solution }

/// <param name="Relation">self (the type asked about), base, interface or derived (derived types and implementations).</param>
/// <param name="Parent">The index of the row it hangs under, -1 for a top row.</param>
/// <param name="Assembly">Where a type without source is declared.</param>
/// <param name="Members">Members of the type asked about that override or implement a member of this type, or, for a derived type, its members that override the asked type's.</param>
public sealed record TypeHierarchyLine(string Name, string Kind, string Relation, int Depth, int Parent, string? Path = null, int? Line = null, int? Column = null, string? Assembly = null, IReadOnlyList<string>? Members = null);

public sealed record TypeHierarchyList(string Type, int Total, IReadOnlyList<TypeHierarchyLine> Types, bool Truncated, string? Note = null);

/// <param name="Caller">The member the call is in, as Type.Member.</param>
/// <param name="Through">The interface or base member the call goes through, when it does.</param>
public sealed record CallerRow(string Caller, string Path, int Line, int Column, string? Text = null, string? Through = null, string? Project = null);

public sealed record CallerList(string Member, int Total, int Files, IReadOnlyList<CallerRow> Callers, bool Truncated, string? Note = null);

/// <param name="Maintainability">Maintainability index, 0 to 100; under 10 is poor, under 20 moderate.</param>
/// <param name="Complexity">Cyclomatic complexity.</param>
/// <param name="Coupling">Class coupling: how many distinct types it uses.</param>
/// <param name="Attention">Why the Code metrics view marks it under the user's thresholds, when it does.</param>
public sealed record CodeMetricLine(string Level, string Name, string Project, int Maintainability, int Complexity, int Coupling, int SourceLines, int ExecutableLines,
    string? Kind = null, string? Container = null, int? DepthOfInheritance = null, string? Path = null, int? Line = null, string? Attention = null);

/// <param name="Score">Complexity times the commits that changed its file.</param>
/// <param name="LastChanged">The day its file last changed, yyyy-MM-dd.</param>
public sealed record CodeHotspotRow(string Level, string Name, long Score, int Complexity, int Changes, string LastChanged, string? Path = null, int? Line = null);

/// <param name="Total">Rows at the level asked for, of which <paramref name="Metrics"/> are the first by the order asked for.</param>
/// <param name="Hotspots">The Hotspots tab's ranking, when asked for.</param>
public sealed record CodeMetricList(int Total, int Files, IReadOnlyList<CodeMetricLine> Metrics, bool Truncated, IReadOnlyList<CodeHotspotRow>? Hotspots = null,
    int? Commits = null, IReadOnlyList<string>? Problems = null, string? Note = null);

/// <param name="Applied">The user accepted the change in the IDE's review and it was made.</param>
/// <param name="From">The place of the diagnostic the fix was worked out from.</param>
public sealed record FixAllResult(bool Applied, string Title, string Diagnostic, string Scope, string From, int Files, int Edits, IReadOnlyList<RenameFile> Changes, bool Truncated,
    IReadOnlyList<string>? Warnings = null, string? Note = null);

/// <summary>Type hierarchies, callers, code metrics and fixing a diagnostic everywhere, as the IDE's own commands do them.</summary>
public sealed class CodeInsightToolProvider(ICodeInsightHost host, ICodeHost code, IProblemsHost problems, ICodeActionsHost actions, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "code-insight";
    public string Title => "Code structure and metrics";
    public string Summary => "Read a type's hierarchy, a member's callers and the code metrics with their hotspots, and fix one diagnostic across a file, project or solution.";

    public string Instructions =>
        """
        code_type_hierarchy and code_callers take a place or a symbol name, as the other code_ tools do. code_metrics measures as the Code metrics view does (maintainability, complexity, coupling, lines) and, with hotspots, ranks the complex code whose files change most in Git; use it to choose what to refactor. code_fix_all applies one diagnostic's fix everywhere in a scope through the IDE's change review; take the diagnostic id from problems_list or code_diagnostics.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new CodeInsightTools(host, new CodeTools(code, studio, options), problems, actions, studio, options));
}

internal sealed class CodeInsightTools(ICodeInsightHost host, CodeTools code, IProblemsHost problems, ICodeActionsHost actions, IStudioHost studio, StudioMcpOptions options)
{
    private const string PathHelp = "A place where the name is written: the file, as a full path or relative to the folder of the open solution. With symbol, it picks the declaration in this file.";
    private const string LineHelp = "1-based line of that place. With symbol, it picks the declaration on this line.";
    private const string ColumnHelp = "1-based column of that place, on the name.";

    [McpServerTool(Name = "code_type_hierarchy", Title = "Base and derived types of a type", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Shows the hierarchy of a C# type as Code > Type hierarchy does: its base types from object down, the type itself, the types in the solution that derive from it or implement it (each under its own base), and the interfaces it implements. Each row has its relation (self, base, interface, derived), depth and parent row for drawing the tree, the file and line of its declaration or the assembly it comes from, and the members that override or implement along the way. Point at the type, or at a member to get its type's hierarchy, or give symbol.")]
    public async Task<TypeHierarchyList> TypeHierarchy(
        [Description(PathHelp)] string? path = null, [Description(LineHelp)] int? line = null, [Description(ColumnHelp)] int? column = null,
        [Description("Instead of a place, the type's name: Cart or Shop.Orders.Cart.")] string? symbol = null,
        [Description("At most this many rows, 1 to 1000. Rows come in tree order, so a cut keeps every row's parents.")] int max = 200,
        CancellationToken cancellationToken = default)
    {
        var position = await code.PositionAsync(path, line, column, symbol, cancellationToken).ConfigureAwait(false);
        var result = await host.GetTypeHierarchyAsync(position, cancellationToken).ConfigureAwait(false);
        int most = Math.Clamp(max, 1, 1000);
        var rows = result.Nodes.Take(most).Select(node => new TypeHierarchyLine(node.Name, node.Kind.ToLowerInvariant(), node.Relation.ToString().ToLowerInvariant(), node.Depth, node.Parent,
            node.Location?.Path, node.Location?.Line, node.Location?.Column, node.Assembly, node.Members.Count == 0 ? null : [.. node.Members.Take(10)])).ToArray();
        string? note = rows.Length == 0 ? result.Status ?? "There is no type at that place."
            : rows.Length < result.Nodes.Count ? $"{result.Nodes.Count - rows.Length} more rows are not shown; raise max to see them."
            : result.Truncated ? "The derived types were cut at the language service's bound; the most distant ones are missing." : result.Status;
        return new(result.Type, result.Nodes.Count, rows, rows.Length < result.Nodes.Count || result.Truncated, note);
    }

    [McpServerTool(Name = "code_callers", Title = "Who calls a member", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the calls to a method, constructor, property or event across the solution, as the IDE's Find callers (Ctrl+Alt+H) does: for each call the member it is in (Type.Member), the file, line and column, the line of source, and the interface or base member it goes through when it does. Use it to see what depends on a member before changing what it does; code_references also lists uses that are not calls.")]
    public async Task<CallerList> Callers(
        [Description(PathHelp)] string? path = null, [Description(LineHelp)] int? line = null, [Description(ColumnHelp)] int? column = null,
        [Description("Instead of a place, the member's name: Checkout, Cart.Checkout or Shop.Orders.Cart.Checkout. No parameters.")] string? symbol = null,
        [Description("At most this many calls, 1 to 500.")] int max = 100,
        CancellationToken cancellationToken = default)
    {
        var position = await code.PositionAsync(path, line, column, symbol, cancellationToken).ConfigureAwait(false);
        var result = await host.FindCallersAsync(position, cancellationToken).ConfigureAwait(false);
        var calls = result.Calls.OrderBy(call => call.Location.Path, StringComparer.OrdinalIgnoreCase).ThenBy(call => call.Location.Line).ThenBy(call => call.Location.Column).ToArray();
        var rows = calls.Take(Math.Clamp(max, 1, 500)).Select(call => new CallerRow(call.Member, call.Location.Path, call.Location.Line, call.Location.Column,
            ToolInput.Clip(Empty((call.Location.LineText ?? call.Location.DisplayText)?.Trim()), 300), Empty(call.Through), call.Location.ProjectName)).ToArray();
        string? note = calls.Length == 0 ? result.Status ?? (string.IsNullOrEmpty(result.Member) ? "There is no method, property or event at that place." : "Nothing in the solution calls it.")
            : rows.Length < calls.Length ? $"{calls.Length - rows.Length} more calls are not shown; raise max to see them." : result.Status;
        return new(result.Member, calls.Length, calls.Select(call => call.Location.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(), rows, rows.Length < calls.Length, note);
    }

    [McpServerTool(Name = "code_metrics", Title = "Code metrics and hotspots", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Measures C# code as the IDE's Code metrics view does when its Calculate is pressed: per project, namespace, type or member, the maintainability index (0 to 100; under 20 moderate, under 10 poor), cyclomatic complexity, depth of inheritance, class coupling, and source and executable lines, with the view's attention mark under the user's thresholds. Measures the solution, one project, or the types of one file; generated files are left out. Sort by maintainability (worst first), complexity, coupling or lines. With hotspots, it also reads the last twelve months of Git history and ranks members (or types, at level type) by complexity times the commits that changed their file, as the Hotspots tab does: the complex code that keeps changing, the best place to start refactoring. Measuring a large solution takes a while.")]
    public async Task<CodeMetricList> Metrics(
        [Description("Only this project: its name, file name or path.")] string? project = null,
        [Description("Only the types declared in this .cs file.")] string? path = null,
        [Description("Which rows to list: project, namespace, type or member (the default).")] StudioCodeMetricLevel level = StudioCodeMetricLevel.Member,
        [Description("Order: maintainability (lowest first, the default), complexity, coupling or lines (each highest first).")] string sortBy = "maintainability",
        [Description("Only rows the Code metrics view marks for attention.")] bool onlyAttention = false,
        [Description("Also rank hotspots from Git history, at member level, or type level when level is type.")] bool hotspots = false,
        [Description("At most this many rows, and as many hotspots, 1 to 500.")] int max = 50,
        CancellationToken cancellationToken = default)
    {
        Func<CodeMetricLine, int> key = (sortBy ?? "").Trim().ToLowerInvariant() switch
        {
            "" or "maintainability" => row => row.Maintainability,
            "complexity" => row => -row.Complexity,
            "coupling" => row => -row.Coupling,
            "lines" => row => -row.SourceLines,
            _ => throw new McpException($"sortBy is maintainability, complexity, coupling or lines, not '{sortBy}'."),
        };
        string? projectPath = string.IsNullOrWhiteSpace(project) ? null : (await ToolInput.ProjectAsync(studio, project, cancellationToken).ConfigureAwait(false)).ProjectPath;
        string? file = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            file = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) throw new McpException($"Code metrics measure C# files, and {Path.GetFileName(file)} is not one.");
            if (!File.Exists(file)) throw new McpException($"There is no file at {file}.");
        }
        var measured = await host.GetCodeMetricsAsync(projectPath, file, hotspots, cancellationToken).ConfigureAwait(false);
        int most = Math.Clamp(max, 1, 500);
        var all = measured.Metrics.Where(metric => metric.Level == level && (!onlyAttention || metric.Attention is not null)).Select(Row)
            .OrderBy(key).ThenBy(row => row.Path, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Line).ThenBy(row => row.Name, StringComparer.Ordinal).ToArray();
        IReadOnlyList<CodeHotspotRow>? ranked = !hotspots ? null : measured.Hotspots is null ? null
            : [.. measured.Hotspots.Where(hotspot => hotspot.Level == (level == StudioCodeMetricLevel.Type ? StudioCodeMetricLevel.Type : StudioCodeMetricLevel.Member)).Take(most).Select(hotspot => new CodeHotspotRow(Level(hotspot.Level), hotspot.Name, hotspot.Score, hotspot.Complexity, hotspot.Changes,
                hotspot.LastChanged.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture), hotspot.Path, hotspot.Line > 0 ? hotspot.Line : null))];
        var notes = new List<string>();
        if (measured.Metrics.Count == 0) notes.Add("Nothing was measured.");
        else if (all.Length == 0) notes.Add(onlyAttention ? "Nothing at this level is marked for attention." : "Nothing was measured at this level.");
        else if (all.Length > most) notes.Add($"{all.Length - most} more rows are not shown; raise max, or narrow with project, path or onlyAttention.");
        if (hotspots && measured.HotspotsNote is { } why) notes.Add(why);
        return new(all.Length, measured.FilesMeasured, [.. all.Take(most)], all.Length > most, ranked, measured.Commits,
            measured.Problems.Count == 0 ? null : [.. measured.Problems.Take(20).Select(problem => ToolInput.Clip(problem, 500)!)], notes.Count == 0 ? null : string.Join(" ", notes));
    }

    [McpServerTool(Name = "code_fix_all", Title = "Fix one diagnostic everywhere", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Applies the fix for one diagnostic id (such as IDE0005 or CA1822) to every place it is reported in a document, a project or the solution, as Ctrl+.'s 'Fix all in document', '…in project' and '…in solution' do. It finds a place the diagnostic is reported (in path when given, else from the Problems list), takes the fix-all the light bulb offers there, and shows the change in the IDE's change review, waiting for the user's answer: applied is false when they declined. When several fixes are offered for the diagnostic, pass title to choose (the result of a call without it lists them). Once accepted, the changed files are saved when the user turned on 'Agents may save open documents', except files that had unsaved edits; otherwise they are left unsaved. Returns the files changed and how many edits each got. A fix-all that takes over a minute is stopped; choose a smaller scope then.")]
    public async Task<FixAllResult> FixAll(
        [Description("The diagnostic id, as problems_list or code_diagnostics give it: IDE0005, CA1822, CS8019…")] string id,
        [Description("document, project or solution.")] StudioFixAllScope scope = StudioFixAllScope.Document,
        [Description("A .cs file where the diagnostic is reported. Needed for document; for project and solution it picks where to start, and else the Problems list is used.")] string? path = null,
        [Description("For project scope without path: the project, by name, file name or path.")] string? project = null,
        [Description("When several fixes are offered for the diagnostic, the start of the one to apply, as listed.")] string? title = null,
        [Description("At most this many changed files in the result, 1 to 500.")] int max = 200,
        CancellationToken cancellationToken = default)
    {
        string diagnostic = (id ?? "").Trim();
        if (diagnostic.Length == 0 || diagnostic.Any(char.IsWhiteSpace)) throw new McpException("Give the diagnostic id, such as IDE0005; problems_list and code_diagnostics list them in code.");
        string? file = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            file = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) throw new McpException($"Fixes are applied to C# files, and {Path.GetFileName(file)} is not one.");
            if (!File.Exists(file)) throw new McpException($"There is no file at {file}.");
        }
        else if (scope == StudioFixAllScope.Document) throw new McpException("A fix in one document needs path: the .cs file to fix.");
        string? projectPath = string.IsNullOrWhiteSpace(project) ? null : (await ToolInput.ProjectAsync(studio, project, cancellationToken).ConfigureAwait(false)).ProjectPath;
        var (place, overlapping) = await PlaceAsync(diagnostic, file, projectPath, cancellationToken).ConfigureAwait(false);
        var offered = await actions.GetCodeActionsAsync(new(place.Path!, place.Line, place.Column, place.Line, place.Column), cancellationToken).ConfigureAwait(false);
        string ending = " › " + scope switch { StudioFixAllScope.Project => "Fix all in project", StudioFixAllScope.Solution => "Fix all in solution", _ => "Fix all in document" };
        var fixAll = offered.Actions.Where(action => action.Title.EndsWith(ending, StringComparison.Ordinal)).ToArray();
        var chosen = string.IsNullOrWhiteSpace(title) ? fixAll : fixAll.Where(action => action.Title.StartsWith(title.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        string where = $"{place.Path}:{place.Line}:{place.Column}";
        if (chosen.Length == 0)
            throw new McpException(fixAll.Length > 0 ? $"No fix offered for {diagnostic} at {where} starts with '{title!.Trim()}'. These are: {string.Join("; ", fixAll.Select(action => action.Title[..^ending.Length]))}."
                : $"{diagnostic} is reported at {where}, but its fix cannot be applied {scope.ToString().ToLowerInvariant()}-wide there: "
                  + (offered.Actions.Any(action => action.Kind.Equals("Fix", StringComparison.OrdinalIgnoreCase)) ? "the fixes offered cannot be repeated. code_actions lists them; code_apply_action applies one at a time." : offered.Status ?? "no fix is offered for it."));
        // An entry does not say which diagnostic it fixes, and the light bulb offers the fixes of every diagnostic at the place. Where another
        // diagnostic is reported there too, a fix-all may be that one's, so none is picked unless the agent names it.
        if (overlapping.Count > 0 && string.IsNullOrWhiteSpace(title))
            throw new McpException($"At {where} {diagnostic} is reported together with {string.Join(", ", overlapping.Select(d => d.Id).Distinct(StringComparer.OrdinalIgnoreCase))}, and the fixes offered there do not say which diagnostic they belong to, so none was applied. "
                + $"Pass title with the start of the one that fixes {diagnostic}: {string.Join("; ", fixAll.Select(action => action.Title[..^ending.Length]))}.");
        if (chosen.Length > 1)
            throw new McpException($"{chosen.Length} fixes are offered for what is reported at {where}. Pass title with the start of the one you mean: {string.Join("; ", chosen.Select(action => action.Title[..^ending.Length]))}.");
        var outcome = await actions.ApplyCodeActionAsync(place.Path!, offered.Version, chosen[0].Id, options.AllowSaveDocuments, cancellationToken).ConfigureAwait(false);
        var files = outcome.Files.OrderByDescending(f => f.Edits).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var shown = files.Take(Math.Clamp(max, 1, 500)).Select(f => new RenameFile(f.Path, f.Edits, f.Created ? true : null, outcome.Applied ? f.Saved : null, f.SaveError)).ToArray();
        var unsaved = files.Where(f => outcome.Applied && !f.Saved).ToArray();
        string note = !outcome.Applied ? "The user declined the change in the IDE's review, or the code changed while it was open. Nothing was changed."
            : files.Length == 0 ? "The fix changed nothing."
            : unsaved.Any(f => f.SaveError is not null) ? "The change was made, but some files could not be saved (saveError says why). Ask the user to save them."
            : unsaved.Length > 0 && !options.AllowSaveDocuments ? $"The change was made in the editor and left unsaved in {unsaved.Length} files, because agents may not save the user's documents. Ask the user to save. " + DocumentSaving.Hint
            : unsaved.Length > 0 ? $"The change was made. {unsaved.Length} of the files had unsaved edits and hold it in the editor only; ask the user to save them, or call editor_save_all."
            : "The change was made and saved. problems_list says whether everything still compiles.";
        return new(outcome.Applied, outcome.Title, diagnostic, scope.ToString().ToLowerInvariant(), where, files.Length, files.Sum(f => f.Edits), shown, shown.Length < files.Length,
            outcome.Warnings.Count == 0 ? null : [.. outcome.Warnings.Take(20).Select(w => ToolInput.Clip(w, 500)!)], note);
    }

    /// <summary>
    /// A place the diagnostic is reported: in the file when one is given, else the first the Problems list has in the project or the solution.
    /// Within the file, a place where no other diagnostic is reported is preferred; <c>Overlapping</c> lists the others reported at the place chosen.
    /// </summary>
    private async Task<(WorkspaceDiagnostic Place, IReadOnlyList<WorkspaceDiagnostic> Overlapping)> PlaceAsync(string id, string? file, string? projectPath, CancellationToken cancellationToken)
    {
        if (file is not null)
        {
            var analysed = await problems.AnalyzeFileAsync(file, cancellationToken).ConfigureAwait(false);
            var places = analysed.Diagnostics.Where(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && d.Line > 0)
                .Select(d => (Place: d with { Path = file }, Overlapping: Overlapping(d, analysed.Diagnostics)))
                .OrderBy(found => found.Overlapping.Count > 0).ThenBy(found => found.Place.Line).ThenBy(found => found.Place.Column).ToArray();
            return places.Length > 0 ? places[0]
                : throw new McpException($"{id} is not reported in {Path.GetFileName(file)}. code_diagnostics lists what is reported there.");
        }
        var listed = await problems.GetProblemsAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        var place = listed.Problems.Select(p => p.Diagnostic)
            .Where(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && d.Line > 0 && (d.Path?.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ?? false) && File.Exists(d.Path)
                && (projectPath is null || ToolInput.SamePath(d.ProjectPath, projectPath)))
            .OrderBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Line).ThenBy(d => d.Column).FirstOrDefault()
            ?? throw new McpException($"The Problems list has no {id} in a C# file{(projectPath is null ? "" : " of that project")}. Suggestions and hidden diagnostics are not listed there: pass path, a file where it is reported (code_diagnostics shows them).");
        // The Problems list holds errors and warnings only; the file's own analysis also has the suggestions that may share the place.
        var all = (await problems.AnalyzeFileAsync(place.Path!, cancellationToken).ConfigureAwait(false)).Diagnostics;
        var same = all.FirstOrDefault(d => d.Id.Equals(place.Id, StringComparison.OrdinalIgnoreCase) && d.Line == place.Line && d.Column == place.Column) ?? place;
        return (place, Overlapping(same, [.. all, .. listed.Problems.Select(p => p.Diagnostic).Where(d => ToolInput.SamePath(d.Path, place.Path))]));
    }

    /// <summary>The diagnostics with another id whose span holds the start of <paramref name="place"/>, where the light bulb looks for fixes.</summary>
    private static IReadOnlyList<WorkspaceDiagnostic> Overlapping(WorkspaceDiagnostic place, IEnumerable<WorkspaceDiagnostic> all) =>
        [.. all.Where(d => !d.Id.Equals(place.Id, StringComparison.OrdinalIgnoreCase) && d.Start <= place.Start && place.Start <= d.Start + d.Length)];

    private static CodeMetricLine Row(StudioCodeMetric metric) => new(Level(metric.Level), metric.Name, metric.Project, metric.Maintainability, metric.Complexity, metric.Coupling,
        metric.SourceLines, metric.ExecutableLines, Empty(metric.Kind)?.ToLowerInvariant(), Empty(metric.Container), metric.DepthOfInheritance, metric.Path, metric.Line > 0 ? metric.Line : null, metric.Attention);

    private static string Level(StudioCodeMetricLevel level) => level.ToString().ToLowerInvariant();
    private static string? Empty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
