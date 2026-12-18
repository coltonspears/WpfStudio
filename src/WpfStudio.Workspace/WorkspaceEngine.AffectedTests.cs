using WpfStudio.Contracts;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    /// <summary>
    /// The tests that changes to <see cref="AffectedTestsRequest.ChangedPaths"/> can affect, worked out from the solution as it is now, open
    /// editors included. Nothing is built.
    /// </summary>
    public async Task<AffectedTestsResult> GetAffectedTestsAsync(AffectedTestsRequest request, CancellationToken cancellationToken)
    {
        var tests = await GetTestsAsync(cancellationToken).ConfigureAwait(false);
        Microsoft.CodeAnalysis.Solution? solution;
        lock (_gate) solution = CurrentSolution;
        if (solution is null) return new([], 0, request.ChangedPaths, Status: "Open a solution first.");
        return await AffectedTests.FindAsync(solution, tests, request.ChangedPaths, Math.Max(1, request.Budget), cancellationToken).ConfigureAwait(false);
    }
}
