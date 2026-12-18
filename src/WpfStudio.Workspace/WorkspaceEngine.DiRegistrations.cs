using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    /// <summary>
    /// The solution's dependency-injection registrations and what is wrong with them, on demand. Nothing is cached: the caller asks
    /// again when the user refreshes, and the request reads the current snapshot, open buffers included.
    /// </summary>
    public async Task<DiRegistrationReport> FindDiRegistrationsAsync(DiRegistrationRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        Solution? solution;
        lock (_gate) solution = CurrentSolution;
        if (solution is null) return new(false, [], [], [], [], [], Status: "Open a solution or project to list its service registrations.");
        return await DiRegistrationFinder.FindAsync(solution, request, cancellationToken).ConfigureAwait(false);
    }
}
