using WpfStudio.App.Features.Agents;
using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.UiTestRecord;

/// <summary>What the UI test tools need from the shell. Called on the UI thread; throws <see cref="InvalidOperationException"/> with a sentence for the model.</summary>
public interface IUiTestRecordAgentShell
{
    Task<string> StartUiTestRecordingForAgentAsync(bool clear, CancellationToken token);
    Task<UiTestRecordSnapshot> StopUiTestRecordingForAgentAsync(CancellationToken token);
    Task<UiTestRecordSnapshot> UiTestStepsForAgentAsync(CancellationToken token);
    Task<UiTestRecordGenerateContext> UiTestGenerateContextForAgentAsync(string? testProject, CancellationToken token);
}

/// <summary>
/// The IDE as the uitest tools see it. Calls arrive on server threads and run on the UI thread, where the recording lives; the steps are
/// copied there, so the tools read and page them on their own thread.
/// </summary>
public sealed class UiTestRecordMcpHost(IUiDispatcher dispatcher, StudioMcpHost studio) : IUiTestRecordToolHost
{
    private IUiTestRecordAgentShell Shell => studio.AttachedShell as IUiTestRecordAgentShell ?? throw new InvalidOperationException("WpfStudio is still starting. Try again in a moment.");

    public Task<string> StartAsync(bool clear, CancellationToken cancellationToken) => OnShellAsync(shell => shell.StartUiTestRecordingForAgentAsync(clear, cancellationToken), cancellationToken);
    public Task<UiTestRecordSnapshot> StopAsync(CancellationToken cancellationToken) => OnShellAsync(shell => shell.StopUiTestRecordingForAgentAsync(cancellationToken), cancellationToken);
    public Task<UiTestRecordSnapshot> StepsAsync(CancellationToken cancellationToken) => OnShellAsync(shell => shell.UiTestStepsForAgentAsync(cancellationToken), cancellationToken);

    public Task<UiTestRecordGenerateContext> GenerateContextAsync(string? testProject, CancellationToken cancellationToken) =>
        OnShellAsync(shell => shell.UiTestGenerateContextForAgentAsync(testProject, cancellationToken), cancellationToken);

    private async Task<T> OnShellAsync<T>(Func<IUiTestRecordAgentShell, Task<T>> call, CancellationToken cancellationToken)
    {
        Task<T>? started = null;
        await dispatcher.InvokeAsync(() =>
        {
            try
            {
                started = call(Shell);
            }
            catch (Exception ex)
            {
                started = Task.FromException<T>(ex);
            }
        }, cancellationToken).ConfigureAwait(false);
        try
        {
            return await started!.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or InvalidOperationException))
        {
            // A connection that broke or a file that could not be read still reaches the model as a sentence.
            throw new InvalidOperationException(ex.Message, ex);
        }
    }
}
