using System.IO;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using WpfStudio.App.Features.Debugging;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Inspection;
using WpfStudio.App.Features.Review;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Features.WpfExplorer;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;
using WpfStudio.App.Features.XamlAnalysis;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>The shell as seen by the tools that were split out of it: Task List, file groups, Problems and the external-changes review.</summary>
public sealed partial class ShellViewModel : ICommandPaletteHost, IChangeReviewHost, IVerifiedEditHost, IExternalChangesHost, IProjectXamlAnalysisHost, IAutoSaveHost, IBreakpointEditingHost, ISolutionExplorerHost, IStudioToolsHost, IInspectionSourceHost, IDesignerSourceHost, IInspectionRequestHost, IWorkspaceLifecycleHost, IDocumentSessionHost, IBuildAndLaunchHost, IOfferedCodeHost
{
    public TaskListViewModel TaskList { get; }
    public FileGroupsViewModel FileGroups { get; }
    public ProblemsViewModel Problems { get; }
    public ProjectErrorsViewModel ProjectErrors { get; }
    public ExternalChangesViewModel ExternalChanges { get; }
    public CommandPaletteViewModel Palette { get; }
    public ChangeReviewViewModel ChangeReview { get; }
    public ProjectXamlAnalysisCoordinator XamlAnalysis { get; }
    public SolutionExplorerViewModel Explorer { get; }
    public WpfExplorerViewModel WpfExplorer { get; }
    public AutoSaveCoordinator AutoSave { get; }
    public BreakpointEditingViewModel Breakpoints { get; }
    public InspectionSourceVerifier InspectionSources { get; }
    public DesignerSourceTracker DesignerContext { get; }
    internal WorkspaceLifecycleCoordinator WorkspaceLifecycle { get; }
    internal DocumentSessionManager DocumentSessions { get; }
    internal BuildAndLaunchCoordinator BuildAndLaunch { get; }

    /// <summary>
    /// The commands that depend on the language, in the files of languages that only extensions know.
    /// </summary>
    internal OfferedCodeCommands OfferedCode { get; }

    /// <summary>True while a change review is open; workspace operations wait for the decision.</summary>
    public bool IsPreviewOpen => ChangeReview.IsOpen;
    private Action? _openDocumentsChanged, _documentsChanged;
    /// <summary>Raised when a tab is opened or closed.</summary>
    private void NotifyOpenDocumentsChanged() { _openDocumentsChanged?.Invoke(); _documentsChanged?.Invoke(); }
    /// <summary>Raised when the active tab changes.</summary>
    private void NotifyActiveDocumentChanged() => _documentsChanged?.Invoke();

    // ------------------------------------------------------------------ Messages
    private void RegisterMessages()
    {
        Messenger.Register<ShellViewModel, ShowToolMessage>(this, static (shell, message) => shell.ShowToolCommand.Execute(message.ToolId));
        Messenger.Register<ShellViewModel, ShowOptionsPageMessage>(this, static (shell, _) => shell.OpenSettingsCommand.Execute(ExtensionsPage));
        Messenger.Register<ShellViewModel, ExtensionProblemsChangedMessage>(this, static (shell, _) => shell.RefreshEditorDiagnostics());
        Messenger.Register<ShellViewModel, DocumentSavedMessage>(this, static (shell, message) => { if (message.Document.Extension == ".xaml") shell._xamlResources.Invalidate(); });
        Messenger.Register<ShellViewModel, DebuggerSourceMessage>(this, static (shell, message) => shell.GuardAsync(() => shell.NavigateAsync(message.Path, message.Line, 1, execution: message.IsStop)).Forget(shell.ReportBackgroundFault));
        Messenger.Register<ShellViewModel, DebuggerCopyMessage>(this, static (shell, message) => shell.Status = shell._clipboard.TrySetText(message.Text) ? "Copied" : "The clipboard is in use by another program");
        Messenger.Register<ShellViewModel, ThemeChangedMessage>(this, static (shell, _) => shell._terminalLookChanged?.Invoke());
        Messenger.Register<ShellViewModel, DebuggerStateMessage>(this, static (shell, message) =>
        {
            shell.LiveInspection.SetDebuggerState(message.IsStopped);
            shell.DebugCommand.NotifyCanExecuteChanged();
            if (!message.IsStopped) foreach (var document in shell.Documents) document.ExecutionLine = -1;
        });
    }
    // The client raises this on its worker's exit thread, and its one audience is this shell, so a message would add nothing.
    private void WorkerExited(object? sender, string reason) => _dispatcher.Post(() =>
    {
        if (_disposed) return;
        Status = "Language worker stopped. Use Restart language service to reconnect.";
        AppendOutput(reason);
    });

    /// <summary>What to say when a command needs the language worker and it cannot answer: that it is still loading, or <paramref name="disconnected"/>.</summary>
    private string WhyNoWorker(string disconnected) => _workspace.IsLoading ? "Language services are still loading. Try again in a moment." : disconnected;

    // ------------------------------------------------------------------ IWorkbenchHost
    string? IWorkbenchHost.WorkspacePath => Workspace?.Path;
    IReadOnlyList<string> IWorkbenchHost.WorkspaceFiles => _allFiles;
    IReadOnlyList<string> IWorkbenchHost.OpenDocumentPaths => OpenTabs.Select(tab => tab.ContentId).ToArray();
    event Action? IWorkbenchHost.DocumentsChanged { add => _documentsChanged += value; remove => _documentsChanged -= value; }
    IReadOnlyDictionary<string, string> IWorkbenchHost.OpenDocumentTexts() => Documents.ToDictionary(d => d.State.Path, d => d.State.Content, StringComparer.OrdinalIgnoreCase);
    (string Path, int Line)? IWorkbenchHost.ActiveLocation => ActiveDocument is { } active ? (active.State.Path, active.State.CaretLine) : Images.Active is { } image ? (image.FilePath, 1) : null;
    string? IWorkbenchHost.SelectedExplorerFile => Explorer.SelectedNode is { Kind: ExplorerNodeKind.File, Path.Length: > 0 } node ? node.Path : null;
    IReadOnlyList<string> IWorkbenchHost.SelectedExplorerFiles => SelectedExplorerFiles;
    private IReadOnlyList<string> SelectedExplorerFiles => [.. Explorer.SelectedNodes.Where(node => node.Kind == ExplorerNodeKind.File && node.Path.Length > 0).Select(node => node.Path)];
    IUserDialogService IWorkbenchHost.Dialogs => _dialogs;
    CancellationToken IWorkbenchHost.Lifetime => _lifetime.Token;
    Task IWorkbenchHost.GuardAsync(Func<Task> action) => GuardAsync(action);
    void IWorkbenchHost.ReportStatus(string status) => Status = status;
    Task IWorkbenchHost.NavigateAsync(string path, int line, int column) => NavigateAsync(path, line, column);
    Task IWorkbenchHost.OpenDocumentAsync(string path) => OpenDocumentAsync(path);
    Task<bool> IWorkbenchHost.CloseDocumentAsync(string path)
    {
        if (Images.Find(path) is { } image) CloseImage(image);
        return Documents.FirstOrDefault(d => d.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } document ? CloseDocumentAsync(document) : Task.FromResult(true);
    }

    // ------------------------------------------------------------------ ICommandPaletteHost
    IEnumerable<PaletteEntry> ICommandPaletteHost.CommandEntries() => WithKeymapShortcuts(CommandEntries());
    PaletteEntry ICommandPaletteHost.FileEntry(string path) => FileEntry(path);
    string ICommandPaletteHost.WorkspaceRoot => WorkspaceRoot;
    bool ICommandPaletteHost.IsSymbolSearchAvailable => _workspace.IsConnected;
    Task<IReadOnlyList<SymbolSearchResult>> ICommandPaletteHost.SearchSymbolsAsync(string query, CancellationToken token) => _workspace.SearchSymbolsAsync(new(query, 80), token);
    IReadOnlyList<string> ICommandPaletteHost.RecentFiles => RecentFiles();
    async Task<DocumentOutline?> ICommandPaletteHost.GetOutlineAsync(CancellationToken token) =>
        ActiveDocument is { } document && await document.OutlineAsync(token) is { } entries ? new(document.State.Path, document.State.CaretOffset, entries) : null;
    void ICommandPaletteHost.PaletteOpenChanged() => UpdateDesignerOverlay();

    // ------------------------------------------------------------------ IChangeReviewHost
    void IChangeReviewHost.ReviewOpenChanged() { OnPropertyChanged(nameof(IsPreviewOpen)); UpdateDesignerOverlay(); }

    // ------------------------------------------------------------------ IVerifiedEditHost
    Task<bool> IVerifiedEditHost.ReviewChangesAsync(string title, IReadOnlyList<FileChange> changes, string warnings) => PreviewAsync(title, changes, warnings);
    void IVerifiedEditHost.ShowDocument(DocumentState document) => AddDocument(document);
    bool IVerifiedEditHost.IsDocumentOpen(DocumentState document) => Documents.Any(open => ReferenceEquals(open.State, document));

    // ------------------------------------------------------------------ IOfferedCodeHost
    Task IOfferedCodeHost.ShowDefinitionsAsync(IReadOnlyList<SourceLocation> places) => ShowDefinitionsAsync(places, null);

    void IOfferedCodeHost.ShowResults(string title, IReadOnlyList<NavigationResult> rows) => ShowResults(title, rows);

    Task<RenameAnswer?> IOfferedCodeHost.AskForNameAsync(EditorViewModel editor, string currentName) => AskForSymbolNameAsync(editor, currentName);

    Task<bool> IOfferedCodeHost.ReviewAndApplyAsync(string title, WorkspaceEditResult changes) => ReviewAndApplyAsync(title, changes);

    Task IOfferedCodeHost.ApplyFormattingAsync(EditorViewModel editor, WorkspaceEditResult changes, CodeCommand command) =>
        FormatEditorAsync(editor, _ => Task.FromResult(changes), selectionOnly: command == CodeCommand.FormatSelection);

    // ------------------------------------------------------------------ IExternalChangesHost
    IReadOnlyList<EditorViewModel> IExternalChangesHost.Documents => Documents;
    event Action? IExternalChangesHost.DocumentsChanged { add => _openDocumentsChanged += value; remove => _openDocumentsChanged -= value; }
    CancellationToken IExternalChangesHost.Lifetime => _lifetime.Token;
    Task IExternalChangesHost.GuardAsync(Func<Task> action) => GuardAsync(action);
    void IExternalChangesHost.ReportStatus(string status) => Status = status;
    void IExternalChangesHost.AppendOutput(string line) => AppendOutput(line);
    Task<bool> IExternalChangesHost.CloseDocumentAsync(EditorViewModel document, bool discardChanges) => CloseDocumentAsync(document, discardChanges);
    void IExternalChangesHost.DiskVersionsChecked()
    {
        // Runs on every activation of the window. Documents reloaded from disk request their own scan as their text changes,
        // and the watcher reports the rest, so this only looks for what both missed.
        XamlAnalysis.CheckDisk();
        // A commit or checkout in the terminal changes what change margins and blame compare with.
        RefreshEditorGit();
        Images.RefreshAsync().Forget(ReportBackgroundFault);
    }
    void IExternalChangesHost.SettingChanged() { if (_initialized) SaveSettingsAsync().Forget(ReportBackgroundFault); }

    // ------------------------------------------------------------------ IProjectXamlAnalysisHost
    WorkspaceSnapshot? IProjectXamlAnalysisHost.Workspace => Workspace;
    bool IProjectXamlAnalysisHost.IsLoading => WorkspaceLifecycle.IsLoading;
    IReadOnlyList<EditorViewModel> IProjectXamlAnalysisHost.Documents => Documents;
    IReadOnlyDictionary<string, string>? IProjectXamlAnalysisHost.IndexTexts => WpfExplorer.Index?.Texts;
    void IProjectXamlAnalysisHost.DiagnosticsChanged() => RefreshEditorDiagnostics();
    void IProjectXamlAnalysisHost.XamlContextsChanged() => RefreshXamlContexts();
    void IProjectXamlAnalysisHost.InvalidateXamlResources() => _xamlResources.Invalidate();
    void IProjectXamlAnalysisHost.OpenXamlDocumentsChanged(DocumentState? edited) => _xamlResources.SetOpenDocuments(Documents.Select(editor => editor.State), edited);
    void IProjectXamlAnalysisHost.ForgetIndexedState() { BuildAndLaunch.ClearBuildDiagnostics(); WpfExplorer.SetIndex(null); _xaml.Index = null; }
    void IProjectXamlAnalysisHost.SemanticStateChanged() => Interlocked.Increment(ref _symbolSemanticRevision);
    void IProjectXamlAnalysisHost.AppendOutput(string line) => AppendOutput(line);

    // ------------------------------------------------------------------ IAutoSaveHost
    IReadOnlyList<EditorViewModel> IAutoSaveHost.Documents => Documents;
    CancellationToken IAutoSaveHost.Lifetime => _lifetime.Token;
    bool IAutoSaveHost.IsReviewOpen => IsPreviewOpen;
    void IAutoSaveHost.ReportStatus(string status) => Status = status;
    void IAutoSaveHost.AppendOutput(string line) => AppendOutput(line);
    void IAutoSaveHost.AutoSaveCompleted() => XamlAnalysis.RequestKeepingResults();
    void IAutoSaveHost.ExternalChangeDetected() => CheckExternalChangesAsync().Forget(ReportBackgroundFault);

    // ------------------------------------------------------------------ IBreakpointEditingHost
    EditorViewModel? IBreakpointEditingHost.ActiveDocument => ActiveDocument;
    IReadOnlyList<EditorViewModel> IBreakpointEditingHost.Documents => Documents;
    IUserDialogService IBreakpointEditingHost.Dialogs => _dialogs;
    Task IBreakpointEditingHost.GuardAsync(Func<Task> action) => GuardAsync(action);
    void IBreakpointEditingHost.ReportStatus(string status) => Status = status;
    Task<IReadOnlyList<SymbolSearchResult>> IBreakpointEditingHost.SearchSymbolsAsync(string query, int limit, CancellationToken token) =>
        _workspace.IsConnected ? _workspace.SearchSymbolsAsync(new(query, limit), token) : Task.FromResult<IReadOnlyList<SymbolSearchResult>>([]);

    // ------------------------------------------------------------------ ISolutionExplorerHost / IStudioToolsHost
    string? ISolutionExplorerHost.StartupProjectPath => StartupProject?.ProjectPath;
    void ISolutionExplorerHost.SetStartupProject(WorkspaceProject project) { StartupProject = project; Status = project.Name + " is the startup project"; }
    async Task<bool> IWorkspaceMutationHost.SaveBeforeMutationAsync()
    {
        if (IsBusy || IsPreviewOpen || Debugger.IsActive) throw new InvalidOperationException("Finish the current build, debug session, or change preview before modifying the workspace.");
        if (_rebasePlan?.IsBusy == true) throw new InvalidOperationException("Wait for the rebase to finish.");
        return await SaveAllDocumentsAsync();
    }
    Task IWorkspaceMutationHost.WorkspaceChangedAsync() => WorkspaceMutatedAsync();
    /// <summary>After a tool changed workspace files: re-check open files against disk, then reload the project model.</summary>
    private async Task WorkspaceMutatedAsync() { await CheckExternalChangesAsync(fromAppOperation: true); await ReloadWhenFreeAsync(); }
    void IStudioToolsHost.OpenFile(string path) => GuardAsync(() => OpenDocumentAsync(path)).Forget(ReportBackgroundFault);
    // Commits, checkouts and merges change what each editor's change margin and blame compare with.
    void IStudioToolsHost.GitRepositoryChanged() => RefreshEditorGit();
    void IStudioToolsHost.GitWorkspaceFilesChanged() => GuardAsync(WorkspaceMutatedAsync).Forget(ReportBackgroundFault);
    void IStudioToolsHost.ShowDevOps() => OpenDevOpsCommand.ExecuteAsync(null).Forget(ReportBackgroundFault);
    private void RefreshEditorGit()
    {
        // Every save, window activation and Git pane action comes here for every open file.
        var pass = new WpfStudio.App.Features.Git.GitService.FileBasePass();
        foreach (var document in Documents) document.RefreshGitAsync(Features.GitService, _lifetime.Token, pass).Forget(document.ReportFault);
    }

    WorkspaceSnapshot? IInspectionSourceHost.Workspace => Workspace;

    // ------------------------------------------------------------------ IDesignerSourceHost
    Task<bool> IDesignerSourceHost.ReviewPropertyEditAsync(XamlPropertyEditResult proposal) => PreviewDesignerEditAsync(proposal);
    Task<bool> IDesignerSourceHost.ReviewLayoutEditAsync(DesignerLayoutSourceEdit edit) => PreviewDesignerLayoutEditAsync(edit);
    Task<bool> IDesignerSourceHost.ReviewDesignDataEditAsync(XamlPropertyEditResult proposal, Func<bool> isCurrent) => ReviewDesignerEditAsync(proposal, isCurrent, "Declare design-time DataContext");
    Task<string> IDesignerSourceHost.NavigateBindingSourceAsync(PreviewBindingSourceNavigation navigation, CancellationToken cancellationToken) => NavigatePreviewBindingSourceAsync(navigation, cancellationToken);
    void IDesignerSourceHost.RevealSelection(SourceLocation source) => RevealDesignerSelection(source);
    DesignerCompiledChoices IDesignerSourceHost.CompiledChoices(string projectDirectory)
    {
        if (WpfExplorer.Index is not { } index) return DesignerCompiledChoices.None;
        // Every evaluation of the project file counts: a multi-targeted project is listed once per framework.
        var files = Projects.Where(project => string.Equals(Path.GetDirectoryName(project.ProjectPath), projectDirectory, StringComparison.OrdinalIgnoreCase))
            .SelectMany(project => project.Files).Select(file => file.Path).ToArray();
        return files.Length == 0 ? DesignerCompiledChoices.None
            : new(CompiledPreviewChoices.ViewTypes(index, files), CompiledPreviewChoices.ApplicationResources(index, files, projectDirectory));
    }

    // ------------------------------------------------------------------ IInspectionRequestHost
    Task IInspectionRequestHost.LaunchAsync(bool debug) => ExecuteWhenAvailableAsync(debug ? DebugWithInspectionCommand : RunWithInspectionCommand);
    Task<string> IInspectionRequestHost.NavigateSourceAsync(InspectionSourceRequest request, CancellationToken cancellationToken) => NavigateInspectionSourceAsync(request, cancellationToken);
    Task<string> IInspectionRequestHost.NavigateBindingSourceAsync(InspectionBindingSourceNavigation navigation, CancellationToken cancellationToken) => NavigateInspectionBindingSourceAsync(navigation, cancellationToken);
    Task<InspectionSourceEditOutcome> IInspectionRequestHost.EditSourceAsync(InspectionSourceEditRequest request, CancellationToken cancellationToken) => EditInspectionSourceAsync(request, cancellationToken);

    // ------------------------------------------------------------------ WPF Explorer
    /// <summary>The resource declared at, or referenced from, the active caret; null (with a status) when the index no longer matches the buffer.</summary>
    private ResourceDeclaration? ResourceAtCaret()
    {
        if (ActiveDocument is not { } document || WpfExplorer.Index is null) return null;
        var state = document.State;
        // Never use old index offsets after edits. Refresh first so refactor previews correspond to exactly the buffer being inspected.
        if (!WpfExplorer.IsIndexCurrent(state.Path, state.Content)) { Status = "Refresh WPF Explorer after editing resource keys"; return null; }
        return WpfExplorer.ResourceAt(state.Path, state.CaretOffset);
    }

    /// <summary>Compares open files with disk; see <see cref="ExternalChangesViewModel.CheckAsync"/>.</summary>
    public Task CheckExternalChangesAsync(bool fromAppOperation = false) => ExternalChanges.CheckAsync(fromAppOperation);

    private IEnumerable<PaletteEntry> FileGroupCommands()
    {
        yield return Command("View", "File groups", ShowToolCommand, Workbenches.FileGroups, icon: "Pin", detail: "Pinned sets of files for a feature");
        yield return Command("Window", "Pin open tabs as a file group…", FileGroups.AddOpenTabsCommand, icon: "Pin");
        yield return Command("Window", "Add file to a file group…", FileGroups.AddActiveCommand, icon: "Pin");
        foreach (var group in FileGroups.Groups)
        {
            yield return new PaletteEntry("Open file group: " + group.Name, group.Summary, () => FileGroups.OpenGroupCommand.ExecuteAsync(group), "File groups", Icon: "Pin");
            yield return new PaletteEntry("Switch to file group: " + group.Name, "Close other tabs, then open " + group.Summary, () => FileGroups.SwitchToGroupCommand.ExecuteAsync(group), "File groups", Icon: "Pin");
        }
    }

    // ------------------------------------------------------------------ IWorkspaceLifecycleHost
    bool IWorkspaceLifecycleHost.IsInitialized => _initialized;
    bool IWorkspaceLifecycleHost.IsDisposed => _disposed;
    bool IWorkspaceLifecycleHost.IsGitToolOpened => _gitToolOpened;
    string[] IWorkspaceLifecycleHost.AllFiles { get => _allFiles; set => _allFiles = value; }
    CancellationToken IWorkspaceLifecycleHost.Lifetime => _lifetime.Token;
    WorkspaceClient IWorkspaceLifecycleHost.WorkspaceClient => _workspace;
    Task<bool> IWorkspaceLifecycleHost.CloseAllDocumentsForWorkspaceAsync() => DocumentSessions.CloseAllDocumentsForWorkspaceAsync();
    void IWorkspaceLifecycleHost.ClearHistory()
    {
        _history.Clear();
        ForgetEarlierResults();
    }
    void IWorkspaceLifecycleHost.ShowWorkspaceStatus(WorkspaceSnapshot snapshot, bool refreshingModel) => ShowWorkspaceStatus(snapshot, refreshingModel);
    void IWorkspaceLifecycleHost.RefreshEditorDiagnostics() => RefreshEditorDiagnostics();
    Task IWorkspaceLifecycleHost.RefreshWpfAsync() => RefreshWpfAsync();
    Task IWorkspaceLifecycleHost.SaveSettingsAsync() => SaveSettingsAsync();
    void IWorkspaceLifecycleHost.CheckRuntimes(string path) => CheckRuntimes(path);
    bool IWorkspaceLifecycleHost.IsLoadingLanguageServices { get => IsLoadingLanguageServices; set => IsLoadingLanguageServices = value; }
    void IWorkspaceLifecycleHost.LanguageLoadEnded(bool refresh) => LanguageLoadEnded(refresh);
    void IWorkspaceLifecycleHost.ReportBackgroundFault(Exception fault) => ReportBackgroundFault(fault);

    // ------------------------------------------------------------------ IDocumentSessionHost
    bool IDocumentSessionHost.IsNavigatingBindingSource => _navigatingBindingSource;
    bool IDocumentSessionHost.IsRevealingDesignerSelection => _revealingDesignerSelection;
    CancellationToken IDocumentSessionHost.Lifetime => _lifetime.Token;
    DocumentStore IDocumentSessionHost.Store => _store;
    WorkspaceClient IDocumentSessionHost.WorkspaceClient => _workspace;
    XamlCompletionService IDocumentSessionHost.XamlCompletion => _xaml;
    XamlResourceContext IDocumentSessionHost.XamlResources => _xamlResources;
    IUiDispatcher IDocumentSessionHost.Dispatcher => _dispatcher;
    IUserDialogService IDocumentSessionHost.Dialogs => _dialogs;
    ILogger IDocumentSessionHost.Logger => _logger;
    PerfLog IDocumentSessionHost.Performance => _performance;
    ReferenceCountMemory IDocumentSessionHost.ReferenceCounts => _referenceCounts;
    Task IDocumentSessionHost.GuardAsync(Func<Task> action) => GuardAsync(action);
    void IDocumentSessionHost.OpenUrl(string url) => _desktop.OpenUrl(url);
    Task IDocumentSessionHost.ApplyXamlCodeActionAsync(EditorViewModel editor, XamlCodeAction action) => ApplyXamlCodeActionAsync(editor, action);
    Task IDocumentSessionHost.ApplyCSharpCodeActionAsync(EditorViewModel editor, CodeActionEntry action) => ApplyCSharpCodeActionAsync(editor, action);
    void IDocumentSessionHost.ConfigureXamlContext(EditorViewModel editor) => ConfigureXamlContext(editor);
    Task IDocumentSessionHost.HandleEditorActionAsync(EditorViewModel editor, EditorAction action) => HandleEditorActionAsync(editor, action);
    void IDocumentSessionHost.RefreshEditorDiagnostics() => RefreshEditorDiagnostics();
    void IDocumentSessionHost.RefreshRelated(EditorViewModel editor) => RefreshRelated(editor);
    void IDocumentSessionHost.NotifyWelcomeVisibleChanged() => OnPropertyChanged(nameof(IsWelcomeVisible));
    void IDocumentSessionHost.ActivateRecentTab() => ActivateRecentTab();
    Task IDocumentSessionHost.RefreshWpfAsync() => RefreshWpfAsync();
    bool IDocumentSessionHost.IsInWorkspace(string path) => WorkspaceLifecycle.IsLoading
        || Workspace?.Projects.Any(project => project.Files.Any(file => !file.IsGenerated && file.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) == true;
    Task<string> IDocumentSessionHost.PrepareSaveAsync(EditorViewModel document) => PrepareSaveAsync(document);

    // ------------------------------------------------------------------ IBuildAndLaunchHost
    BuildService IBuildAndLaunchHost.Build => _build;
    CancellationToken IBuildAndLaunchHost.Lifetime => _lifetime.Token;
    IUiDispatcher IBuildAndLaunchHost.Dispatcher => _dispatcher;
    IUserDialogService IBuildAndLaunchHost.Dialogs => _dialogs;
    Task IBuildAndLaunchHost.GuardAsync(Func<Task> action) => GuardAsync(action);
    void IBuildAndLaunchHost.BeginOutput(params string[] sources) => OutputLogs.Begin(sources);
    void IBuildAndLaunchHost.RequestTool(string name) => ToolRequested?.Invoke(name);
    void IBuildAndLaunchHost.RefreshEditorDiagnostics() => RefreshEditorDiagnostics();
    Task IBuildAndLaunchHost.RefreshProjectModelAfterBuildAsync() => RefreshProjectModelAsync(status: null);
    void IBuildAndLaunchHost.ReportBackgroundFault(Exception fault) => ReportBackgroundFault(fault);
}
