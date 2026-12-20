using StreamJsonRpc;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>Asks the language worker for the service registrations. A worker started before this request existed says so instead of failing.</summary>
internal static class DiRegistrationWorker
{
    public static async Task<DiRegistrationReport> AskAsync(IWorkspaceRpc proxy, DiRegistrationRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await proxy.FindDiRegistrationsAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (RemoteMethodNotFoundException)
        {
            return new(false, [], [], [], [], [], Status: "This language worker cannot list service registrations. Restart the language service.");
        }
    }
}
