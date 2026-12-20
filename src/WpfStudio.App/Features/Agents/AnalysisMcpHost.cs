using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Agents;

/// <summary>
/// What the tools for affected tests, code structure, code metrics, build timing and project structure need from the shell. Every member is
/// called on the UI thread, and throws <see cref="InvalidOperationException"/> with a sentence for the model when it cannot do what was asked.
/// </summary>
public interface IAgentAnalysisShell
{
    Task<StudioAffectedTests> AffectedTestsForAgentAsync(StudioAffectedBaseline? baseline, CancellationToken token);
    /// <summary>The traits of the tests the Tests pane knows, keyed as <see cref="Testing.TestsViewModel.TraitKey"/> makes them.</summary>
    IReadOnlyDictionary<string, IReadOnlyList<string>> TestTraitsForAgent();

    Task<TypeHierarchyResult> TypeHierarchyForAgentAsync(CodePosition position, CancellationToken token);
    Task<CallHierarchyResult> CallersForAgentAsync(CodePosition position, CancellationToken token);
    Task<StudioCodeMetrics> CodeMetricsForAgentAsync(string? projectPath, string? filePath, bool hotspots, CancellationToken token);

    Task<StudioBuildTiming?> BuildTimingForAgentAsync(CancellationToken token);
    IReadOnlyList<StudioProjectNode> ProjectGraphForAgent();
    Task<StudioProjectDependencies> ProjectDependenciesForAgentAsync(string projectPath, bool check, string? why, CancellationToken token);
    Task<StudioProjectProperties> ProjectPropertiesForAgentAsync(string projectPath, CancellationToken token);
}

/// <summary>
/// The IDE as the affected tests, code structure, code metrics, build timing and project structure tools see it. Calls arrive on server threads;
/// each is carried to the UI thread, where the shell lives, and answered when the shell has done what was asked. Reading files, Git and the
/// language service runs as the shell's own asynchronous work and never holds the UI thread.
/// </summary>
public sealed class AnalysisMcpHost(IUiDispatcher dispatcher, StudioMcpHost studio) : ITestImpactHost, ICodeInsightHost, IProjectInsightHost
{
    private IAgentAnalysisShell Shell => studio.AttachedShell as IAgentAnalysisShell ?? throw new InvalidOperationException("WpfStudio is still starting. Try again in a moment.");

    public Task<StudioAffectedTests> GetAffectedTestsAsync(StudioAffectedBaseline? baseline, CancellationToken cancellationToken) => OnUiAsync(() => Shell.AffectedTestsForAgentAsync(baseline, cancellationToken), cancellationToken);

    public Task<TypeHierarchyResult> GetTypeHierarchyAsync(CodePosition position, CancellationToken cancellationToken) => OnUiAsync(() => Shell.TypeHierarchyForAgentAsync(position, cancellationToken), cancellationToken);
    public Task<CallHierarchyResult> FindCallersAsync(CodePosition position, CancellationToken cancellationToken) => OnUiAsync(() => Shell.CallersForAgentAsync(position, cancellationToken), cancellationToken);

    public Task<StudioCodeMetrics> GetCodeMetricsAsync(string? projectPath, string? filePath, bool hotspots, CancellationToken cancellationToken) =>
        OnUiAsync(() => Shell.CodeMetricsForAgentAsync(projectPath, filePath, hotspots, cancellationToken), cancellationToken);

    public Task<StudioBuildTiming?> GetBuildTimingAsync(CancellationToken cancellationToken) => OnUiAsync(() => Shell.BuildTimingForAgentAsync(cancellationToken), cancellationToken);
    public Task<IReadOnlyList<StudioProjectNode>> GetProjectGraphAsync(CancellationToken cancellationToken) => OnUiAsync(() => Task.FromResult(Shell.ProjectGraphForAgent()), cancellationToken);

    public Task<StudioProjectDependencies> GetProjectDependenciesAsync(string projectPath, bool check, string? why, CancellationToken cancellationToken) =>
        OnUiAsync(() => Shell.ProjectDependenciesForAgentAsync(projectPath, check, why, cancellationToken), cancellationToken);

    public Task<StudioProjectProperties> GetProjectPropertiesAsync(string projectPath, CancellationToken cancellationToken) => OnUiAsync(() => Shell.ProjectPropertiesForAgentAsync(projectPath, cancellationToken), cancellationToken);

    /// <summary>
    /// The tests' traits as the Tests pane knows them, added to a catalog read through <see cref="IdeMcpHost"/>. Before the shell is attached,
    /// or when the pane knows none, the catalog is returned as it was.
    /// </summary>
    internal static StudioTestCatalog WithTraits(StudioTestCatalog catalog, object? shell)
    {
        if (shell is not IAgentAnalysisShell analysis || catalog.Tests.Count == 0) return catalog;
        var traits = analysis.TestTraitsForAgent();
        if (traits.Count == 0) return catalog;
        return catalog with { Tests = [.. catalog.Tests.Select(test => traits.TryGetValue(Testing.TestsViewModel.TraitKey(test.ProjectPath, test.ClassName, test.Method), out var found) ? test with { Traits = found } : test)] };
    }

    /// <summary>
    /// Starts <paramref name="action"/> on the UI thread and waits for what it started. A failure the shell did not put into words for the
    /// model (a file that cannot be read, a worker that went away) still reaches it as a sentence.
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
