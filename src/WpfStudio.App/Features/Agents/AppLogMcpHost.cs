using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Agents;

/// <summary>What the log tools need from the shell. Called on the UI thread; throws <see cref="InvalidOperationException"/> with a sentence for the model.</summary>
public interface IAgentAppLogShell
{
    /// <summary>A project's log files as Debug › App logs… finds them; <paramref name="project"/> null for the startup project. The search runs in the background.</summary>
    Task<AppLogSources> AppLogsForAgentAsync(string? project, CancellationToken token);
}

/// <summary>
/// The IDE as logs_list and logs_read see it. Calls arrive on server threads; the project is chosen on the UI thread, where the shell
/// lives, and the folders are searched in the background. Reading a file happens in the tool itself, off every thread the IDE uses.
/// </summary>
public sealed class AppLogMcpHost(IUiDispatcher dispatcher, StudioMcpHost studio) : IAppLogHost
{
    private IAgentAppLogShell Shell => studio.AttachedShell as IAgentAppLogShell ?? throw new InvalidOperationException("WpfStudio is still starting. Try again in a moment.");

    public async Task<AppLogSources> FindLogsAsync(string? project, CancellationToken cancellationToken)
    {
        Task<AppLogSources>? started = null;
        await dispatcher.InvokeAsync(() =>
        {
            try
            {
                started = Shell.AppLogsForAgentAsync(project, cancellationToken);
            }
            catch (Exception ex)
            {
                started = Task.FromException<AppLogSources>(ex);
            }
        }, cancellationToken).ConfigureAwait(false);
        try
        {
            return await started!.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or InvalidOperationException))
        {
            // A folder that cannot be read still reaches the model as a sentence.
            throw new InvalidOperationException(ex.Message, ex);
        }
    }
}
