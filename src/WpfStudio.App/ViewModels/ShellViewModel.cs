using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.Output;
using WpfStudio.App.Services;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;
using WpfStudio.Database.ViewModels;
using WpfStudio.Hosting;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Runtime.Terminal;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

public sealed partial class ShellViewModel : ObservableObject, IAsyncDisposable
{
    private readonly DocumentStore _store;
    private readonly SettingsStore _settings;
    private readonly WorkspaceClient _workspace;
    private readonly BuildService _build;
    private readonly WpfIndexService _indexer;
    private readonly ScaffoldingService _scaffolding;
    private readonly WorkspaceEditTransaction _edits;
    private readonly VerifiedEditPipeline _verifiedEdits;
    private readonly XamlCompletionService _xaml;
    private readonly WpfStudio.Workspace.Xaml.XamlFormattingService _xamlFormatter;
    private readonly XamlResourceContext _xamlResources = new();
    private readonly IFileDialogService _files;
    private readonly IUserDialogService _dialogs;
    private readonly IDesktopService _desktop;
    private readonly IClipboardService _clipboard;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<ShellViewModel> _logger;
    private readonly PerfLog _performance;
    private readonly StudioPaths _paths;
    private readonly CancellationTokenSource _lifetime = new();
    private string[] _allFiles = [];
    private bool _initialized;
    private bool _disposed;

    public ShellViewModel(DocumentStore store, SettingsStore settings, ShellLanguageServices language, ShellDesktopServices desktop, ShellPanes panes, StudioFeatures features, EditorPreferences editor, ShellToolServices tools, IUiDispatcher dispatcher, IMessenger messenger, ILogger<ShellViewModel> logger, IOptions<StudioPaths> paths)
    {
        _store = store; _settings = settings; _workspace = language.Workspace; _build = language.Build; _indexer = language.Indexer; _scaffolding = language.Scaffolding; _edits = language.Edits; _xaml = language.Xaml; _xamlFormatter = language.XamlFormatter;
        _files = desktop.Files; _dialogs = desktop.Dialogs; _desktop = desktop.Desktop; _clipboard = desktop.Clipboard; Theme = desktop.Theme;
        _dispatcher = dispatcher; Messenger = messenger; _logger = logger; _paths = paths.Value;
        Debugger = panes.Debugger; Terminal = panes.Terminal; Database = panes.Database; MemoryProfiler = panes.MemoryProfiler; PerformanceProfiler = panes.PerformanceProfiler; Designer = panes.Designer; Features = features; Editor = editor; CodeAssist = language.CodeAssist; _referenceCounts = language.ReferenceCounts;
        // System colours and syntax highlighting are not set until a theme is applied.
        Theme.Apply(ThemeName);
        Designer.AttachSourceHost(this);
        _agents = tools.Agents; Agents = tools.Agents.Settings;
        PerformanceProfiler.AttachHost(this); tools.Agents.Host.Attach(this);
        TaskList = new(this, tools.Tasks, messenger); FileGroups = new(this, tools.FileGroups, messenger); Problems = new(this, Diagnostics); ProjectErrors = new(_workspace, dispatcher, RefreshEditorDiagnostics, _lifetime.Token); ExternalChanges = new(this, store, dispatcher, tools.WatchOpenDocuments);
        Palette = new(this); ChangeReview = new(this, dispatcher); _verifiedEdits = new(this, store, _edits);
        Tasks = new(this, Terminal, dispatcher, messenger); Tests = new(this, _workspace, _build, dispatcher, messenger); Runtimes = new(this, tools.Runtimes);
        XamlAnalysis = new(this, store, _workspace, dispatcher, logger, _lifetime.Token, tools.WatchSources);
        _performance = tools.Performance;
        Network = tools.Network; Symbols = tools.Symbols;
        _updateLauncher = tools.UpdateLauncher; Updates = new(tools.Updates, this, dispatcher);
        OutputLogs = new(location => GuardAsync(() => NavigateAsync(location.Path, location.Line, location.Column)));
        Explorer = new(this, Projects, _desktop, _clipboard); WpfExplorer = new(); AutoSave = new(this, store, Editor, dispatcher, messenger); Breakpoints = new(this, Debugger, messenger);
        InitializeLineFollowing();
        // The group picker and the breakpoint settings are overlays as well, which the designer's native preview must not cover.
        FileGroups.Picker.PropertyChanged += OverlayFormChanged; Breakpoints.Settings.PropertyChanged += OverlayFormChanged;
        Images = new(dispatcher, tools.WatchOpenDocuments, path => RelatedFileLocator.LocationFor(path, WorkspaceRoot), ReportBackgroundFault, _lifetime.Token);
        InspectionSources = new(this, store); DesignerContext = new(Designer, this);
        LiveInspection = new(dispatcher);
        LiveInspection.AttachHost(this);
        InitializeXamlCleanup();
        WorkspaceLifecycle = new(this, busy => IsBusy = busy);
        DocumentSessions = new(this);
        BuildAndLaunch = new(this, WorkspaceLifecycle, DocumentSessions);
        features.Attach(this);
        InitializeHistory();
        InitializeExperience();
        InitializeResources();
        InitializeWorkbench();
        InitializeSettings();
        InitializeProjectScope();
        InitializeSession();
        InitializeBranchStatus();
        RegisterMessages();
        InitializeExplorerFiles();
        _workspace.WorkerExited += WorkerExited;
    }
    /// <summary>The application's message bus, for views that reach the rest of the application through the shell.</summary>
    public IMessenger Messenger { get; }
    public IThemeService Theme { get; }
    public DebuggerViewModel Debugger { get; }
    public TerminalViewModel Terminal { get; }
    public DatabasePaneViewModel Database { get; }
    public Features.Profiling.MemoryProfilerViewModel MemoryProfiler { get; }
    public ObservableCollection<EditorViewModel> Documents { get; } = [];
    /// <summary>The image tabs. While one is in front, <see cref="ActiveDocument"/> is null, as it is for a workbench.</summary>
    public ImageDocumentsViewModel Images { get; }
    public ObservableCollection<WorkspaceProject> Projects { get; } = [];
    public ObservableCollection<string> RecentWorkspaces { get; } = [];
    /// <summary>Replaced in one notification: the Search pane groups by file, and grouping re-sorts on every single add.</summary>
    public BulkObservableCollection<NavigationResult> SearchResults { get; } = [];
    /// <summary>Replaced in one notification so rapid editor/build diagnostic updates do not emit N+1 collection changes.</summary>
    public BulkObservableCollection<WorkspaceDiagnostic> Diagnostics { get; } = [];
    public IReadOnlyList<ScaffoldKind> ScaffoldKinds { get; } = [ScaffoldKind.ViewAndViewModel, ScaffoldKind.UserControl, ScaffoldKind.ViewModel, ScaffoldKind.ResourceDictionary, ScaffoldKind.Converter];
    public ObservableCollection<string> Configurations { get; } = ["Debug", "Release"];
    public string[] BuildActions { get; } = ["Resource", "Content", "None", "Page"];
    public ObservableCollection<string> TargetFrameworks { get; } = [];
    public ObservableCollection<string> LaunchProfiles { get; } = [];
    public event Action<string>? ToolRequested;
    public event Action<string>? WorkbenchCloseRequested;
    public event Action? LayoutResetRequested;
    public event Action? LayoutSaveRequested;
    public event Action? LayoutRestoreRequested;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(WindowTitle), nameof(HasWorkspace))] public partial WorkspaceSnapshot? Workspace { get; set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(SaveAsIsCommand))] public partial EditorViewModel? ActiveDocument { get; set; }
    [ObservableProperty] public partial string? ActiveWorkbench { get; set; }
    [ObservableProperty] public partial WorkspaceProject? StartupProject { get; set; }
    [ObservableProperty] public partial NavigationResult? SelectedSearchResult { get; set; }
    [ObservableProperty] public partial string Status { get; set; } = "Ready";
    /// <summary>The Output pane, with a log for each kind of operation.</summary>
    public OutputViewModel OutputLogs { get; }
    /// <summary>Everything in the Output pane.</summary>
    public string Output => OutputLogs.All.Text;
    /// <summary>True while a build, run, launch, load or reload holds the gate. A reload holds it too, so this alone answers "may another one start".</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CancelOperationCommand), nameof(BuildCommand), nameof(RestoreCommand), nameof(RebuildCommand), nameof(CleanCommand), nameof(RunCommand), nameof(TestCommand), nameof(RunTestAtCaretCommand), nameof(DebugTestAtCaretCommand),
        nameof(BuildSelectedCommand), nameof(RebuildSelectedCommand), nameof(CleanSelectedCommand), nameof(RestoreSelectedCommand), nameof(DebugCommand), nameof(RunWithInspectionCommand), nameof(DebugWithInspectionCommand), nameof(ReloadWorkspaceCommand))]
    [NotifyPropertyChangedFor(nameof(HasCancellableWork))]
    public partial bool IsBusy { get; private set; }
    partial void OnIsBusyChanged(bool value)
    {
        Tests.IsHostBusy = value;
        if (!value) IsBuilding = false;
    }
    /// <summary>The solution is open, and the language worker is still reading its projects: completion, navigation and reference counts are to come. Nothing else waits for it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCancellableWork))]
    [NotifyCanExecuteChangedFor(nameof(CancelOperationCommand))]
    public partial bool IsLoadingLanguageServices { get; private set; }
    /// <summary>Something is under way that the Stop button ends, for the button itself and the status bar's activity line.</summary>
    public bool HasCancellableWork => IsBusy || IsLoadingLanguageServices;
    private bool CanRunWorkspaceOperation() => !IsBusy;
    [ObservableProperty] public partial string Configuration { get; set; } = "Debug";
    [ObservableProperty] public partial string? TargetFramework { get; set; }
    [ObservableProperty] public partial string? LaunchProfile { get; set; }
    [ObservableProperty] public partial string SearchQuery { get; set; } = "";
    [ObservableProperty] public partial bool IsScaffoldOpen { get; set; }
    partial void OnIsScaffoldOpenChanged(bool value) => UpdateDesignerOverlay();
    private void UpdateDesignerOverlay() => Designer.IsOverlayOpen = Palette.IsOpen || IsScaffoldOpen || IsPreviewOpen || IsSettingsOpen || IsAboutOpen || FileGroups.Picker.IsOpen || Breakpoints.Settings.IsOpen || ProjectPicker.IsOpen;
    private void OverlayFormChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(FileGroupPickerViewModel.IsOpen)) UpdateDesignerOverlay(); }
    [ObservableProperty] public partial ScaffoldKind SelectedScaffoldKind { get; set; } = ScaffoldKind.ViewAndViewModel;
    [ObservableProperty] public partial string ScaffoldName { get; set; } = "CustomerView";
    [ObservableProperty] public partial bool AddDataTemplate { get; set; }
    [ObservableProperty] public partial string SelectedBuildAction { get; set; } = "Resource";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsLightTheme), nameof(IsDarkTheme))] public partial string ThemeName { get; set; } = "Dark";
    /// <summary>Inline parameter-name and type hints in C# editors.</summary>
    [ObservableProperty] public partial bool ShowInlayHints { get; set; } = true;
    partial void OnShowInlayHintsChanged(bool value) { foreach (var document in Documents) document.ShowInlayHints = value; }
    /// <summary>Who last changed the caret's line, shown after the line in editors of committed files.</summary>
    [ObservableProperty] public partial bool ShowInlineBlame { get; set; } = true;
    partial void OnShowInlineBlameChanged(bool value) { foreach (var document in Documents) document.ShowInlineBlame = value; }
    /// <summary>C# and XAML reference counts after declarations.</summary>
    [ObservableProperty] public partial bool ShowCodeLens { get; set; } = true;
    partial void OnShowCodeLensChanged(bool value) { foreach (var document in Documents) document.ShowCodeLens = value; }
    [RelayCommand] private void ToggleCodeLens() { ShowCodeLens = !ShowCodeLens; Status = ShowCodeLens ? "Reference counts shown" : "Reference counts hidden"; }
    [RelayCommand] private void ToggleInlineBlame() { ShowInlineBlame = !ShowInlineBlame; Status = ShowInlineBlame ? "Git history shown above C# members" : "Git history above members hidden"; }
    [RelayCommand] private void ToggleInlayHints() { ShowInlayHints = !ShowInlayHints; Status = ShowInlayHints ? "Inline hints shown" : "Inline hints hidden"; }
    [RelayCommand] private void CollapseAll() => ActiveDocument?.SetAllFolded(true);
    [RelayCommand] private void ExpandAll() => ActiveDocument?.SetAllFolded(false);
    /// <summary>The solution's name and the program's. An administrator's window says so: programs it starts run as administrator too, and what works from it may not from another.</summary>
    public string WindowTitle => (Workspace == null ? "WpfStudio" : $"{Path.GetFileNameWithoutExtension(Workspace.Path)} — WpfStudio") + (PrivilegeLevel.IsElevated ? " (Administrator)" : "");
    public bool HasWorkspace => Workspace != null;
    public bool IsWelcomeVisible => !HasDocuments;
    partial void OnWorkspaceChanged(WorkspaceSnapshot? value) { Messenger.Send(new WorkspaceChangedMessage(value)); NotifyWorkspaceSummary(); _partialPropertySupport.Clear(); XamlAnalysis.Reset(value); RecallReferenceCountsAsync(value?.Path).Forget(ReportBackgroundFault); }
    private readonly ReferenceCountMemory _referenceCounts;
    private async Task RecallReferenceCountsAsync(string? workspacePath)
    {
        if (!await _referenceCounts.OpenAsync(workspacePath)) return;
        foreach (var document in Documents) document.RecallCodeLenses();
    }
    // Also without a startup project, as when the solution closes: the refresh then only ends the listing still running in the old project's folder.
    // Not when the worker's model takes the place of the outline: the listing for the same project, which starts MSBuild, has only just begun.
    partial void OnStartupProjectChanged(WorkspaceProject? oldValue, WorkspaceProject? newValue)
    {
        if (IsLoadingLanguageServices && newValue is not null && oldValue?.ProjectPath == newValue.ProjectPath) return;
        _ = GuardAsync(RefreshLaunchChoicesAsync);
    }
    partial void OnConfigurationChanged(string value) { if (!string.IsNullOrWhiteSpace(value)) ScheduleContextReload(); }
    partial void OnTargetFrameworkChanged(string? value) { if (value != null) ScheduleContextReload(); }
    private void ScheduleContextReload() => WorkspaceLifecycle.ScheduleContextReload();
    /// <summary>Reloads now, or when the operation holding the gate ends.</summary>
    private Task ReloadWhenFreeAsync() => WorkspaceLifecycle.ReloadWhenFreeAsync();
    /// <summary>For internal callers: ExecuteAsync skips CanExecute, and on a running cancellable command it cancels that execution.</summary>
    private static Task ExecuteWhenAvailableAsync(IAsyncRelayCommand command) => WorkspaceLifecycleCoordinator.ExecuteWhenAvailableAsync(command);
    /// <summary>Takes down a progress status this operation set, unless something newer has replaced it already. An operation that
    /// ends without a result of its own must not leave "…" in the status bar, where it reads as work still under way.</summary>
    private void EndProgressStatus(string progress) { if (Status == progress) Status = "Ready"; }

    public async Task InitializeAsync(string[] arguments)
    {
        var updated = Updates.Start(arguments);
        var settings = await _settings.LoadAsync();
        ThemeName = settings.Theme;
        ShowInlayHints = settings.ShowInlayHints;
        ShowInlineBlame = settings.ShowInlineBlame;
        ShowCodeLens = settings.ShowCodeLens;
        ExternalChanges.AutoReloadUnchangedFiles = settings.AutoReloadUnchangedFiles;
        ShowQuickInfo = settings.ShowQuickInfo;
        Explorer.NestRelatedFiles = settings.NestRelatedFiles;
        OutputLogs.WordWrap = settings.WrapOutput;
        Explorer.TracksActiveFile = settings.TrackActiveFile;
        _cloneFolder = settings.CloneFolder;
        Editor.Load(settings.Editor);
        CodeAssist.Load(settings.CodeAssist);
        LoadDebuggingSettings(settings.Debugging);
        Network.Load(settings.Network ?? new());
        Symbols.Load(settings.Symbols ?? new());
        Configuration = settings.Configuration;
        ReopenLastWorkspace = settings.ReopenLastWorkspace;
        foreach (var recent in settings.RecentWorkspaces.Where(File.Exists)) RecentWorkspaces.Add(recent);
        _initialized = true; AutoSave.IsEnabled = true;
        // The MCP server starts only if Settings › Agents left it on; why it could not start is shown on that page.
        _agents.Server.InitializeAsync(_lifetime.Token).Forget(ReportBackgroundFault);
        // Reads agents.json and looks for each coding agent's program off the UI thread, for the Agents pane and the Start page.
        CodingAgents.InitializeAsync().Forget(ReportBackgroundFault);
        // Personal tasks are there before any workspace opens; a workspace load reads its own tasks again.
        await GuardAsync(Tasks.ReloadAsync);
        var asked = await Task.Run(() => OpenPaths.Plan(arguments.Where(argument => File.Exists(argument) || Directory.Exists(argument)), null, []), _lifetime.Token);
        var requested = asked.Workspace;
        // A start is a fresh one, on the Start page, unless Settings say otherwise. A restart for an update goes on where it was interrupted.
        var restoring = requested == null && (settings.ReopenLastWorkspace || updated != null) && settings.WorkspacePath != null && File.Exists(settings.WorkspacePath);
        // Read the previous session's files while the language worker loads; tabs still open in their saved order afterwards.
        var prefetched = restoring ? settings.OpenDocuments.Where(File.Exists).Select(path => DocumentSessions.PrefetchDocumentAsync(path, _lifetime.Token)).ToArray() : [];
        LanguageLoad? load = null;
        // Guarded: a workspace that cannot load, for example for a missing SDK, must not skip the recovery prompt, the saved layout and the recovery loop below.
        if (requested != null) await GuardAsync(async () => load = await WorkspaceLifecycle.OpenWorkspaceAsync(requested));
        else if (restoring) await GuardAsync(async () => load = await WorkspaceLifecycle.OpenWorkspaceAsync(settings.WorkspacePath!));
        if (Workspace != null && requested == null)
        {
            StartupProject = Projects.FirstOrDefault(p => p.ProjectPath == settings.StartupProject) ?? StartupProject;
            foreach (var path in settings.OpenDocuments.Where(File.Exists)) await GuardAsync(() => OpenDocumentAsync(path));
        }
        await OpenFilesAsync(asked);
        foreach (var state in await Task.WhenAll(prefetched))
            if (state != null && !Documents.Any(d => ReferenceEquals(d.State, state))) _store.Close(state);
        await DocumentSessions.RecoverPreviousSessionAsync();
        LayoutRestoreRequested?.Invoke();
        DocumentSessions.StartRecoveryLoop(_lifetime.Token);
        // The window is ready and the tabs are open; only the language services are still to come.
        if (load is not null) await GuardAsync(() => load.Completion);
        // Last, so that loading the workspace does not replace it.
        if (updated != null) { Status = updated; AppendOutput(updated + "."); }
    }
    [RelayCommand] private Task OpenWorkspaceAsync() => GuardAsync(async () => { var path = await _files.OpenFileAsync("Open solution or project", "Solutions, solution filters and projects|*.sln;*.slnx;*.slnf;*.csproj"); if (path != null) await OpenAndLoadBehindAsync(path); });
    [RelayCommand] private Task OpenRecentAsync(string? path) => path == null ? Task.CompletedTask : GuardAsync(() => OpenAndLoadBehindAsync(path));
    [RelayCommand] private Task OpenFileAsync() => GuardAsync(async () => { var path = await _files.OpenFileAsync("Open file", FileTypes.OpenFilter); if (path != null) await OpenDocumentAsync(path); });
    /// <summary>Opens a workspace and waits until its language services are ready.</summary>
    public Task LoadWorkspaceAsync(string path) => WorkspaceLifecycle.LoadWorkspaceAsync(path);
    /// <summary>For commands: done as soon as the workspace is shown. The language services follow, and what goes wrong with them is reported when it does.</summary>
    private async Task OpenAndLoadBehindAsync(string path)
    {
        if (await WorkspaceLifecycle.OpenWorkspaceAsync(path) is { } load) load.Completion.Forget(ReportBackgroundFault);
    }
    // Any other status written meanwhile is newer than the refresh's result and stays.
    private bool _statusShowsModelRefresh;
    partial void OnStatusChanged(string value) => _statusShowsModelRefresh = false;
    private void ShowWorkspaceStatus(WorkspaceSnapshot snapshot, bool refreshingModel)
    {
        Status = $"{LoadedProjects.Summary(snapshot)} · SDK {snapshot.SdkVersion}" + (refreshingModel ? " · refreshing project model…" : "");
        _statusShowsModelRefresh = refreshingModel;
    }
    // A cached start is replaced by a full MSBuild load while the editor stays usable.
    private async Task RefreshSavedProjectModelAsync(string path, string configuration)
    {
        // Project files that change meanwhile are read by a refresh of their own once this one is done.
        _projectRefreshRunning = true;
        try
        {
            var snapshot = await _workspace.RefreshAsync(new(path, configuration, Projects: ChosenProjects), _lifetime.Token);
            // A workspace opened or reloaded meanwhile restarted the worker and supersedes this result.
            if (WorkspaceLifecycle.IsLoading || Workspace?.Path != snapshot.Path || Configuration != configuration) return;
            Workspace = snapshot;
            await WorkspaceLifecycle.ApplyWorkspaceProjectsAsync(StartupProject?.ProjectPath);
            foreach (var issue in snapshot.Issues) AppendOutput(issue.Severity + ": " + issue.Message);
            foreach (var doc in Documents) await doc.SyncAsync(_lifetime.Token);
            await RefreshWpfAsync();
            if (_statusShowsModelRefresh) ShowWorkspaceStatus(snapshot, refreshingModel: false);
            XamlAnalysis.Request();
            CheckRuntimes(snapshot.Path);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            AppendOutput("Project model refresh: " + exception.Message);
            // The saved model stays in use, so the status must stop promising a refresh.
            if (_statusShowsModelRefresh && Workspace is { } current) Status = $"{LoadedProjects.Summary(current)} · SDK {current.SdkVersion} · project model refresh failed; see Output";
        }
        finally
        {
            _projectRefreshRunning = false;
            if (_projectRefreshAgain) { _projectRefreshAgain = false; ScheduleProjectModelRefresh(); }
        }
    }
    [RelayCommand] private Task RestartWorkspaceAsync() => GuardAsync(async () => { Workspace = await _workspace.RestartAsync(_lifetime.Token); Status = "Language service restarted"; });
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private Task ReloadWorkspaceAsync(CancellationToken cancel) => GuardAsync(() => WorkspaceLifecycle.ReloadWorkspaceAsync(cancel));
    private Task RefreshLaunchChoicesAsync() => BuildAndLaunch.RefreshLaunchChoicesAsync();
    [RelayCommand] private Task OpenNodeAsync(ExplorerNode? node) => node switch
    {
        { Kind: ExplorerNodeKind.Dependency } => GuardAsync(() => OpenDependencyAsync(node)),
        null or { IsFolder: true } => Task.CompletedTask,
        _ => GuardAsync(() => OpenDocumentAsync(node.Path))
    };
    /// <summary>A click on a file, where the user has asked for it to show the file.</summary>
    [RelayCommand]
    private Task PreviewNodeAsync(ExplorerNode? node) => Editor.PreviewOnClick && node is { Kind: ExplorerNodeKind.File, IsFolder: false }
        ? GuardAsync(() => DocumentSessions.PreviewDocumentAsync(node.Path))
        : Task.CompletedTask;
    /// <summary>A package opens the package manager for its project and a project reference opens that project file. Assemblies and frameworks have no source to open.</summary>
    private async Task OpenDependencyAsync(ExplorerNode node)
    {
        if (node.Dependency?.Kind == "Package") await OpenProjectPackagesAsync(node.ProjectPath);
        else if (node.Dependency?.Kind == "Project" && File.Exists(node.Path)) await OpenDocumentAsync(node.Path);
        else Status = node.ToolTip;
    }
    public Task OpenDocumentAsync(string path) => DocumentSessions.OpenDocumentAsync(path);
    private void AddDocument(DocumentState state) => DocumentSessions.AddDocument(state);
    public Task<bool> CloseDocumentAsync(EditorViewModel document, bool discardChanges = false) => DocumentSessions.CloseDocumentAsync(document, discardChanges);
    [RelayCommand] private Task CloseActiveAsync() => GuardAsync(async () => { if (ActiveWorkbench is { } workbench) WorkbenchCloseRequested?.Invoke(workbench); else if (Images.Active is { } image) CloseImage(image); else if (ActiveDocument != null) await CloseDocumentAsync(ActiveDocument); });
    private bool CanSaveActiveDocument() => ActiveDocument != null;
    [RelayCommand(CanExecute = nameof(CanSaveActiveDocument))] private Task SaveAsync() => GuardAsync(async () => { if (ActiveDocument != null) await SaveDocumentAsync(ActiveDocument); });
    [RelayCommand] private Task SaveAllAsync() => GuardAsync(async () => await SaveAllDocumentsAsync());
    private Task<bool> SaveDocumentAsync(EditorViewModel doc) => DocumentSessions.SaveDocumentAsync(doc);
    private Task<bool> SaveAllDocumentsAsync() => DocumentSessions.SaveAllDocumentsAsync();
    [RelayCommand] private Task ReloadDocumentAsync() => GuardAsync(() => DocumentSessions.ReloadActiveDocumentAsync());
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private Task BuildAsync(CancellationToken cancel) => BuildAndLaunch.RunBuildAsync(BuildOperation.Build, cancel);
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private Task RestoreAsync(CancellationToken cancel) => BuildAndLaunch.RunBuildAsync(BuildOperation.Restore, cancel);
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private Task RebuildAsync(CancellationToken cancel) => BuildAndLaunch.RunBuildAsync(BuildOperation.Rebuild, cancel);
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private Task CleanAsync(CancellationToken cancel) => BuildAndLaunch.RunBuildAsync(BuildOperation.Clean, cancel);
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private async Task RunAsync(CancellationToken cancel) { if (await TryRunLaunchSetAsync(debug: false, cancel)) return; await BuildAndLaunch.RunBuildAsync(BuildOperation.Run, cancel); }
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private Task TestAsync(CancellationToken cancel) => Tests.RunEverythingAsync(cancel);
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private Task BuildSelectedAsync(CancellationToken cancel) => BuildAndLaunch.RunSelectedBuildAsync(BuildOperation.Build, cancel);
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private Task RebuildSelectedAsync(CancellationToken cancel) => BuildAndLaunch.RunSelectedBuildAsync(BuildOperation.Rebuild, cancel);
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private Task CleanSelectedAsync(CancellationToken cancel) => BuildAndLaunch.RunSelectedBuildAsync(BuildOperation.Clean, cancel);
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRunWorkspaceOperation))] private Task RestoreSelectedAsync(CancellationToken cancel) => BuildAndLaunch.RunSelectedBuildAsync(BuildOperation.Restore, cancel);
    private bool CanCancelOperation() => IsBusy || IsLoadingLanguageServices;
    /// <summary>The toolbar's one Stop button: it cancels whichever operation holds the gate, including a workspace load, which no command started, or else the loading of language services.</summary>
    [RelayCommand(CanExecute = nameof(CanCancelOperation))] private void CancelOperation() { WorkspaceLifecycle.Cancel(); Status = "Cancelling…"; }
    // Continue is not a workspace operation, so F5 keeps working while, say, a build runs beside a paused session.
    private bool CanDebug() => !IsBusy || Debugger.IsStopped;
    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanDebug))] private async Task DebugAsync(CancellationToken cancel) { if (await TryRunLaunchSetAsync(debug: true, cancel)) return; await BuildAndLaunch.DebugAsync(cancel); }
    private void RefreshEditorDiagnostics()
    {
        var live = CurrentEditorDiagnostics().ToList();
        live.AddRange(ProjectErrors.Beyond(Documents, live));
        // A build or task prints what is listed here already, but without its offsets or project.
        var known = live.Select(PlaceOf).ToHashSet();
        Diagnostics.ReplaceAll(live.Concat(XamlAnalysis.CurrentProjectDiagnostics()).Concat(CurrentWpfIndexDiagnostics())
            .Concat(BuildAndLaunch.BuildDiagnostics.Concat(Tasks.Diagnostics).Where(diagnostic => !known.Contains(PlaceOf(diagnostic)))).Distinct());
        Problems.Refresh();
        RefreshWpfIssues();
    }
    private static (string Id, string? Path, int Line, int Column) PlaceOf(WorkspaceDiagnostic diagnostic) =>
        (diagnostic.Id, diagnostic.Path?.ToUpperInvariant(), diagnostic.Line, diagnostic.Column);
    private IEnumerable<WorkspaceDiagnostic> CurrentEditorDiagnostics(bool xamlOnly = false) => Documents
        .Where(editor => (!xamlOnly || editor.IsXaml) && (XamlAnalysis.XamlContextsAvailable || !editor.IsXaml))
        .Where(editor => !editor.IsXaml || !XamlAnalysis.CoversEditor(editor))
        .SelectMany(editor => editor.Diagnostics.Select(WithProject));
    private IEnumerable<WorkspaceDiagnostic> CurrentWpfIndexDiagnostics() => (WpfExplorer.Index?.Diagnostics ?? []).Where(issue =>
        !XamlAnalysis.IsIndexDiagnosticStale(issue) && (issue.Path is null || _store.Find(issue.Path) is not { } document ||
         (WpfExplorer.Index!.Texts.TryGetValue(issue.Path, out var indexed) && indexed == document.Content)) &&
        (issue.Id != "XAML001" || !Documents.Any(editor => editor.State.Path.Equals(issue.Path, StringComparison.OrdinalIgnoreCase) &&
            editor.Diagnostics.Any(diagnostic => diagnostic.Id == "XAMLSYNTAX001"))));
    // The project of each file, made anew for each snapshot: the diagnostics are listed again after every edit.
    private (WorkspaceSnapshot Snapshot, Dictionary<string, WorkspaceProject> Owners)? _fileOwners;
    /// <summary>An open file is analyzed on its own, so what is found there does not say which project it is in.</summary>
    private WorkspaceDiagnostic WithProject(WorkspaceDiagnostic diagnostic)
    {
        if (diagnostic.ProjectName is not null || diagnostic.Path is null || Workspace is not { } workspace) return diagnostic;
        if (!ReferenceEquals(_fileOwners?.Snapshot, workspace))
        {
            var owners = new Dictionary<string, WorkspaceProject>(StringComparer.OrdinalIgnoreCase);
            foreach (var project in workspace.Projects)
                foreach (var file in project.Files)
                    owners.TryAdd(file.Path, project);
            _fileOwners = (workspace, owners);
        }
        return _fileOwners!.Value.Owners.TryGetValue(diagnostic.Path, out var owner)
            ? diagnostic with { ProjectPath = diagnostic.ProjectPath ?? owner.ProjectPath, ProjectName = ProjectNames.Shown(owner).Name }
            : diagnostic;
    }
    private void RefreshWpfIssues()
    {
        WpfExplorer.SetIssues(CurrentWpfIndexDiagnostics().Concat(XamlAnalysis.CurrentProjectDiagnostics()).Concat(CurrentEditorDiagnostics(xamlOnly: true)).Distinct());
    }
    [RelayCommand] private Task FindReferencesAsync() => GuardAsync(FindLanguageSymbolReferencesAsync);
    [RelayCommand] private Task FormatAsync() => GuardAsync(() => FormatActiveDocumentAsync());
    [RelayCommand] private Task RenameSymbolAsync() => GuardAsync(RenameLanguageSymbolAsync);
    [RelayCommand] private Task UndoWorkspaceEditAsync() => GuardAsync(async () =>
    {
        foreach (var path in await _edits.UndoAsync())
        {
            var document = Documents.FirstOrDefault(d => d.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            // The same bookkeeping as closing the tab: otherwise the designer stays on a file that no longer exists and XAML analysis keeps its text as an overlay.
            if (document != null) await DocumentSessions.UntrackAndDisposeDocumentAsync(document);
            await _workspace.CloseDocumentAsync(path);
        }
        if (ActiveDocument != null && !Documents.Contains(ActiveDocument)) ActiveDocument = Documents.LastOrDefault();
        OnPropertyChanged(nameof(IsWelcomeVisible)); Status = "Workspace edit undone";
        if (_workspace.IsConnected)
        {
            try
            {
                // Undo restores all buffers synchronously. Publish only this
                // completed state, including XAML and unchanged prerequisites.
                var result = await _workspace.ReconcileNameProjectionsAsync(OpenLanguageBuffers(), _lifetime.Token);
                if (!result.Accepted) throw new InvalidOperationException(result.Status ?? "The restored editor buffers could not be synchronized.");
                if (!string.IsNullOrWhiteSpace(result.Status))
                {
                    AppendOutput("Undo language-service refresh: " + result.Status);
                    Status += SymbolWarnings([result.Status]);
                }
            }
            catch (Exception exception)
            {
                Status = "Workspace edit undone; language-service refresh is pending.";
                AppendOutput("Workspace edit undone; language-service refresh: " + exception.Message);
            }
        }
    });
    [RelayCommand] private Task NavigateSearchAsync(NavigationResult? result) => result == null ? Task.CompletedTask : GuardAsync(() => NavigateSymbolResultAsync(result));
    [RelayCommand] private Task NavigateDiagnosticAsync(WorkspaceDiagnostic? diagnostic) => diagnostic?.Path == null ? Task.CompletedTask : GuardAsync(async () =>
    {
        if (!await XamlAnalysis.VerifyDiagnosticAsync(diagnostic)) { Status = "The diagnostic source changed. Refresh project XAML analysis before navigating."; XamlAnalysis.Request(); return; }
        await OpenDocumentAsync(diagnostic.Path);
        if (ActiveDocument is not { } editor || !XamlAnalysis.IsOpenedDiagnosticCurrent(diagnostic, editor.State))
        { Status = "The diagnostic source changed while opening it. Refresh project XAML analysis before navigating."; return; }
        SelectXamlDiagnosticContext(editor, diagnostic);
        await NavigateAsync(diagnostic.Path, diagnostic.Line, diagnostic.Column);
    });
    [RelayCommand] private Task NavigateWpfAsync(WpfItem? item) => item == null ? Task.CompletedTask : GuardAsync(() => NavigateAsync(item.Path, item.Line, 1));
    public async Task NavigateAsync(string path, int line, int column, bool execution = false)
    {
        if (!execution) RecordNavigationOrigin();
        await OpenDocumentAsync(path);
        if (ActiveDocument is not { } doc || !doc.State.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) return;
        var text = doc.State.Content; var offset = 0;
        for (var i = 1; i < line; i++) { var next = text.IndexOf('\n', offset); if (next < 0) break; offset = next + 1; }
        doc.Navigate(Math.Min(text.Length, offset + Math.Max(0, column - 1)));
        if (execution) { foreach (var other in Documents) other.ExecutionLine = -1; doc.ExecutionLine = line; }
    }
    private bool _wpfRefreshScheduled;
    private void ScheduleWpfRefresh(WorkspaceSnapshot workspace)
    {
        if (_wpfRefreshScheduled || _disposed) return;
        _wpfRefreshScheduled = true;
        Task.Delay(150, _lifetime.Token).ContinueWith(_ => _dispatcher.Post(() =>
        {
            _wpfRefreshScheduled = false;
            if (!_disposed && ReferenceEquals(workspace, Workspace)) RefreshWpfAsync().Forget(ReportBackgroundFault);
        }), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default).Forget();
    }
    [RelayCommand] private Task RefreshWpfAsync() => GuardAsync(async () =>
    {
        if (Workspace == null) return;
        var workspace = Workspace;
        // A change during the scan outdates its result, so scan again. Closing a document always causes one:
        // the language client reports a semantic change, and the request it posts lands while the close waits here.
        // A save also raises several watcher events in a few milliseconds, so give those a moment to settle first.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) await Task.Delay(50, _lifetime.Token);
            var revision = XamlAnalysis.IndexRevision;
            var buffers = _store.Documents.ToDictionary(d => d.Path, d => d.Content, StringComparer.OrdinalIgnoreCase);
            var index = await Task.Run(() => _indexer.IndexAsync(workspace, buffers, _lifetime.Token));
            if (!ReferenceEquals(workspace, Workspace)) return;
            if (revision != XamlAnalysis.IndexRevision) continue;
            WpfExplorer.SetIndex(index); _xaml.Index = index;
            XamlAnalysis.MarkIndexRefreshed();
            RefreshEditorDiagnostics(); RefreshAllRelated();
            XamlAnalysis.Schedule();
            return;
        }
        // Revisions kept changing across all three attempts; reschedule once after a brief settle instead of dropping the refresh.
        ScheduleWpfRefresh(workspace);
    });
    [RelayCommand] private Task RenameResourceAsync() => GuardAsync(async () =>
    {
        if (WpfExplorer.Index is not { } index || WpfExplorer.SelectedItem is not { Key: not null } item) { Status = "Select a keyed resource in WPF Explorer"; return; }
        var declaration = index.Resources.FirstOrDefault(r => r.Path == item.Path && r.Key == item.Key && r.Line == item.Line);
        if (declaration == null) { Status = "The selected resource is no longer in the WPF index. Refresh the index and try again."; return; }
        var name = await _dialogs.PromptAsync("Rename resource", "New resource key:", declaration.Key); if (name == null) return;
        if (!ReferenceEquals(index, WpfExplorer.Index)) { Status = "The WPF index changed while prompting. Retry the rename."; return; }
        var changes = _indexer.RenameResource(index, declaration, name);
        if (await PreviewAsync("Rename resource", changes, "Only references resolved to this declaration are changed. Code-generated keys and unresolved runtime references require review.")) { await ApplyChangesAsync(changes); await RefreshWpfAsync(); }
    });
    [RelayCommand] private Task SwitchRelatedAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument == null) return;
        var path = ActiveDocument.State.Path;
        // Conventional names first (view → code-behind → view model), then declared DataContext links.
        var next = ConventionalRelated(path).FirstOrDefault() ?? DataContextRelated(path).FirstOrDefault();
        if (next != null) await OpenDocumentAsync(next); else Status = "No paired view, code-behind, or view model found";
    });
    [RelayCommand] private void NewWpfItem() { if (StartupProject == null) { Status = "Open a project first"; return; } IsScaffoldOpen = true; }
    [RelayCommand] private void CancelScaffold() => IsScaffoldOpen = false;
    [RelayCommand] private Task CreateWpfItemAsync() => GuardAsync(async () =>
    {
        if (StartupProject == null) return;
        var target = Projects.FirstOrDefault(p => p.ProjectPath == Explorer.SelectedNode?.ProjectPath) ?? StartupProject;
        var root = Path.GetDirectoryName(target.ProjectPath)!;
        var directory = Explorer.SelectedNode is { IsFolder: true } && Directory.Exists(Explorer.SelectedNode.Path) && (Explorer.SelectedNode.Path.Equals(root, StringComparison.OrdinalIgnoreCase) || Explorer.SelectedNode.Path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) ? Explorer.SelectedNode.Path : root;
        var changes = await _scaffolding.CreateAsync(target.ProjectPath, directory, ScaffoldName, SelectedScaffoldKind, AddDataTemplate);
        IsScaffoldOpen = false;
        if (await PreviewAsync("Create WPF files", changes, AddDataTemplate ? "Merge the generated Templates.xaml dictionary into application resources to activate the view mapping." : "")) { await ApplyChangesAsync(changes); Status = "Created in editor buffers. Save All to write the files."; }
    });
    // Whether a project can use partial [ObservableProperty] properties, which takes an MSBuild evaluation to find out.
    private readonly Dictionary<string, bool> _partialPropertySupport = new(StringComparer.OrdinalIgnoreCase);
    private async Task<bool> SupportsPartialPropertiesAsync(EditorViewModel document)
    {
        var owners = Projects.Where(p => p.Files.Any(f => f.Path.Equals(document.State.Path, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (owners.Length != 1) return false;
        if (_partialPropertySupport.TryGetValue(owners[0].ProjectPath, out var known)) return known;
        var context = await ScaffoldProjectContext.TryEvaluateAsync(owners[0].ProjectPath, _lifetime.Token);
        return _partialPropertySupport[owners[0].ProjectPath] = context?.SupportsPartialProperties == true;
    }
    [RelayCommand] private Task InsertPropertyAsync() => GuardAsync(async () =>
    {
        var document = ActiveDocument;
        if (document == null || document.IsReadOnly || document.State.Extension != ".cs") { Status = "Open a C# file to insert an observable property"; return; }
        bool partial = await SupportsPartialPropertiesAsync(document);
        if (!ReferenceEquals(document, ActiveDocument)) return;
        // With the editor on screen the member is a snippet: it goes where a member belongs, at the indentation of its
        // neighbours, and its type and name are typed in place rather than asked for in a dialog.
        if (document.InsertMember(WpfStudio.Core.Text.SnippetCatalog.Find(partial ? "obsprop" : "obsfield", ".cs")!, "CommunityToolkit.Mvvm.ComponentModel"))
        { Status = "Type the property's type and name. Tab moves between them; Enter finishes."; return; }
        var name = await _dialogs.PromptAsync("Observable property", "Property name:", "Title"); if (string.IsNullOrWhiteSpace(name)) return;
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$")) throw new ArgumentException("Enter a valid property name.");
        var template = ScaffoldTemplates.Property(name, partial).Replace("[ObservableProperty]", "[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]", StringComparison.Ordinal);
        var changes = new[] { MemberChange(document, template, "Insert an observable property") };
        if (await PreviewAsync("Insert observable property", changes, "Place inside a view model derived from ObservableObject. Partial properties require a partial class and the CommunityToolkit.Mvvm namespace.")) await ApplyChangesAsync(changes);
    });
    [RelayCommand] private Task InsertCommandAsync() => GuardAsync(async () =>
    {
        var document = ActiveDocument;
        if (document == null || document.IsReadOnly || document.State.Extension != ".cs") { Status = "Open a C# file to insert a relay command"; return; }
        if (document.InsertMember(WpfStudio.Core.Text.SnippetCatalog.Find("relayasync", ".cs")!, "CommunityToolkit.Mvvm.Input"))
        { Status = "Type the command's name, then its body. Tab moves on; Enter finishes."; return; }
        var name = await _dialogs.PromptAsync("Relay command", "Command method name:", "Refresh"); if (string.IsNullOrWhiteSpace(name)) return;
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$")) throw new ArgumentException("Enter a valid method name.");
        var snippet = $"    [CommunityToolkit.Mvvm.Input.RelayCommand]\n    private async System.Threading.Tasks.Task {name}Async(System.Threading.CancellationToken cancellationToken)\n    {{\n        await System.Threading.Tasks.Task.CompletedTask;\n    }}\n";
        var changes = new[] { MemberChange(document, snippet, "Insert a generated relay command") };
        if (await PreviewAsync("Insert relay command", changes, "Place inside a partial view model. Add the command's implementation after generation.")) await ApplyChangesAsync(changes);
    });
    /// <summary>A member written where one belongs near the caret, for review. <paramref name="template"/> is indented by four spaces, as the scaffolding templates are.</summary>
    private static FileChange MemberChange(EditorViewModel document, string template, string description)
    {
        var state = document.State;
        var newLine = state.Content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var member = string.Join("\n", template.Split('\n').Select(line => line.StartsWith("    ", StringComparison.Ordinal) ? line[4..] : line));
        var place = MemberPlacement.Find(state.Content, state.CaretOffset, "    ", newLine);
        return new FileChange(state.Path, state.Content, MemberPlacement.Apply(state.Content, place, member, newLine), description);
    }
    [RelayCommand] private Task ImportAssetAsync() => GuardAsync(async () =>
    {
        if (StartupProject == null) return;
        var targetProject = Projects.FirstOrDefault(p => p.ProjectPath == Explorer.SelectedNode?.ProjectPath) ?? StartupProject;
        var source = await _files.OpenFileAsync("Import resource asset", "Assets|*.png;*.bmp;*.jpg;*.jpeg;*.gif;*.ico;*.tif;*.tiff;*.svg;*.ttf;*.otf|All files|*.*"); if (source == null) return;
        var destination = Path.Combine(Path.GetDirectoryName(targetProject.ProjectPath)!, "Assets", Path.GetFileName(source));
        if (File.Exists(destination)) throw new IOException("An asset with that name already exists.");
        // A review that is declined must not leave the project file behind as a hidden buffer that no later change on disk refreshes.
        await _verifiedEdits.ReleasingOpenedTargetsAsync([targetProject.ProjectPath], async () =>
        {
            var project = await _store.OpenAsync(targetProject.ProjectPath);
            var change = ProjectFileEditor.SetBuildAction(project.Path, project.Content, destination, "Resource");
            if (!await PreviewAsync("Import asset", [change], $"Copy {source} to {destination}")) return;
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(source, destination, false);
            try { await ApplyChangesAsync([change]); }
            catch { File.Delete(destination); throw; }
            Status = ProjectFileEditor.PackUri(project.Path, destination, targetProject.AssemblyName);
        });
    });
    [RelayCommand] private Task SetBuildActionAsync() => GuardAsync(async () =>
    {
        var path = WpfExplorer.SelectedItem?.Path ?? Explorer.SelectedNode?.Path; if (path == null) return;
        var owner = ResolveAssetOwner(path);
        await _verifiedEdits.ReleasingOpenedTargetsAsync([owner.ProjectPath], async () =>
        {
            var project = await _store.OpenAsync(owner.ProjectPath);
            var change = ProjectFileEditor.SetBuildAction(project.Path, project.Content, path, SelectedBuildAction);
            if (await PreviewAsync("Change build action", [change], "")) await ApplyChangesAsync([change]);
        });
    });
    private WorkspaceProject ResolveAssetOwner(string path)
    {
        var owners = Projects.Where(p => p.Files.Any(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (Explorer.SelectedNode?.Path == path && owners.FirstOrDefault(p => p.ProjectPath == Explorer.SelectedNode.ProjectPath) is { } selected) return selected;
        if (owners.Length == 1) return owners[0];
        throw new InvalidOperationException(owners.Length == 0 ? "This file is not an evaluated project item. Refresh the workspace first." : "This linked asset belongs to multiple projects. Select it under the intended project in Solution Explorer.");
    }
    [RelayCommand] private Task ShowPackUriAsync() => GuardAsync(() =>
    {
        var path = WpfExplorer.SelectedItem?.Path ?? Explorer.SelectedNode?.Path;
        if (path != null) { var owner = ResolveAssetOwner(path); var logicalPath = owner.Files.First(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).LogicalPath; var uri = ProjectFileEditor.PackUri(owner.ProjectPath, path, owner.AssemblyName, logicalPath); AppendOutput(uri); ToolRequested?.Invoke(Workbenches.Output); Status = uri; }
        return Task.CompletedTask;
    });
    private Task<bool> PreviewAsync(string title, IReadOnlyList<FileChange> changes, string warnings) => ChangeReview.ShowAsync(title, changes, warnings);
    private async Task ApplyChangesAsync(IReadOnlyList<FileChange> changes) { await _edits.ApplyAsync(changes); foreach (var change in changes) AddDocument(_store.Find(change.Path)!); }
    /// <summary>Prepares, reviews and applies a worker edit result: the shared tail of the edit commands that need no further verification.</summary>
    private async Task<bool> ReviewAndApplyAsync(string title, WorkspaceEditResult result)
    {
        var applied = false;
        // Preparing opens every target file; the ones nobody kept are closed again when the review is declined or preparing fails part-way.
        await _verifiedEdits.ReleasingOpenedTargetsAsync(result.Documents.Select(edit => edit.Path), async () =>
        {
            var changes = await _edits.PrepareAsync(result);
            if (!await PreviewAsync(title, changes, string.Join(Environment.NewLine, result.Warnings))) return;
            await ApplyChangesAsync(changes);
            applied = true;
        });
        return applied;
    }
    [RelayCommand] private void QuickOpen() => Palette.OpenFiles();
    [RelayCommand] private void CommandPalette() => Palette.OpenCommands();
    [RelayCommand] private void ToggleTheme() => ThemeName = ThemeName == "Dark" ? "Light" : "Dark";
    [RelayCommand] private void ShowTool(string? name)
    {
        if (name == Workbenches.Packages) OpenPackagesCommand.ExecuteAsync(null).Forget(ReportBackgroundFault);
        else if (name == Workbenches.Git) OpenGitCommand.ExecuteAsync(null).Forget(ReportBackgroundFault);
        else if (name == Workbenches.DevOps) OpenDevOpsCommand.ExecuteAsync(null).Forget(ReportBackgroundFault);
        else if (name == Workbenches.ApiClient) OpenApiClientCommand.ExecuteAsync(null).Forget(ReportBackgroundFault);
        else if (name == Workbenches.Designer) OpenDesignerCommand.ExecuteAsync(null).Forget(ReportBackgroundFault);
        else if (name != null) ToolRequested?.Invoke(name);
    }
    [RelayCommand] private void SaveLayout() { LayoutSaveRequested?.Invoke(); Status = "Layout saved"; }
    [RelayCommand] private void ResetLayout() => LayoutResetRequested?.Invoke();
    public void AppendOutput(string line) => AppendOutput(line, OutputSources.General);
    public void AppendOutput(string line, string source) => OutputLogs.Append(line, source);
    public async Task<bool> TryCloseAsync()
    {
        if (IsPreviewOpen) { Status = "Apply or cancel the open change preview before closing"; return false; }
        using var holdAutoSave = await AutoSave.SuspendAsync();
        if (!await Database.ConfirmCloseAllAsync()) return false;
        if (!await CodingAgents.ConfirmEndSessionsAsync(null, exiting: true)) return false;
        foreach (var doc in Documents.Where(d => d.State.IsDirty).ToArray())
        {
            var decision = await _dialogs.AskSaveAsync(doc.State.Name);
            if (decision == SaveDecision.Cancel) return false;
            if (decision == SaveDecision.Save && !await SaveDocumentAsync(doc)) return false;
        }
        // Closing for good: documents whose edits were discarded must never be saved afterwards.
        AutoSave.Stop();
        WorkspaceLifecycle.Stop();
        LayoutSaveRequested?.Invoke(); await SaveSettingsAsync();
        await _referenceCounts.SaveAsync();
        await Database.CompleteCloseAsync();
        _lifetime.Cancel(); await DocumentSessions.StopRecoveryLoopAsync();
        await FinishHistoryAsync();
        foreach (var doc in Documents) await _store.DeleteRecoveryAsync(doc.State.Path);
        return true;
    }
    private Task SaveSettingsAsync() => _settings.SaveAsync(new StudioSettings { RecentWorkspaces = RecentWorkspaces.ToList(), OpenDocuments = OpenTabs.Select(tab => tab.ContentId).ToList(), WorkspacePath = Workspace?.Path, ReopenLastWorkspace = ReopenLastWorkspace, Configuration = Configuration, StartupProject = StartupProject?.ProjectPath, Theme = ThemeName, ShowInlayHints = ShowInlayHints, ShowInlineBlame = ShowInlineBlame, ShowCodeLens = ShowCodeLens, AutoReloadUnchangedFiles = ExternalChanges.AutoReloadUnchangedFiles, ShowQuickInfo = ShowQuickInfo, NestRelatedFiles = Explorer.NestRelatedFiles, WrapOutput = OutputLogs.WordWrap, TrackActiveFile = Explorer.TracksActiveFile, CloneFolder = _cloneFolder, Editor = Editor.ToSettings(), CodeAssist = CodeAssist.ToSettings(), Debugging = DebuggingSettings(), Network = Network.ToSettings(), Symbols = Symbols.ToSettings() });
    private async Task GuardAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { Status = "Cancelled"; }
        catch (Exception ex) { _logger.LogError(ex, "Operation failed"); Status = ex.Message; AppendOutput(ex.ToString()); }
    }
    /// <summary>For work nobody awaits: logs and shows its fault as a guarded command would. Safe on any thread.</summary>
    private void ReportBackgroundFault(Exception fault)
    {
        _logger.LogError(fault, "Background operation failed");
        _dispatcher.Post(() => { if (!_disposed) { Status = fault.Message; AppendOutput(fault.ToString()); } });
    }
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        Messenger.UnregisterAll(this); _workspace.WorkerExited -= WorkerExited;
        XamlAnalysis.Dispose(); ProjectErrors.Dispose(); ExternalChanges.Dispose(); Images.Dispose(); AutoSave.Dispose(); DisposeSettings(); DisposeProjectRefresh(); TaskList.Dispose(); Tasks.Dispose(); Palette.Dispose();
        FileGroups.Picker.PropertyChanged -= OverlayFormChanged; Breakpoints.Settings.PropertyChanged -= OverlayFormChanged;
        Breakpoints.Dispose();
        BranchStatus.Dispose();
        await CloseShowcasesAsync();
        Solutions.Dispose();
        Features.Dispose();
        Updates.Dispose();
        WorkspaceLifecycle.Stop(); _lifetime.Cancel(); await DocumentSessions.StopRecoveryLoopAsync();
        // Its MSBuild process runs in the startup project's folder, as the worker stopped below does.
        await BuildAndLaunch.StopLaunchChoicesAsync();
        await FinishHistoryAsync();
        DocumentSessions.DisposeAllDocuments();
        // Dispose UI-bound commands while the shell still owns its dispatcher
        // context; DI may continue its remaining asynchronous disposal off-thread.
        await Database.DisposeAsync();
        await DesignerContext.DisposeAsync();
        await Designer.DisposeAsync();
        await LiveInspection.DisposeAsync();
        await MemoryProfiler.DisposeAsync();
        // Before the shell goes: a tool call that arrives now must not reach a shell that is taking itself apart.
        await _agents.Server.DisposeAsync();
        await PerformanceProfiler.DisposeAsync();
        await _workspace.DisposeAsync(); _lifetime.Dispose();
    }
}
