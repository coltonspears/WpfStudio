using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Runtimes;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Features.WpfExplorer;
using WpfStudio.App.Features.XamlAnalysis;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Runtime.Terminal;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

internal interface IWorkspaceLifecycleHost
{
    WorkspaceSnapshot? Workspace { get; set; }
    WorkspaceProject? StartupProject { get; set; }
    string Configuration { get; set; }
    /// <summary>The projects of the solution chosen to load, or null when the workspace file decides.</summary>
    IReadOnlyList<string>? ChosenProjects { get; }
    /// <summary>Reads, and keeps as <see cref="ChosenProjects"/>, the projects chosen for a workspace the last time it was open.</summary>
    Task<IReadOnlyList<string>?> ReadProjectChoiceAsync(string workspacePath);
    string? TargetFramework { get; set; }
    string? LaunchProfile { get; set; }
    string Status { get; set; }
    bool IsInitialized { get; }
    bool IsDisposed { get; }
    bool IsPreviewOpen { get; }
    bool IsGitToolOpened { get; }
    /// <summary>The worker is reading the projects of a workspace that is open already. Shown as progress, and the Stop button ends it.</summary>
    bool IsLoadingLanguageServices { get; set; }
    string[] AllFiles { get; set; }
    CancellationToken Lifetime { get; }
    WorkspaceClient WorkspaceClient { get; }
    ObservableCollection<WorkspaceProject> Projects { get; }
    ObservableCollection<string> RecentWorkspaces { get; }
    ObservableCollection<string> Configurations { get; }
    ObservableCollection<string> TargetFrameworks { get; }
    ObservableCollection<string> LaunchProfiles { get; }
    BulkObservableCollection<NavigationResult> SearchResults { get; }
    string SearchResultsTitle { get; set; }
    ObservableCollection<EditorViewModel> Documents { get; }
    SolutionExplorerViewModel Explorer { get; }
    WpfExplorerViewModel WpfExplorer { get; }
    DebuggerViewModel Debugger { get; }
    TerminalViewModel Terminal { get; }
    StudioFeatures Features { get; }
    TaskListViewModel TaskList { get; }
    FileGroupsViewModel FileGroups { get; }
    RuntimeCheckViewModel Runtimes { get; }
    ProjectXamlAnalysisCoordinator XamlAnalysis { get; }
    IAsyncRelayCommand ReloadWorkspaceCommand { get; }
    Task<bool> CloseAllDocumentsForWorkspaceAsync();
    void ClearHistory();
    void AppendOutput(string line);
    void ShowWorkspaceStatus(WorkspaceSnapshot snapshot, bool refreshingModel);
    void RefreshEditorDiagnostics();
    Task RefreshWpfAsync();
    Task SaveSettingsAsync();
    void CheckRuntimes(string path);
    /// <summary>The worker has its model, or will not get one.</summary>
    /// <param name="refresh">The model may be behind the project files, so MSBuild has to read them again.</param>
    void LanguageLoadEnded(bool refresh);
    void ReportBackgroundFault(Exception fault);
}

/// <summary>
/// Owns the workspace <see cref="OperationGate"/> and orchestrates workspace Load, Close, and Reload
/// transitions so long-running shell operations cannot interleave with teardown or context changes.
/// Opening a workspace holds the gate only until its projects and files are shown. The language worker, which can need a minute
/// for a large solution it has not seen before, goes on after that as a <see cref="LanguageLoad"/>.
/// </summary>
internal sealed class WorkspaceLifecycleCoordinator
{
    private readonly IWorkspaceLifecycleHost _host;
    private readonly OperationGate _operations;
    private LanguageLoad? _languageLoad;
    private bool _reloading;

    public WorkspaceLifecycleCoordinator(IWorkspaceLifecycleHost host, Action<bool> busyChanged)
    {
        _host = host;
        _operations = new(busyChanged, host.Lifetime);
    }

    public bool IsBusy => _operations.IsBusy;
    /// <summary>The worker is getting a new model, so what the shell shows of the projects is about to be replaced.</summary>
    public bool IsLoading => _reloading || _languageLoad is not null;
    /// <summary>A workspace that is open already is waiting for its language services. Unlike a reload, this does not hold the gate.</summary>
    public bool HasLanguageLoad => _languageLoad is not null;
    public bool IsContextReloadPending { get; private set; }
    public bool IsUpdatingChoices { get; private set; }

    public OperationGate.Lease? TryEnter(CancellationToken token = default) => _operations.TryEnter(token);

    /// <summary>The Stop button: ends the operation holding the gate or, when there is none, the loading of language services.</summary>
    public void Cancel()
    {
        if (IsBusy) _operations.Cancel();
        else _languageLoad?.Cancel();
    }

    /// <summary>The window is closing: ends whatever runs, without a word about it.</summary>
    public void Stop()
    {
        _operations.Cancel();
        SupersedeLanguageLoad();
    }

    private void SupersedeLanguageLoad()
    {
        _languageLoad?.Supersede();
        _languageLoad = null;
        _host.IsLoadingLanguageServices = false;
    }

    /// <summary>Frees the gate, then runs the reload that was requested while it was held.</summary>
    public void EndOperation(OperationGate.Lease lease)
    {
        lease.Dispose();
        if (IsContextReloadPending) ReloadWhenFreeAsync().Forget(_host.ReportBackgroundFault);
    }

    /// <summary>Marks launch/configuration choice collections as updating inside a guaranteed try/finally scope.</summary>
    public ChoicesUpdateScope BeginUpdatingChoices()
    {
        IsUpdatingChoices = true;
        return new(this);
    }

    public void ScheduleContextReload()
    {
        if (!_host.IsInitialized || _host.Workspace == null || IsUpdatingChoices) return;
        ReloadWhenFreeAsync().Forget(_host.ReportBackgroundFault);
    }

    /// <summary>Reloads now, or when the operation holding the gate ends.</summary>
    public Task ReloadWhenFreeAsync()
    {
        if (_host.Workspace == null || _host.IsDisposed) return Task.CompletedTask;
        IsContextReloadPending = true;
        return ExecuteWhenAvailableAsync(_host.ReloadWorkspaceCommand);
    }

    /// <summary>For internal callers: ExecuteAsync skips CanExecute, and on a running cancellable command it cancels that execution.</summary>
    public static Task ExecuteWhenAvailableAsync(IAsyncRelayCommand command) =>
        command.CanExecute(null) ? command.ExecuteAsync(null) : Task.CompletedTask;

    /// <summary>Opens a workspace and waits until its language services are ready.</summary>
    public async Task LoadWorkspaceAsync(string path)
    {
        if (await OpenWorkspaceAsync(path) is { } load) await load.Completion;
    }

    /// <summary>
    /// Opens a workspace: its projects and files are shown, from the model saved last time or from the project files, and it can be
    /// worked with. The language services follow; the result tells when. Null when the workspace was not opened.
    /// </summary>
    public async Task<LanguageLoad?> OpenWorkspaceAsync(string path)
    {
        // The language worker starts in the solution's folder and resolves the path again there, so a relative command-line argument
        // would name a different file in the worker, and would be saved as a relative recent entry.
        path = Path.GetFullPath(path);
        if (IsBusy)
        {
            _host.Status = "Wait for the current workspace operation to finish";
            return null;
        }
        if (_host.IsPreviewOpen)
        {
            _host.Status = "Finish or cancel the change preview before switching workspaces";
            return null;
        }
        if (!await _host.Features.CodingAgents.ConfirmEndSessionsAsync(Path.GetDirectoryName(path))) return null;
        if (!await _host.CloseAllDocumentsForWorkspaceAsync()) return null;
        if (_host.Debugger.IsActive) await _host.Debugger.StopCommand.ExecuteAsync(null);
        if (_host.IsGitToolOpened) await _host.Features.Git.SetWorkspaceAsync(null);
        // The awaits above let another operation start.
        if (_operations.TryEnter() is not { } lease)
        {
            _host.Status = "Wait for the current workspace operation to finish";
            return null;
        }
        SupersedeLanguageLoad();
        var load = _languageLoad = new LanguageLoad(_host.Lifetime);
        var token = lease.Token;
        var shown = false;
        // Until the workspace is shown there is nothing to keep, so Stop ends the worker's load too.
        var together = token.Register(load.Cancel);
        try
        {
            var name = Path.GetFileName(path);
            _host.Status = "Loading " + name + "…";
            _host.ClearHistory();
            _host.Explorer.Clear();
            var directory = Path.GetDirectoryName(path)!;
            _host.Terminal.WorkingDirectory = directory;
            _host.TargetFramework = null;
            // The project model saved by the last session answers at once. When something it was made from has changed since, MSBuild refreshes it in the background afterwards.
            // A solution loads only the projects chosen for it last time, and what they reference: the rest is never evaluated.
            var request = new LoadWorkspaceRequest(path, _host.Configuration, UseCache: true, Projects: await _host.ReadProjectChoiceAsync(path));
            _host.IsLoadingLanguageServices = true;
            // The worker starts first, so that reading the outline overlaps its process start and SDK resolution.
            var loading = _host.WorkspaceClient.LoadAsync(request, load.Token);
            WorkspaceSnapshot outline;
            try
            {
                // A file that is no solution or project leaves it to the worker, which reads the same file, to say what is wrong with it.
                outline = await Task.Run(() => SolutionOutline.Read(request, out _, token), token) ?? await loading;
                token.ThrowIfCancellationRequested();
            }
            catch
            {
                // Its fault is the one reported, or follows from it.
                loading.Forget(_ => { });
                throw;
            }
            Show(outline, path);
            shown = true;
            _host.Status = "Loading language services for " + name + "…";
            load.Completion = FinishLoadAsync(load, loading, outline, path, _host.Status);
            // Independent of one another, so they run together instead of one after another.
            await Task.WhenAll(_host.Debugger.SetWorkspaceAsync(path), _host.TaskList.LoadUserTasksAsync(), _host.FileGroups.LoadAsync());
            await _host.SaveSettingsAsync();
            return load;
        }
        catch when (!shown)
        {
            // The previous workspace's tabs are closed and its worker is stopped by now, so it must not stay the target of Build, Run and the title.
            _host.Projects.Clear();
            _host.StartupProject = null;
            _host.Workspace = null;
            SupersedeLanguageLoad();
            load.Dispose();
            throw;
        }
        catch
        {
            load.Completion.Forget(_host.ReportBackgroundFault);
            throw;
        }
        finally
        {
            await together.DisposeAsync();
            lease.Dispose();
            if (IsContextReloadPending) ReloadWhenFreeAsync().Forget(_host.ReportBackgroundFault);
        }
    }

    private void Show(WorkspaceSnapshot outline, string path)
    {
        _host.AllFiles = FilesOf(outline).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _host.Workspace = outline;
        RefreshConfigurations();
        _host.Projects.Clear();
        foreach (var project in outline.Projects)
            _host.Projects.Add(project);
        // Opened again, the same project would not count as a change, and its frameworks and launch profiles would not be read.
        _host.StartupProject = null;
        _host.StartupProject = _host.Projects.FirstOrDefault(p => p.IsExecutable) ?? _host.Projects.FirstOrDefault();
        _host.Explorer.Rebuild(keepState: false);
        _host.RecentWorkspaces.Remove(path);
        _host.RecentWorkspaces.Insert(0, path);
        while (_host.RecentWorkspaces.Count > 10)
            _host.RecentWorkspaces.RemoveAt(10);
    }

    /// <summary>Waits for the worker's model and puts it in the place of the outline.</summary>
    private async Task FinishLoadAsync(LanguageLoad load, Task<WorkspaceSnapshot> loading, WorkspaceSnapshot outline, string path, string progress)
    {
        var refresh = false;
        try
        {
            var listing = ListFilesAsync(load, Path.GetDirectoryName(path)!);
            var git = _host.IsGitToolOpened ? _host.Features.Git.SetWorkspaceAsync(path) : Task.CompletedTask;
            var snapshot = await loading;
            await listing;
            if (load.IsSuperseded) return;
            // A project file written since the outline was read may have been read by MSBuild before that, and the new model starts with a clean slate.
            refresh = snapshot is { Cached: true, Verified: false } || _host.XamlAnalysis.ProjectReloadRequired;
            _host.Workspace = snapshot;
            await ApplyWorkspaceProjectsAsync(_host.StartupProject?.ProjectPath, sameTree: HaveSameTree(outline, snapshot));
            if (load.IsSuperseded) return;
            foreach (var issue in snapshot.Issues) _host.AppendOutput(issue.Severity + ": " + issue.Message);
            _host.IsLoadingLanguageServices = false;
            // Anything else the status says by now is newer.
            if (_host.Status == progress) _host.ShowWorkspaceStatus(snapshot, refreshingModel: refresh);
            await Task.WhenAll(_host.RefreshWpfAsync(), git);
            if (load.IsSuperseded) return;
            _host.TaskList.RefreshCommand.ExecuteAsync(null).Forget(_host.ReportBackgroundFault);
        }
        catch (Exception) when (load.IsSuperseded || _host.Lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (OperationCanceledException)
        {
            _host.Status = "Loading cancelled. Language services are off until you reload the workspace.";
            refresh = false;
        }
        finally
        {
            if (ReferenceEquals(_languageLoad, load))
            {
                _languageLoad = null;
                _host.IsLoadingLanguageServices = false;
                _host.XamlAnalysis.Request();
                _host.CheckRuntimes(path);
                _host.LanguageLoadEnded(refresh);
            }
            load.Dispose();
        }
    }

    /// <summary>Lists what is in the workspace's folder, for the searches by file name. The files of the projects are there already.</summary>
    private async Task ListFilesAsync(LanguageLoad load, string directory)
    {
        string[] files;
        try
        {
            files = await Task.Run(() => EnumerateSourceFiles(directory).ToArray(), _host.Lifetime);
        }
        catch (IOException exception)
        {
            files = [];
            _host.AppendOutput("File listing: " + exception.Message);
        }
        if (load.IsSuperseded) return;
        _host.AllFiles = files.Concat(_host.AllFiles).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // A solution without projects still has a folder to show.
        if (_host.Explorer.Nodes.Count == 0 && !_host.Explorer.IsFiltered) _host.Explorer.ShowFiles(directory, _host.AllFiles);
    }

    private static IEnumerable<string> FilesOf(WorkspaceSnapshot snapshot) => snapshot.Projects.SelectMany(project => project.Files).Where(file => !file.IsGenerated).Select(file => file.Path);

    /// <summary>Whether Solution Explorer would show the same for both, so that the tree on screen can stay as it is.</summary>
    private static bool HaveSameTree(WorkspaceSnapshot shown, WorkspaceSnapshot next) => ReferenceEquals(shown, next)
        || shown.Projects.Count == next.Projects.Count && shown.Projects.Zip(next.Projects).All(pair => pair.First.Name == pair.Second.Name
            && pair.First.ProjectPath == pair.Second.ProjectPath && pair.First.Files.SequenceEqual(pair.Second.Files)
            && (pair.First.Dependencies ?? []).SequenceEqual(pair.Second.Dependencies ?? []))
        && (shown.SolutionProjects ?? []).SequenceEqual(next.SolutionProjects ?? [])
        && (shown.SolutionFolders ?? NoFolders).SequenceEqual(next.SolutionFolders ?? NoFolders);

    private static readonly IReadOnlyDictionary<string, string> NoFolders = new Dictionary<string, string>();

    public async Task<bool> CloseWorkspaceAsync()
    {
        var onlyLooseFiles = _host.Workspace == null && _host.Explorer.Nodes.Count == 0;
        if (onlyLooseFiles && _host.Documents.Count == 0) { _host.Status = "No solution is open"; return true; }
        if (IsBusy) { _host.Status = "Wait for the current workspace operation to finish"; return false; }
        if (_host.IsPreviewOpen) { _host.Status = "Finish or cancel the change preview before closing the solution"; return false; }
        if (!await _host.Features.CodingAgents.ConfirmEndSessionsAsync(null)) return false;
        if (!await _host.CloseAllDocumentsForWorkspaceAsync()) return false;
        if (_host.Debugger.IsActive) await _host.Debugger.StopCommand.ExecuteAsync(null);
        if (_host.IsGitToolOpened) await _host.Features.Git.SetWorkspaceAsync(null);
        // The awaits above let another operation start.
        if (_operations.TryEnter() is not { } lease) { _host.Status = "Wait for the current workspace operation to finish"; return false; }
        try
        {
            SupersedeLanguageLoad();
            var name = _host.Workspace == null ? "" : Path.GetFileName(_host.Workspace.Path);
            _host.ClearHistory();
            _host.AllFiles = [];
            IsContextReloadPending = false;
            _host.Explorer.Clear(); _host.Projects.Clear(); _host.SearchResults.Clear(); _host.SearchResultsTitle = ""; _host.WpfExplorer.Items.Clear();
            using (BeginUpdatingChoices())
            {
                _host.TargetFrameworks.Clear(); _host.LaunchProfiles.Clear(); _host.TargetFramework = null; _host.LaunchProfile = null;
            }
            _host.StartupProject = null;
            _host.Workspace = null;
            await _host.Runtimes.CheckAsync(null, []);
            _host.RefreshEditorDiagnostics();
            await _host.TaskList.LoadUserTasksAsync(); await _host.FileGroups.LoadAsync(); await _host.TaskList.RefreshCommand.ExecuteAsync(null);
            try { await _host.WorkspaceClient.UnloadAsync(_host.Lifetime); } catch (Exception ex) { _host.AppendOutput("Language worker shutdown: " + ex.Message); }
            await _host.SaveSettingsAsync();
            _host.Status = onlyLooseFiles ? "Closed all tabs" : name.Length == 0 ? "Solution closed" : $"Closed {name}";
            return true;
        }
        finally { lease.Dispose(); }
    }

    public async Task ReloadWorkspaceAsync(CancellationToken cancel)
    {
        if (_host.Workspace == null) return;
        IsContextReloadPending = true;
        // The operation holding the gate reloads when it ends.
        if (_operations.TryEnter(cancel) is not { } lease) return;
        try { await ReloadProjectModelAsync(lease.Token); }
        finally { lease.Dispose(); }
    }

    /// <summary>The caller holds the gate. Only the load can be cancelled: the steps after it are short and leave the editors consistent with the new model.</summary>
    private async Task ReloadProjectModelAsync(CancellationToken token)
    {
        // This reads the projects again anyway.
        SupersedeLanguageLoad();
        _reloading = true;
        try
        {
            do
            {
                IsContextReloadPending = false;
                var requestedConfiguration = _host.Configuration;
                var requestedFramework = _host.TargetFramework;
                _host.Status = "Updating project context…";
                var startupPath = _host.StartupProject?.ProjectPath;
                _host.Workspace = await _host.WorkspaceClient.LoadAsync(
                    new(_host.Workspace!.Path, requestedConfiguration,
                        Path.GetExtension(_host.Workspace.Path).Equals(".csproj", StringComparison.OrdinalIgnoreCase) ? requestedFramework : null, Projects: _host.ChosenProjects),
                    token);
                await ApplyWorkspaceProjectsAsync(startupPath);
                foreach (var doc in _host.Documents) await doc.SyncAsync(_host.Lifetime);
                await _host.RefreshWpfAsync();
                _host.Status = LoadedProjects.Unloaded(_host.Workspace!).Count > 0 ? "Workspace refreshed · " + LoadedProjects.Summary(_host.Workspace!) : "Workspace refreshed";
                if (requestedConfiguration != _host.Configuration || requestedFramework != _host.TargetFramework) IsContextReloadPending = true;
            } while (IsContextReloadPending && !token.IsCancellationRequested);
        }
        // A load stops the old worker before starting the new one, so nothing keeps serving the previous model.
        catch (OperationCanceledException) when (!_host.Lifetime.IsCancellationRequested) { _host.Status = "Reload cancelled. Language services are off until you reload the workspace."; }
        finally { _reloading = false; _host.XamlAnalysis.Request(); }
    }

    /// <param name="startupPath">The project to keep as the startup project, if it is still there.</param>
    /// <param name="sameTree">The tree on screen shows these projects already.</param>
    public async Task ApplyWorkspaceProjectsAsync(string? startupPath, bool sameTree = false)
    {
        if (_host.Workspace is not { } workspace) return;
        RefreshConfigurations();
        _host.Projects.Clear(); foreach (var project in _host.Workspace.Projects) _host.Projects.Add(project);
        _host.StartupProject = _host.Projects.FirstOrDefault(p => p.ProjectPath == startupPath) ?? _host.Projects.FirstOrDefault(p => p.IsExecutable) ?? _host.Projects.FirstOrDefault();
        if (!sameTree) _host.Explorer.Rebuild(keepState: true);
        var files = _host.AllFiles;
        // Thousands of files are looked up on disk, which the window must not wait for.
        var there = await Task.Run(() => files.Concat(FilesOf(workspace)).Distinct(StringComparer.OrdinalIgnoreCase).AsParallel().AsOrdered().Where(File.Exists).ToArray());
        if (ReferenceEquals(_host.Workspace, workspace) && ReferenceEquals(_host.AllFiles, files)) _host.AllFiles = there;
    }

    public void RefreshConfigurations()
    {
        var current = _host.Configuration;
        var configurations = (_host.Workspace?.Configurations ?? ["Debug", "Release"]).Append(current).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        using (BeginUpdatingChoices())
        {
            _host.Configurations.Clear(); foreach (var configuration in configurations) _host.Configurations.Add(configuration);
            _host.Configuration = current;
        }
    }

    public static IEnumerable<string> EnumerateSourceFiles(string root)
    {
        var pending = new Stack<string>(); pending.Push(root);
        while (pending.TryPop(out var directory))
        {
            string[] files; string[] directories;
            try { files = Directory.GetFiles(directory); directories = Directory.GetDirectories(directory); } catch (UnauthorizedAccessException) { continue; }
            foreach (var file in files) yield return file;
            foreach (var child in directories)
                if (Path.GetFileName(child) is not ("bin" or "obj" or ".git" or ".vs" or "node_modules" or "artifacts") && (File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) pending.Push(child);
        }
    }

    internal readonly struct ChoicesUpdateScope(WorkspaceLifecycleCoordinator owner) : IDisposable
    {
        public void Dispose() => owner.IsUpdatingChoices = false;
    }
}
