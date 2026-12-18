using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    /// <summary>
    /// The solution's outgoing HTTP calls and declared endpoints, for the API client's "Find in solution". Read from the
    /// model as it is, edits included; bounded by <see cref="HttpCallSearchRequest.MaxResults"/> and cancellable between files.
    /// </summary>
    public async Task<HttpCallSearchResult> FindHttpCallsAsync(HttpCallSearchRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        Solution? solution;
        lock (_gate) solution = CurrentSolution;
        if (solution is null) return new HttpCallSearchResult([], false, "Open a solution to search its code.");
        var max = Math.Clamp(request.MaxResults, 1, 10_000);
        var calls = new List<HttpCallEntry>();
        foreach (var project in solution.Projects.Where(project => project.FilePath is not null && project.Language == LanguageNames.CSharp))
        {
            if (calls.Count >= max) break;
            calls.AddRange(await HttpCallFinder.FindAsync(project, max - calls.Count, IsGenerated, cancellationToken).ConfigureAwait(false));
        }
        // A project that targets several frameworks is loaded once for each, with the same calls in each.
        var distinct = calls.DistinctBy(call => (call.ProjectPath, call.Path, call.Line, call.Column, call.Method, call.Url)).ToArray();
        return new HttpCallSearchResult(distinct, calls.Count >= max);
    }
}
