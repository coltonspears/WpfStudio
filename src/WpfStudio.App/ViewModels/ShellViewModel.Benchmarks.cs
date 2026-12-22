using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Benchmarks;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Benchmarks;
using WpfStudio.Mcp.Tools;
using WpfStudio.Workspace.Benchmarks;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Tools › Benchmarks… as the shell serves it: the window, built the first time it is needed, and its host. A run takes the same
/// operation gate as a build, after saving the open documents, with its output in the Output pane under "Benchmarks". The agents'
/// benchmark tools start their runs through the same window.
/// </summary>
public sealed partial class ShellViewModel : IBenchmarkHost, IBenchmarkAgentShell
{
    private const string BenchmarksOutputSource = "Benchmarks: ";

    /// <summary>The benchmarks window; null until it is first needed.</summary>
    public BenchmarksViewModel? Benchmarks { get; private set; }

    /// <summary>What runs dotnet. The window's tests stand in for the whole host, so none of them runs BenchmarkDotNet.</summary>
    private IBenchmarkRunner Benchmarking => field ??= new BenchmarkRunner();

    private BenchmarksViewModel EnsureBenchmarks()
    {
        if (Benchmarks is { } existing) return existing;
        var benchmarks = Benchmarks = new BenchmarksViewModel(this, _paths.DataDirectory);
        OnPropertyChanged(nameof(Benchmarks));
        // The designer's native preview would cover the window; while it is open the flag is held, as for the other overlays.
        Designer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Designer.IsOverlayOpen) && benchmarks.IsOpen && !Designer.IsOverlayOpen) Designer.IsOverlayOpen = true;
        };
        Messenger.Register<BenchmarksViewModel, WorkspaceChangedMessage>(benchmarks, static (recipient, _) => recipient.WorkspaceChanged());
        return benchmarks;
    }

    /// <summary>Tools › Benchmarks…</summary>
    [RelayCommand]
    private Task OpenBenchmarksAsync() => GuardAsync(async () =>
    {
        if (Workspace is null)
        {
            Status = "Open a solution to run its benchmarks";
            return;
        }
        await EnsureBenchmarks().OpenAsync();
    });

    /// <summary>Runs the [Benchmark] method around the caret, or every benchmark of the class around it.</summary>
    [RelayCommand(CanExecute = nameof(CanRunWorkspaceOperation))]
    private Task RunBenchmarkAtCaretAsync() => GuardAsync(async () =>
    {
        if (Workspace is null)
        {
            Status = "Open a solution to run its benchmarks";
            return;
        }
        if (ActiveDocument is not { IsCSharp: true } document)
        {
            Status = "Open a C# file with benchmarks first";
            return;
        }
        await EnsureBenchmarks().RunAtAsync(document.State.Path, document.State.CaretLine);
    });

    string? IBenchmarkHost.WorkspacePath => Workspace?.Path;
    CancellationToken IBenchmarkHost.Lifetime => _lifetime.Token;
    bool IBenchmarkHost.IsDebugging => Debugger.IsActive;

    async Task<BenchmarkCatalog> IBenchmarkHost.GetBenchmarksAsync(CancellationToken cancellationToken)
    {
        // The editors' text reaches the language worker first, so that a benchmark written a moment ago is listed.
        foreach (var document in Documents.Where(document => document.IsCSharp).ToArray()) await document.SyncAsync(cancellationToken);
        return await _workspace.GetBenchmarksAsync(cancellationToken);
    }

    async Task<BenchmarkRunOutcome?> IBenchmarkHost.RunAsync(BenchmarkRunRequest request, Action<string>? line, CancellationToken cancellationToken)
    {
        // dotnet run builds the project: never at the same time as a build of the shell's own.
        if (WorkspaceLifecycle.TryEnter(cancellationToken) is not { } lease)
        {
            Status = "Wait for the current workspace operation to finish, then run the benchmarks";
            return null;
        }
        try
        {
            if (!await DocumentSessions.SaveAllDocumentsAsync()) return null;
            using var progress = new BufferedBuildProgress(_dispatcher, batch => AppendOutput(string.Join(Environment.NewLine, batch.Select(entry => BenchmarksOutputSource + entry.Text))));
            try
            {
                return await Benchmarking.RunAsync(request, text =>
                {
                    progress.Report(new BuildOutputEvent(text));
                    line?.Invoke(text);
                }, lease.Token);
            }
            finally
            {
                progress.Flush();
            }
        }
        finally
        {
            WorkspaceLifecycle.EndOperation(lease);
        }
    }

    Task<bool> IBenchmarkHost.ConfirmAsync(string title, string message) => _dialogs.ConfirmAsync(title, message);
    Task IBenchmarkHost.OpenAsync(string path, int line, int column) => NavigateAsync(path, line, column);
    Task<string?> IBenchmarkHost.PickSavePathAsync(string title, string filter, string suggestedFileName) => _files.SaveFileAsync(title, filter, suggestedFileName);
    bool IBenchmarkHost.CopyText(string text) => _clipboard.TrySetText(text);
    void IBenchmarkHost.ShowOutput() => ToolRequested?.Invoke(Workbenches.Output);

    void IBenchmarkHost.OverlayChanged(bool open)
    {
        if (open) Designer.IsOverlayOpen = true; else UpdateDesignerOverlay();
    }

    void IBenchmarkHost.ReportStatus(string status) => Status = status;

    // ------------------------------------------------------------------ The agents' tools

    Task<BenchmarkCatalog> IBenchmarkAgentShell.BenchmarksForAgentAsync(CancellationToken cancellationToken)
    {
        if (Workspace is null) throw new InvalidOperationException(NoWorkspaceForAgent);
        return EnsureBenchmarks().CatalogAsync(cancellationToken);
    }

    async Task<StudioBenchmarkStart> IBenchmarkAgentShell.StartBenchmarksForAgentAsync(StudioBenchmarkRequest request, bool saveDocuments, IProgress<StudioProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (Workspace is null) throw new InvalidOperationException(NoWorkspaceForAgent);
        var benchmarks = EnsureBenchmarks();
        if (benchmarks.IsRunning) throw new InvalidOperationException($"Benchmarks are already running (run {benchmarks.RunningId}). benchmarks_results with that runId says when they end.");
        if (IsBusy) throw new InvalidOperationException(BusyForAgent());
        if (await BenchmarkProjectFile.UnoptimisedReasonAsync(request.ProjectPath, cancellationToken) is { } reason)
            throw new InvalidOperationException(reason + " Nothing was run: turn optimisation back on for Release first.");
        await benchmarks.EnsureHistoryAsync();
        // Checked and saved without a pause in between, so that nothing the user types meanwhile is written unasked.
        DocumentSaving.Require(saveDocuments, "benchmarks_run", UnsavedForAgent());
        var start = benchmarks.Start(request.ProjectPath, request.Filters, request.Job, request.Memory, progress is null ? null : text => progress.Report(new StudioProgress(text)));
        return new StudioBenchmarkStart(start.RunId, start.Completion,
            Debugger.IsActive ? "A program is being debugged in WpfStudio, which competes with the benchmarks for the machine: the numbers are noisier than usual." : null);
    }

    async Task<StudioBenchmarkHistory> IBenchmarkAgentShell.BenchmarkHistoryForAgentAsync(CancellationToken cancellationToken)
    {
        if (Workspace is null) throw new InvalidOperationException(NoWorkspaceForAgent);
        var benchmarks = EnsureBenchmarks();
        var runs = await benchmarks.EnsureHistoryAsync();
        return new StudioBenchmarkHistory(runs, benchmarks.RunningId, benchmarks.RunningProject, benchmarks.RunningSince);
    }

    bool IBenchmarkAgentShell.CancelBenchmarksForAgent(string runId) => Benchmarks?.CancelRun(runId) ?? false;
}
