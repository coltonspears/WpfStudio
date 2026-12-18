using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>Structural search and replace for C#: finds code by its syntax and computes replacements for the change review.</summary>
public sealed partial class WorkspaceEngine
{
    public async Task<StructuralSearchResult> FindStructuralAsync(StructuralSearchRequest request, CancellationToken cancellationToken)
    {
        // Reading the pattern needs no solution: the overlay's line under the pattern works before anything has loaded.
        Solution? solution;
        lock (_gate) solution = CurrentSolution;
        if (solution is null)
        {
            var (analysis, _) = StructuralSearchQuery.Read(request);
            return request.AnalyzeOnly ? new(request.Generation, analysis, [], 0, false, 0, 0)
                : StructuralSearchResult.Unavailable(request.Generation, "Open a solution or project to search its code.") with { Analysis = analysis };
        }
        if (!request.AnalyzeOnly) solution = await SearchableSolutionAsync(cancellationToken).ConfigureAwait(false);
        var documents = request.AnalyzeOnly ? [] : StructuralSearchRunner.Documents(solution, request.Path, request.ProjectPath);
        return await StructuralSearchRunner.FindAsync(request, documents, solution.Projects.Where(project => project.Language == LanguageNames.CSharp),
            prefilter: true, cancellationToken).ConfigureAwait(false);
    }

    public async Task<StructuralSearchReplaceResult> ReplaceStructuralAsync(StructuralSearchReplaceRequest request, CancellationToken cancellationToken)
    {
        var solution = await SearchableSolutionAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<string, long> versions;
        lock (_gate) versions = _documents.Versions();
        var search = request.Search;
        var documents = StructuralSearchRunner.Documents(solution, search.Path, search.ProjectPath);
        // Each file's edits carry the hash of the text they were computed from; the shell refuses any that changed since.
        return await StructuralSearchRunner.ReplaceAsync(request, documents, path => versions.GetValueOrDefault(path), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The solution with open buffers and the XAML pages' generated fields in it, as code cleanup reads it.</summary>
    private async Task<Solution> SearchableSolutionAsync(CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (_pages.Pending) throw new InvalidOperationException("Current XAML fields are being synchronized; search again in a moment.");
            return RequireSolution();
        }
    }
}
