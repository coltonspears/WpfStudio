using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Structural search and replace over a Roslyn solution, without the engine's state: which documents a scope covers, the
/// search with its text prefilter, and the replace that searches every file again before it rewrites it.
/// </summary>
internal static class StructuralSearchRunner
{
    /// <summary>
    /// The C# documents of the scope, each file once (a file linked into several projects, or built for several frameworks,
    /// is searched once). Files whose path says they are generated are left out here; those that say so in their header are
    /// left out once read.
    /// </summary>
    public static IReadOnlyList<Document> Documents(Solution solution, string? path, string? projectPath)
    {
        var projects = projectPath is null ? solution.Projects
            : solution.Projects.Where(project => project.FilePath is { } file && SamePath(file, projectPath));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var documents = new List<Document>();
        foreach (var project in projects.Where(project => project.Language == LanguageNames.CSharp))
            foreach (var document in project.Documents)
            {
                if (document.FilePath is not { } file || !file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;
                if (path is not null && !SamePath(file, path)) continue;
                if (IsGeneratedPath(file) || !seen.Add(Path.GetFullPath(file))) continue;
                documents.Add(document);
            }
        return documents;
    }

    internal static bool IsGeneratedPath(string path) => ToolkitMembers.IsGeneratedPath(path)
        || path.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase);

    private static bool SamePath(string left, string right) => Path.GetFullPath(left).Equals(Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Searches <paramref name="documents"/>. Every match is counted; at most the request's limit are returned. With
    /// <paramref name="prefilter"/> off every file is parsed, which the tests use to show the prefilter never loses a match.
    /// </summary>
    public static async Task<StructuralSearchResult> FindAsync(StructuralSearchRequest request, IReadOnlyList<Document> documents, IEnumerable<Project> projects,
        bool prefilter, CancellationToken token)
    {
        var (analysis, query) = StructuralSearchQuery.Read(request);
        if (query is not null && query.NeedsSemantics) analysis = await StructuralSearchQuery.ResolveTypes(analysis, request.Placeholders, projects, token).ConfigureAwait(false);
        if (request.AnalyzeOnly || query is null) return new(request.Generation, analysis, [], 0, false, 0, 0);
        var matches = new List<StructuralSearchMatch>();
        int total = 0, searched = 0, skipped = 0;
        int limit = Math.Max(0, request.Limit);
        foreach (var document in documents)
        {
            token.ThrowIfCancellationRequested();
            var found = await FindInAsync(query, document, prefilter, token).ConfigureAwait(false);
            if (found is null)
            {
                skipped++;
                continue;
            }
            searched++;
            total += found.Value.Found.Count;
            foreach (var item in found.Value.Found)
                if (matches.Count < limit) matches.Add(item.Match);
        }
        return new(request.Generation, analysis, matches, total, total > matches.Count, searched, skipped);
    }

    /// <summary>One document's matches, or null when the prefilter showed it cannot hold any, or it is generated code.</summary>
    private static async Task<(IReadOnlyList<StructuralSearchFound> Found, string Hash)?> FindInAsync(StructuralSearchQuery query, Document document, bool prefilter,
        CancellationToken token)
    {
        var text = await document.GetTextAsync(token).ConfigureAwait(false);
        var content = text.ToString();
        if (prefilter && !query.MayMatch(content)) return null;
        if (await CSharpCodeCleanup.IsGeneratedAsync(document, token).ConfigureAwait(false)) return null;
        var hash = StructuralSearchQuery.Hash(content);
        return (await query.FindAsync(document, text, hash, token).ConfigureAwait(false), hash);
    }

    /// <summary>
    /// Computes the replacement in each document of the scope, or of the request's targets. Every file is searched again as it
    /// is now. Chosen matches are found again by their keys only in a file whose text is still what the search saw: once it
    /// changed, a key could name another match with the same text, so they are left out and counted. <paramref name="version"/>
    /// gives the editor version of an open file, 0 for a closed one.
    /// </summary>
    public static async Task<StructuralSearchReplaceResult> ReplaceAsync(StructuralSearchReplaceRequest request, IReadOnlyList<Document> documents,
        Func<string, long> version, CancellationToken token)
    {
        var (analysis, query) = StructuralSearchQuery.Read(request.Search);
        if (query is null) return new(null, 0, Error: analysis.PatternError ?? analysis.ReplacementError ?? "The pattern cannot be used.");
        if (query.Replacement is not { } replacement) return new(null, 0, Error: "Write what the matches are replaced with.");
        var targets = request.Targets?.GroupBy(target => Path.GetFullPath(target.Path), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var edits = new List<DocumentEdits>();
        int replaced = 0, nested = 0, failed = 0, changed = 0, missing = 0, stale = 0, staleFiles = 0;
        foreach (var document in documents)
        {
            token.ThrowIfCancellationRequested();
            var path = Path.GetFullPath(document.FilePath!);
            StructuralSearchTarget? target = null;
            if (targets is not null && !targets.TryGetValue(path, out target)) continue;
            var found = await FindInAsync(query, document, prefilter: true, token).ConfigureAwait(false);
            if (target is not null && (found is null || found.Value.Hash != target.FileHash))
            {
                changed++;
                // The text changed, or its file now reads as generated: whatever was chosen in it is gone or no longer offered.
                if (found is null)
                {
                    missing += target.Keys?.Count ?? 0;
                    continue;
                }
                // The chosen matches were chosen in other text: never guess which code they are now.
                if (target.Keys is { } chosenBefore)
                {
                    stale += chosenBefore.Count;
                    staleFiles++;
                    continue;
                }
            }
            if (found is not { } current) continue;
            var chosen = current.Found;
            if (target?.Keys is { } keys)
            {
                var wanted = keys.ToHashSet(StringComparer.Ordinal);
                chosen = [.. chosen.Where(item => wanted.Contains(item.Match.Key))];
                missing += wanted.Count - chosen.Count;
            }
            if (chosen.Count == 0) continue;
            var outcome = await StructuralSearchRewriter.RewriteAsync(document, [.. chosen.Select(item => item.Raw)], query.Pattern, replacement, token).ConfigureAwait(false);
            replaced += outcome.Replaced;
            nested += outcome.Nested;
            failed += outcome.Failed;
            if (outcome.Replaced == 0) continue;
            var changes = await outcome.Document.GetTextChangesAsync(document, token).ConfigureAwait(false);
            if (!changes.Any()) continue;
            edits.Add(new(document.FilePath!, version(path), [.. changes.Select(change => new TextEdit(change.Span.Start, change.Span.Length, change.NewText ?? ""))], current.Hash));
        }
        var warnings = new List<string>();
        if (nested != 0) warnings.Add($"{Count(nested, "match")} inside another match {(nested == 1 ? "was" : "were")} left out; search again after applying to replace {(nested == 1 ? "it" : "them")}.");
        if (failed != 0) warnings.Add($"{Count(failed, "match")} could not be rewritten: the replacement filled with {(failed == 1 ? "its" : "their")} code would not be valid C#.");
        if (changed - staleFiles != 0)
            warnings.Add($"{Count(changed - staleFiles, "file")} changed since the search and {(changed - staleFiles == 1 ? "was" : "were")} searched again.");
        if (stale != 0)
            warnings.Add($"{Count(stale, "chosen match", "chosen matches")} in {Count(staleFiles, "file")} changed since the search {(stale == 1 ? "was" : "were")} left out; search again and choose {(stale == 1 ? "it" : "them")} anew.");
        if (missing != 0) warnings.Add($"{Count(missing, "chosen match", "chosen matches")} {(missing == 1 ? "is" : "are")} no longer there.");
        return new(new(edits, warnings), replaced, nested, failed, changed, missing + stale);
    }

    private static string Count(int count, string one, string? many = null) => count == 1 ? "1 " + one : $"{count} {many ?? one + (one.EndsWith("ch", StringComparison.Ordinal) ? "es" : "s")}";
}
