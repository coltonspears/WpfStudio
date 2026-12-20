using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Agents;

/// <summary>
/// What the tools for quick actions, coverage, search, tasks, packages, Git and the API client need from the shell. Every member is called
/// on the UI thread, and throws <see cref="InvalidOperationException"/> with a sentence for the model when it cannot do what was asked.
/// </summary>
public interface IAgentWorkspaceShell
{
    Task<StudioCodeActions> CodeActionsForAgentAsync(CodeRange range, CancellationToken token);
    Task<CodeActionOutcome> ApplyCodeActionForAgentAsync(string path, long version, string id, bool saveDocuments, CancellationToken token);

    StudioCoverage? CoverageForAgent();
    Task<bool> CoverageEditedForAgentAsync(string path, CancellationToken token);
    Task<StudioCoverageRun> RunCoverageForAgentAsync(IReadOnlyList<StudioTestChoice> choices, bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken token);

    Task<StudioTextSearch> SearchForAgentAsync(StudioTextQuery query, CancellationToken token);

    Task<StudioTaskCatalog> TasksForAgentAsync();
    Task<StudioTaskRun> TaskForAgentAsync(string label, int tail);
    Task<StudioTaskRun> RunTaskForAgentAsync(string label, bool wait, int tail, CancellationToken token);
    bool StopTaskForAgent(string label);

    Task<StudioPackages> PackagesForAgentAsync(bool includeTransitive, CancellationToken token);

    Task<StudioGitStatus?> GitStatusForAgentAsync(CancellationToken token);
    Task<StudioGitDiff> GitDiffForAgentAsync(StudioGitChange change, bool staged, CancellationToken token);
    Task<IReadOnlyList<StudioGitCommit>> GitLogForAgentAsync(int skip, int count, CancellationToken token);

    Task<StudioApiCatalog> ApiRequestsForAgentAsync();
    Task<StudioApiResponse> SendApiRequestForAgentAsync(string requestId, string? environment, Func<string, string?> refusal, CancellationToken token);
}

/// <summary>
/// The IDE as the quick action, coverage, search, task, package, Git and API client tools see it. Calls arrive on server threads; each
/// is carried to the UI thread, where the shell lives, and answered when the shell has done what was asked. Long work (a test run, a task,
/// a request) runs as the shell's own asynchronous operation and never holds the UI thread.
/// </summary>
public sealed class WorkspaceToolsMcpHost(IUiDispatcher dispatcher, StudioMcpHost studio)
    : ICodeActionsHost, ICoverageHost, ISearchHost, ITaskRunnerHost, IPackagesHost, IGitHost, IApiClientHost
{
    private IAgentWorkspaceShell Shell => studio.AttachedShell as IAgentWorkspaceShell ?? throw new InvalidOperationException("WpfStudio is still starting. Try again in a moment.");

    public Task<StudioCodeActions> GetCodeActionsAsync(CodeRange range, CancellationToken cancellationToken) => OnUiAsync(() => Shell.CodeActionsForAgentAsync(range, cancellationToken), cancellationToken);

    public Task<CodeActionOutcome> ApplyCodeActionAsync(string path, long version, string id, bool saveDocuments, CancellationToken cancellationToken) =>
        OnUiAsync(() => Shell.ApplyCodeActionForAgentAsync(path, version, id, saveDocuments, cancellationToken), cancellationToken);

    public Task<StudioCoverage?> GetCoverageAsync(CancellationToken cancellationToken) => OnUiAsync(() => Task.FromResult(Shell.CoverageForAgent()), cancellationToken);
    public Task<bool> IsEditedSinceAsync(string path, CancellationToken cancellationToken) => OnUiAsync(() => Shell.CoverageEditedForAgentAsync(path, cancellationToken), cancellationToken);

    public Task<StudioCoverageRun> RunAsync(IReadOnlyList<StudioTestChoice> choices, bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken cancellationToken) =>
        OnUiAsync(() => Shell.RunCoverageForAgentAsync(choices, saveDocuments, progress, cancellationToken), cancellationToken);

    public Task<StudioTextSearch> SearchAsync(StudioTextQuery query, CancellationToken cancellationToken) => OnUiAsync(() => Shell.SearchForAgentAsync(query, cancellationToken), cancellationToken);

    public Task<StudioTaskCatalog> GetTasksAsync(CancellationToken cancellationToken) => OnUiAsync(() => Shell.TasksForAgentAsync(), cancellationToken);
    public Task<StudioTaskRun> GetTaskAsync(string label, int tail, CancellationToken cancellationToken) => OnUiAsync(() => Shell.TaskForAgentAsync(label, tail), cancellationToken);
    public Task<StudioTaskRun> RunAsync(string label, bool wait, int tail, CancellationToken cancellationToken) => OnUiAsync(() => Shell.RunTaskForAgentAsync(label, wait, tail, cancellationToken), cancellationToken);
    public Task<bool> StopAsync(string label, CancellationToken cancellationToken) => OnUiAsync(() => Task.FromResult(Shell.StopTaskForAgent(label)), cancellationToken);

    public Task<StudioPackages> GetPackagesAsync(bool includeTransitive, CancellationToken cancellationToken) => OnUiAsync(() => Shell.PackagesForAgentAsync(includeTransitive, cancellationToken), cancellationToken);

    public Task<StudioGitStatus?> GetStatusAsync(CancellationToken cancellationToken) => OnUiAsync(() => Shell.GitStatusForAgentAsync(cancellationToken), cancellationToken);
    public Task<StudioGitDiff> GetDiffAsync(StudioGitChange change, bool staged, CancellationToken cancellationToken) => OnUiAsync(() => Shell.GitDiffForAgentAsync(change, staged, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<StudioGitCommit>> GetLogAsync(int skip, int count, CancellationToken cancellationToken) => OnUiAsync(() => Shell.GitLogForAgentAsync(skip, count, cancellationToken), cancellationToken);

    public Task<StudioApiCatalog> GetRequestsAsync(CancellationToken cancellationToken) => OnUiAsync(() => Shell.ApiRequestsForAgentAsync(), cancellationToken);

    public Task<StudioApiResponse> SendAsync(string requestId, string? environment, Func<string, string?> refusal, CancellationToken cancellationToken) =>
        OnUiAsync(() => Shell.SendApiRequestForAgentAsync(requestId, environment, refusal, cancellationToken), cancellationToken);

    /// <summary>
    /// Starts <paramref name="action"/> on the UI thread and waits for what it started. A failure the shell did not put into words for the
    /// model (a file that cannot be read, a process that went away) still reaches it as a sentence.
    /// </summary>
    private async Task<T> OnUiAsync<T>(Func<Task<T>> action, CancellationToken token)
    {
        Task<T>? started = null;
        await dispatcher.InvokeAsync(() =>
        {
            try
            {
                started = action();
            }
            catch (Exception ex)
            {
                started = Task.FromException<T>(ex);
            }
        }, token).ConfigureAwait(false);
        try
        {
            return await started!.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or InvalidOperationException))
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
    }
}
