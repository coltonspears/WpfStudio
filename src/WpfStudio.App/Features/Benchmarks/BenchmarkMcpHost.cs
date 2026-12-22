using WpfStudio.App.Features.Agents;
using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Benchmarks;

/// <summary>What the agents' benchmark tools need from the shell. Every member is called on the UI thread.</summary>
public interface IBenchmarkAgentShell
{
    /// <summary>The solution's benchmarks, read anew. Throws <see cref="InvalidOperationException"/> when no solution is open.</summary>
    Task<BenchmarkCatalog> BenchmarksForAgentAsync(CancellationToken cancellationToken);
    /// <summary>
    /// Starts a run through the benchmarks window and returns once it started. Throws <see cref="InvalidOperationException"/> when a run
    /// or another operation is going on, the project turns optimisation off, or documents are unsaved and may not be saved.
    /// </summary>
    Task<StudioBenchmarkStart> StartBenchmarksForAgentAsync(StudioBenchmarkRequest request, bool saveDocuments, IProgress<StudioProgress>? progress, CancellationToken cancellationToken);
    Task<StudioBenchmarkHistory> BenchmarkHistoryForAgentAsync(CancellationToken cancellationToken);
    /// <summary>Stops the run with this id; false when it is not going on.</summary>
    bool CancelBenchmarksForAgent(string runId);
}

/// <summary>
/// benchmarks_list, benchmarks_run and benchmarks_results, carried to the benchmarks window on the UI thread. The tools have already
/// checked the access level and what was named; a run started here is the window's own, so the user sees it there and in Output.
/// </summary>
internal sealed class BenchmarkMcpHost(IUiDispatcher dispatcher, StudioMcpHost studio) : IBenchmarkToolHost
{
    public Task<BenchmarkCatalog> GetBenchmarksAsync(CancellationToken cancellationToken) =>
        OnUiAsync(shell => shell.BenchmarksForAgentAsync(cancellationToken), cancellationToken);

    public Task<StudioBenchmarkStart> StartAsync(StudioBenchmarkRequest request, bool saveDocuments, IProgress<StudioProgress>? progress, CancellationToken cancellationToken) =>
        OnUiAsync(shell => shell.StartBenchmarksForAgentAsync(request, saveDocuments, progress, cancellationToken), cancellationToken);

    public Task<StudioBenchmarkHistory> GetHistoryAsync(CancellationToken cancellationToken) =>
        OnUiAsync(shell => shell.BenchmarkHistoryForAgentAsync(cancellationToken), cancellationToken);

    public Task<bool> CancelAsync(string runId, CancellationToken cancellationToken) =>
        OnUiAsync(shell => Task.FromResult(shell.CancelBenchmarksForAgent(runId)), cancellationToken);

    /// <summary>Starts the call on the UI thread and waits for it there; a failure the window did not put into words still reaches the agent as one.</summary>
    private async Task<T> OnUiAsync<T>(Func<IBenchmarkAgentShell, Task<T>> action, CancellationToken cancellationToken)
    {
        Task<T>? started = null;
        await dispatcher.InvokeAsync(() =>
        {
            try
            {
                started = studio.AttachedShell is IBenchmarkAgentShell shell ? action(shell)
                    : Task.FromException<T>(new InvalidOperationException("WpfStudio is still starting. Try again in a moment."));
            }
            catch (Exception exception)
            {
                started = Task.FromException<T>(exception);
            }
        }, cancellationToken).ConfigureAwait(false);
        try
        {
            return await started!.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or InvalidOperationException))
        {
            throw new InvalidOperationException(exception.Message, exception);
        }
    }
}
