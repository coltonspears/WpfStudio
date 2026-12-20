using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Agents;

/// <summary>
/// What the tools for building, testing, code, the editor and the debugger need from the shell. Every member is called on
/// the UI thread, and throws <see cref="InvalidOperationException"/> with a sentence for the model when it cannot do what was asked.
/// </summary>
public interface IAgentIdeShell
{
    Task<BuildReport> BuildForAgentAsync(BuildCall call, IProgress<StudioProgress> progress, CancellationToken token);
    bool CancelOperationForAgent();
    BuildActivity BuildActivityForAgent();

    Task<StudioProblems> ProblemsForAgentAsync(TimeSpan wait, CancellationToken token);
    Task<StudioFileDiagnostics> AnalyzeFileForAgentAsync(string path, CancellationToken token);

    Task<StudioTestCatalog> TestsForAgentAsync(CancellationToken token);
    Task<StudioTestRun> RunTestsForAgentAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken token);
    Task<StudioTestRun> RunRepeatedTestsForAgentAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, int repeat, bool stopOnFailure, bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken token);
    bool CancelTestsForAgent();

    Task<IReadOnlyList<SymbolSearchResult>> FindSymbolsForAgentAsync(string name, int limit, CancellationToken token);
    Task<IReadOnlyList<OutlineEntry>> OutlineForAgentAsync(string path, CancellationToken token);
    Task<DefinitionResult> DefinitionForAgentAsync(CodePosition position, CancellationToken token);
    Task<SymbolReferenceResult> ReferencesForAgentAsync(CodePosition position, CancellationToken token);
    Task<IReadOnlyList<SourceLocation>> ImplementationsForAgentAsync(CodePosition position, CancellationToken token);
    Task<QuickInfoResult?> SymbolInfoForAgentAsync(CodePosition position, CancellationToken token);
    Task<CodeRename> RenameForAgentAsync(CodePosition position, string newName, bool apply, bool saveDocuments, CancellationToken token);
    Task<CodeFormat> FormatForAgentAsync(string path, bool save, CancellationToken token);

    StudioEditorState EditorStateForAgent();
    StudioEditorText? EditorTextForAgent(string path);
    Task<StudioSaveResult> SaveAllForAgentAsync();

    Task<StudioDebugState> DebugStateForAgentAsync(int frame, int maxFrames, int maxLocals, CancellationToken token);
    Task<IReadOnlyList<StudioVariable>> DebugVariablesForAgentAsync(int reference, int start, int count, CancellationToken token);
    IReadOnlyList<StudioBreakpoint> BreakpointsForAgent();
    Task<BreakpointSet> SetBreakpointForAgentAsync(BreakpointChange change);
    Task<bool> RemoveBreakpointForAgentAsync(string path, int line);
    Task ContinueForAgentAsync();
    Task StepForAgentAsync(DebugStepKind kind);
    Task PauseForAgentAsync();
    Task<DebugStopOutcome> StopDebuggingForAgentAsync();
    Task<StudioEvaluation> EvaluateForAgentAsync(string expression, int frame, CancellationToken token);
    Task StartDebuggingForAgentAsync(bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken token);
    Task WaitForDebugStopForAgentAsync(TimeSpan wait, CancellationToken token);
}

/// <summary>
/// The IDE as the build, problems, tests, code, editor and debugger tools see it. Calls arrive on server threads; each is
/// carried to the UI thread, where the shell lives, and answered when the shell has done what was asked. Long work (a
/// build, a test run, a wait for the debugger) runs as the shell's own asynchronous operation and never holds the UI thread.
/// </summary>
public sealed class IdeMcpHost(IUiDispatcher dispatcher, StudioMcpHost studio) : IBuildHost, IProblemsHost, ITestsHost, ICodeHost, IEditorHost, IDebugHost
{
    private IAgentIdeShell Shell => studio.AttachedShell as IAgentIdeShell ?? throw new InvalidOperationException("WpfStudio is still starting. Try again in a moment.");

    // ------------------------------------------------------------------ Build
    public Task<BuildReport> RunAsync(BuildCall call, IProgress<StudioProgress> progress, CancellationToken cancellationToken) => OnUiAsync(() => Shell.BuildForAgentAsync(call, progress, cancellationToken), cancellationToken);
    Task<bool> IBuildHost.CancelAsync(CancellationToken cancellationToken) => OnUiAsync(() => Task.FromResult(Shell.CancelOperationForAgent()), cancellationToken);
    public Task<BuildActivity> GetActivityAsync(CancellationToken cancellationToken) => OnUiAsync(() => Task.FromResult(Shell.BuildActivityForAgent()), cancellationToken);

    // ------------------------------------------------------------------ Problems
    public Task<StudioProblems> GetProblemsAsync(TimeSpan wait, CancellationToken cancellationToken) => OnUiAsync(() => Shell.ProblemsForAgentAsync(wait, cancellationToken), cancellationToken);
    public Task<StudioFileDiagnostics> AnalyzeFileAsync(string path, CancellationToken cancellationToken) => OnUiAsync(() => Shell.AnalyzeFileForAgentAsync(path, cancellationToken), cancellationToken);

    // ------------------------------------------------------------------ Tests
    // The traits come from the Tests pane as well, read in the same visit to the UI thread.
    public Task<StudioTestCatalog> GetTestsAsync(CancellationToken cancellationToken) => OnUiAsync(async () => AnalysisMcpHost.WithTraits(await Shell.TestsForAgentAsync(cancellationToken), studio.AttachedShell), cancellationToken);

    public Task<StudioTestRun> RunAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken cancellationToken) =>
        OnUiAsync(() => Shell.RunTestsForAgentAsync(choices, failedOnly, saveDocuments, progress, cancellationToken), cancellationToken);

    public Task<StudioTestRun> RunRepeatedAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, int repeat, bool stopOnFailure, bool saveDocuments, IProgress<StudioProgress> progress,
        CancellationToken cancellationToken) => OnUiAsync(() => Shell.RunRepeatedTestsForAgentAsync(choices, failedOnly, repeat, stopOnFailure, saveDocuments, progress, cancellationToken), cancellationToken);

    Task<bool> ITestsHost.CancelAsync(CancellationToken cancellationToken) => OnUiAsync(() => Task.FromResult(Shell.CancelTestsForAgent()), cancellationToken);

    // ------------------------------------------------------------------ Code
    public Task<IReadOnlyList<SymbolSearchResult>> FindSymbolsAsync(string name, int limit, CancellationToken cancellationToken) => OnUiAsync(() => Shell.FindSymbolsForAgentAsync(name, limit, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<OutlineEntry>> GetOutlineAsync(string path, CancellationToken cancellationToken) => OnUiAsync(() => Shell.OutlineForAgentAsync(path, cancellationToken), cancellationToken);
    public Task<DefinitionResult> FindDefinitionAsync(CodePosition position, CancellationToken cancellationToken) => OnUiAsync(() => Shell.DefinitionForAgentAsync(position, cancellationToken), cancellationToken);
    public Task<SymbolReferenceResult> FindReferencesAsync(CodePosition position, CancellationToken cancellationToken) => OnUiAsync(() => Shell.ReferencesForAgentAsync(position, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<SourceLocation>> FindImplementationsAsync(CodePosition position, CancellationToken cancellationToken) => OnUiAsync(() => Shell.ImplementationsForAgentAsync(position, cancellationToken), cancellationToken);
    public Task<QuickInfoResult?> GetSymbolInfoAsync(CodePosition position, CancellationToken cancellationToken) => OnUiAsync(() => Shell.SymbolInfoForAgentAsync(position, cancellationToken), cancellationToken);
    public Task<CodeRename> RenameAsync(CodePosition position, string newName, bool apply, bool saveDocuments, CancellationToken cancellationToken) => OnUiAsync(() => Shell.RenameForAgentAsync(position, newName, apply, saveDocuments, cancellationToken), cancellationToken);
    public Task<CodeFormat> FormatAsync(string path, bool save, CancellationToken cancellationToken) => OnUiAsync(() => Shell.FormatForAgentAsync(path, save, cancellationToken), cancellationToken);

    // ------------------------------------------------------------------ Editor
    public Task<StudioEditorState> GetStateAsync(CancellationToken cancellationToken) => OnUiAsync(() => Task.FromResult(Shell.EditorStateForAgent()), cancellationToken);
    public Task<StudioEditorText?> ReadAsync(string path, CancellationToken cancellationToken) => OnUiAsync(() => Task.FromResult(Shell.EditorTextForAgent(path)), cancellationToken);
    public Task<StudioSaveResult> SaveAllAsync(CancellationToken cancellationToken) => OnUiAsync(() => Shell.SaveAllForAgentAsync(), cancellationToken);

    // ------------------------------------------------------------------ Debugger
    public Task<StudioDebugState> GetStateAsync(int frame, int maxFrames, int maxLocals, CancellationToken cancellationToken) => OnUiAsync(() => Shell.DebugStateForAgentAsync(frame, maxFrames, maxLocals, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<StudioVariable>> GetVariablesAsync(int reference, int start, int count, CancellationToken cancellationToken) => OnUiAsync(() => Shell.DebugVariablesForAgentAsync(reference, start, count, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<StudioBreakpoint>> GetBreakpointsAsync(CancellationToken cancellationToken) => OnUiAsync(() => Task.FromResult(Shell.BreakpointsForAgent()), cancellationToken);
    public Task<BreakpointSet> SetBreakpointAsync(BreakpointChange change, CancellationToken cancellationToken) => OnUiAsync(() => Shell.SetBreakpointForAgentAsync(change), cancellationToken);
    public Task<bool> RemoveBreakpointAsync(string path, int line, CancellationToken cancellationToken) => OnUiAsync(() => Shell.RemoveBreakpointForAgentAsync(path, line), cancellationToken);

    public Task ContinueAsync(CancellationToken cancellationToken) => OnUiAsync(async () =>
    {
        await Shell.ContinueForAgentAsync();
        return true;
    }, cancellationToken);

    public Task StepAsync(DebugStepKind kind, CancellationToken cancellationToken) => OnUiAsync(async () =>
    {
        await Shell.StepForAgentAsync(kind);
        return true;
    }, cancellationToken);

    public Task PauseAsync(CancellationToken cancellationToken) => OnUiAsync(async () =>
    {
        await Shell.PauseForAgentAsync();
        return true;
    }, cancellationToken);

    public Task<DebugStopOutcome> StopAsync(CancellationToken cancellationToken) => OnUiAsync(() => Shell.StopDebuggingForAgentAsync(), cancellationToken);
    public Task<StudioEvaluation> EvaluateAsync(string expression, int frame, CancellationToken cancellationToken) => OnUiAsync(() => Shell.EvaluateForAgentAsync(expression, frame, cancellationToken), cancellationToken);

    public Task StartAsync(bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken cancellationToken) => OnUiAsync(async () =>
    {
        await Shell.StartDebuggingForAgentAsync(saveDocuments, progress, cancellationToken);
        return true;
    }, cancellationToken);

    public Task WaitForStopAsync(TimeSpan wait, CancellationToken cancellationToken) => OnUiAsync(async () =>
    {
        await Shell.WaitForDebugStopForAgentAsync(wait, cancellationToken);
        return true;
    }, cancellationToken);

    /// <summary>
    /// Starts <paramref name="action"/> on the UI thread and waits for what it started. A failure the shell did not put into
    /// words for the model (a file that cannot be read, a worker that went away) still reaches it as a sentence.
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
