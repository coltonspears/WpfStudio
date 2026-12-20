using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfStudio.Contracts;
using WpfStudio.Core.ChoiceInputs;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Packages;

namespace WpfStudio.App.Features.Packages;

public partial class PackagesViewModel : ObservableObject, IDisposable
{
    private const string DefaultOutput = "Package changes and restore output appear here.";
    private readonly INuGetPackageService _service;
    private readonly IUserDialogService _dialogs;
    private readonly Func<Task<bool>> _saveBeforeChange;
    private readonly Func<Task> _workspaceChanged;
    private readonly ILogger<PackagesViewModel> _logger;
    private readonly TimeProvider _time;
    private readonly IMessenger _messenger;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly StringBuilder _outputBuffer = new(DefaultOutput);
    private CancellationTokenSource? _operation;
    private bool _active;
    private bool _settingWorkspace;
    private bool _applyingInventory;
    private bool _refreshAfterOperation;
    private bool _disposed;
    private int _outputEpoch;
    private readonly Lock _outputGate = new();
    private string? _workspacePath;

    /// <param name="reviewChanges">Shows a solution edit in the change review; true when the user applies it.</param>
    /// <param name="desktop">Opens advisory links in the browser.</param>
    public PackagesViewModel(
        INuGetPackageService service,
        IUserDialogService dialogs,
        Func<Task<bool>> saveBeforeChange,
        Func<Task> workspaceChanged,
        Func<string, IReadOnlyList<FileChange>, string, Task<bool>>? reviewChanges = null,
        IDesktopService? desktop = null,
        ILogger<PackagesViewModel>? logger = null,
        TimeProvider? time = null,
        IMessenger? messenger = null)
    {
        _service = service;
        _dialogs = dialogs;
        _saveBeforeChange = saveBeforeChange;
        _workspaceChanged = workspaceChanged;
        _reviewChanges = reviewChanges;
        _desktop = desktop;
        _logger = logger ?? NullLogger<PackagesViewModel>.Instance;
        _time = time ?? TimeProvider.System;
        _messenger = messenger ?? new WeakReferenceMessenger();
        InitializeSolutionTools();
        InitializeFeeds();
        Versions.CollectionChanged += VersionsChanged;
    }

    internal IMessenger Messenger => _messenger;

    public ObservableCollection<WorkspaceProject> Projects { get; } = [];
    public ObservableCollection<PackageSource> Sources { get; } = [];
    public ObservableCollection<InstalledPackage> Installed { get; } = [];
    public ObservableCollection<PackageSearchItem> SearchResults { get; } = [];
    public ObservableCollection<string> Versions { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(SearchCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadVersionsCommand))]
    [NotifyCanExecuteChangedFor(nameof(InspectInstalledCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemovePackageCommand))]
    [NotifyPropertyChangedFor(nameof(HasProject))]
    [NotifyPropertyChangedFor(nameof(IsSolutionScope))]
    public partial WorkspaceProject? SelectedProject { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadVersionsCommand))]
    public partial PackageSource? SelectedSource { get; set; }

    [ObservableProperty]
    public partial InstalledPackage? SelectedInstalled { get; set; }

    [ObservableProperty]
    public partial PackageSearchItem? SelectedSearchResult { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial bool IncludePrerelease { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadVersionsCommand))]
    [NotifyPropertyChangedFor(nameof(InstallLabel))]
    [NotifyPropertyChangedFor(nameof(InstalledVersionLabel))]
    [NotifyPropertyChangedFor(nameof(PackageIdProblem))]
    public partial string PackageId { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyPropertyChangedFor(nameof(VersionProblem))]
    public partial string SelectedVersion { get; set; } = "";

    /// <summary>Why <c>dotnet add package</c> would refuse the typed ID, said beside it while it is typed; null when it would not.</summary>
    public string? PackageIdProblem => ChoiceInputPackages.IdProblem(PackageId);

    /// <summary>Why the typed version cannot be installed from here (a range, a float, not a version); null when it can.</summary>
    public string? VersionProblem => ChoiceInputPackages.VersionProblem(SelectedVersion);

    /// <summary>A warning for an exact version the loaded list does not hold. It does not stop Install: another source may have it.</summary>
    [ObservableProperty]
    public partial string? VersionNote { get; private set; }

    [ObservableProperty]
    public partial string Description { get; set; } = "Choose an installed package or search a feed. You can also enter an exact package ID and version.";

    [ObservableProperty]
    public partial string Authors { get; set; } = "";

    [ObservableProperty]
    public partial string DownloadLabel { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "Open a solution or project to manage packages.";

    [ObservableProperty]
    public partial string Warning { get; set; } = "";

    [ObservableProperty]
    public partial string ConfigurationSummary { get; set; } = "";

    [ObservableProperty]
    public partial string CentralVersionNotice { get; set; } = "";

    [ObservableProperty]
    public partial string Output { get; set; } = DefaultOutput;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(SearchCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadVersionsCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyCanExecuteChangedFor(nameof(InspectInstalledCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemovePackageCommand))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;
    public bool HasProject => SelectedProject is not null && !IsSolutionScope;
    public string InstallLabel => Installed.Any(x => !x.IsTransitive && x.Id.Equals(PackageId.Trim(), StringComparison.OrdinalIgnoreCase)) ? "Update version" : "Install package";
    public string InstalledVersionLabel => string.Join("; ", Installed.Where(x => x.Id.Equals(PackageId.Trim(), StringComparison.OrdinalIgnoreCase)).Select(x => $"{(x.IsTransitive ? "Transitive" : "Installed")}: {x.ResolvedVersion} ({x.Frameworks})"));

    public void SetWorkspace(WorkspaceSnapshot? workspace)
    {
        var changed = !string.Equals(_workspacePath, workspace?.Path, StringComparison.OrdinalIgnoreCase);
        var selected = SelectedProject?.ProjectPath;
        if (changed) _operation?.Cancel();
        _workspacePath = workspace?.Path;
        _settingWorkspace = true;
        try
        {
            Projects.Clear();
            var projects = (workspace?.Projects ?? []).Where(project => Path.GetExtension(project.ProjectPath).Equals(".csproj", StringComparison.OrdinalIgnoreCase)).ToArray();
            // The scope dropdown starts with the whole solution; a project stays the default, as before.
            if (workspace is not null && IsSolutionFile(workspace.Path) && projects.Length > 0) Projects.Add(SolutionScope(workspace.Path, projects.Length));
            foreach (var project in projects) Projects.Add(project);
            SelectedProject = Projects.FirstOrDefault(x => x.ProjectPath.Equals(selected, StringComparison.OrdinalIgnoreCase)) ?? Projects.FirstOrDefault(x => x.Id != SolutionScopeId);
            if (changed)
            {
                Installed.Clear();
                SearchResults.Clear();
                Versions.Clear();
                Sources.Clear();
                SelectedSource = null;
                PackageId = "";
                SelectedVersion = "";
                ResetSolutionTools();
                ResetSearch();
                _mapping = PackageFeedMapping.None;
                MappingNote = null;
            }
        }
        finally
        {
            _settingWorkspace = false;
        }
        if (changed || !string.Equals(selected, SelectedProject?.ProjectPath, StringComparison.OrdinalIgnoreCase)) Feeds.Invalidate();
        var targetChanged = !string.Equals(selected, SelectedProject?.ProjectPath, StringComparison.OrdinalIgnoreCase);
        if (IsBusy && (changed || targetChanged))
        {
            _operation?.Cancel();
            _refreshAfterOperation = _active;
        }
        if (SelectedProject is null) Status = "Open a solution or C# project to manage packages.";
        else if (IsSolutionScope) Status = SolutionScopeStatus;
        else if (_active && !IsBusy) RefreshCommand.Execute(null);
        else if (!_active) Status = "Select a project, then refresh to load its package references.";
        ScheduleCheckOnOpen(workspace);
    }

    private const string SolutionScopeStatus = "Check updates, vulnerabilities or versions for the whole solution. Choose a project to see or change its own packages.";

    public async Task ActivateAsync()
    {
        if (_active) return;
        _active = true;
        await EnsureSettingsAsync();
        if (CanRefresh()) await RefreshCommand.ExecuteAsync(null);
        else if (IsBusy) _refreshAfterOperation = true;
    }

    partial void OnSelectedProjectChanged(WorkspaceProject? value)
    {
        NotifySolutionCommands();
        if (_settingWorkspace) return;
        _operation?.Cancel();
        if (IsBusy) _refreshAfterOperation = _active;
        Installed.Clear();
        SearchResults.Clear();
        Versions.Clear();
        PackageId = "";
        SelectedVersion = "";
        SelectedInstalled = null;
        SelectedSearchResult = null;
        Warning = "";
        ResetSearch();
        Feeds.Invalidate();
        ForgetChecksExcept(value?.ProjectPath);
        if (value?.Id == SolutionScopeId) Status = SolutionScopeStatus;
        else if (value is not null && _active && !IsBusy) RefreshCommand.Execute(null);
    }

    partial void OnSelectedSourceChanged(PackageSource? value)
    {
        if (!_applyingInventory) _operation?.Cancel();
        SearchResults.Clear();
        Versions.Clear();
        ResetSearch();
        RememberSource(value);
    }

    partial void OnSelectedInstalledChanged(InstalledPackage? value) => ShowInstalled(value);

    private void ShowInstalled(InstalledPackage? value)
    {
        if (value is null) return;
        PackageId = value.Id;
        SelectedVersion = value.ResolvedVersion == "Not evaluated" ? value.RequestedVersion : value.ResolvedVersion;
        Versions.Clear();
        Description = value.IsTransitive
            ? $"Transitive package for {value.Frameworks}{(value.BroughtInBy is { Length: > 0 } by ? $", brought in by {by}" : "")}. Install it to reference it directly at a version you choose."
            : $"Direct package reference for {value.Frameworks}. Requested version: {value.RequestedVersion}. Load versions to choose an update."
            + (value.Deprecation is { } deprecation ? " " + deprecation + "." : "");
        Authors = "";
        DownloadLabel = "";
    }

    partial void OnSelectedSearchResultChanged(PackageSearchItem? value)
    {
        if (value is null)
        {
            return;
        }
        PackageId = value.Id;
        Description = value.Description;
        Authors = value.Authors;
        DownloadLabel = value.DownloadLabel;
        Versions.Clear();
        foreach (var version in value.Versions)
        {
            Versions.Add(version);
        }
        SelectedVersion = value.Version;
    }

    private bool CanRefresh() => !_disposed && !IsBusy && SelectedProject is not null && !IsSolutionScope;
    private bool CanSearch() => CanRefresh() && SelectedSource is not null;
    private bool CanInstall() => CanRefresh() && !string.IsNullOrWhiteSpace(PackageId) && !string.IsNullOrWhiteSpace(SelectedVersion) && PackageIdProblem is null && VersionProblem is null;

    partial void OnSelectedVersionChanged(string value) => VersionNote = ChoiceInputPackages.UnlistedNote(value, Versions);

    /// <summary>
    /// The note depends on whether the list is empty and holds the version, so it is read again only when that can change: the
    /// list cleared, its first version added, or the chosen version added. Lists of hundreds are filled one version at a time.
    /// </summary>
    private void VersionsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        var version = SelectedVersion.Trim();
        if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add || Versions.Count == 1
            || e.NewItems?.OfType<string>().Any(added => PackageVersions.AreEqual(added, version)) == true)
            VersionNote = ChoiceInputPackages.UnlistedNote(version, Versions);
    }

    private bool CanRemove() => CanRefresh() && Installed.Any(x => !x.IsTransitive && x.Id.Equals(PackageId.Trim(), StringComparison.OrdinalIgnoreCase));
    private bool CanLoadVersions() => CanSearch() && !string.IsNullOrWhiteSpace(PackageId);
    private bool CanCancel() => IsBusy;
    private bool CanInspectInstalled(InstalledPackage? package) => CanRefresh() && package is not null && Installed.Contains(package);
    private bool CanRemovePackage(InstalledPackage? package) => CanInspectInstalled(package) && !package!.IsTransitive;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync() => await RunAsync("Reading package references…", async token =>
    {
        await ReadInventoryAsync(SelectedProject!.ProjectPath, token);
        var direct = Installed.Count(x => !x.IsTransitive);
        var transitive = Installed.Count - direct;
        Status = direct == 0 && transitive == 0 ? "No direct package references. Search a feed to add the first package."
            : $"{direct} direct package reference{(direct == 1 ? "" : "s")}{(transitive > 0 ? $" and {transitive} transitive package{(transitive == 1 ? "" : "s")}" : "")}."
            + (Installed.Count(x => x.Deprecation is not null) is var deprecated and > 0 ? $" {deprecated} deprecated." : "");
    });

    /// <summary>Searches the chosen source, or every source; see PackagesViewModel.Feeds.cs. A new search replaces a running one.</summary>
    [RelayCommand(CanExecute = nameof(CanSearch), AllowConcurrentExecutions = true)]
    private Task SearchAsync() => SearchFeedsAsync();

    [RelayCommand(CanExecute = nameof(CanLoadVersions))]
    private async Task LoadVersionsAsync() => await RunAsync("Loading available versions…", async token =>
    {
        var versions = await LoadFeedVersionsAsync(SelectedSource!, PackageId.Trim(), IncludePrerelease, token);
        token.ThrowIfCancellationRequested();
        Versions.Clear();
        foreach (var version in versions)
        {
            Versions.Add(version);
        }
        if (versions.Count > 0) SelectedVersion = versions[0];
        Status = versions.Count == 0 ? "No matching versions. Enable prerelease or select another source." : $"{versions.Count} versions available. Review the chosen version before updating.";
    });

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private Task InstallAsync() => ChangeAsync(false);

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync() => ChangeAsync(true);

    [RelayCommand(CanExecute = nameof(CanInspectInstalled))]
    private void InspectInstalled(InstalledPackage? package)
    {
        SelectedInstalled = package;
        ShowInstalled(package);
    }

    [RelayCommand(CanExecute = nameof(CanRemovePackage))]
    private async Task RemovePackageAsync(InstalledPackage? package)
    {
        if (package is null)
        {
            return;
        }
        SelectedInstalled = package;
        ShowInstalled(package);
        await ChangeAsync(true);
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _operation?.Cancel();

    private async Task ChangeAsync(bool remove)
    {
        var project = SelectedProject!;
        var id = PackageId.Trim();
        var version = SelectedVersion.Trim();
        await RunAsync(remove ? $"Removing {id}…" : $"Installing {id} {version}…", async token =>
        {
            // Validate before saving files or displaying confirmation.
            NuGetPackageService.CreateChangeArguments(project.ProjectPath, id, version, remove);
            if (remove && !await _dialogs.ConfirmAsync("Remove package", $"Remove the {id} reference from {project.Name}? The project will be restored afterward. Shared central versions are left in place."))
            {
                Status = "Package removal cancelled.";
                return;
            }
            token.ThrowIfCancellationRequested();
            if (!await _saveBeforeChange())
            {
                Status = "Package change cancelled because modified documents could not be saved.";
                return;
            }
            token.ThrowIfCancellationRequested();
            SetOutput("");
            var output = NewOutput();
            try
            {
                var result = await _service.ChangeAsync(project.ProjectPath, id, version, remove, output, token);
                if (string.IsNullOrWhiteSpace(Output)) SetOutput(result.Display);
                Status = result.ExitCode == 0 ? $"{id} {(remove ? "removed" : "installed at " + version)}. Restore completed." : $"Package command exited with code {result.ExitCode}. Review output; project files may have changed before restore failed.";
                await ReadInventoryAsync(project.ProjectPath, token);
                if (result.ExitCode == 0 && remove && Installed.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
                    Status = $"{id} is still referenced after the command. It may be declared in an imported props/targets file; review the package output and declaration.";
            }
            finally
            {
                // The CLI can modify project/central files before a restore failure or cancellation.
                // Always invalidate the language workspace after an attempted mutation.
                if (!_disposed)
                {
                    try
                    {
                        await _workspaceChanged();
                    }
                    catch (Exception ex)
                    {
                        AppendOutput("Workspace refresh failed: " + ex.Message);
                        Warning = "Package files may have changed. Reopen the workspace if language services are stale.";
                    }
                }
            }
        });
    }

    private async Task ReadInventoryAsync(string projectPath, CancellationToken token)
    {
        var inventory = await _service.ReadProjectAsync(projectPath, token);
        token.ThrowIfCancellationRequested();
        var source = SelectedSource?.Address;
        Installed.Clear();
        foreach (var item in inventory.Packages)
        {
            Installed.Add(item);
        }
        var project = SelectedProject;
        FillSources(inventory.Sources, source);
        await LoadMappingAsync(projectPath, token);
        Warning = inventory.Warning ?? (Sources.Count == 0 ? "No enabled package sources. Configure NuGet.Config, then refresh. CLI changes use the project's configured sources." : "");
        ConfigurationSummary = inventory.ConfigurationFiles.Count == 0 ? "NuGet sources resolved by the selected SDK." : "Configuration: " + string.Join(" • ", inventory.ConfigurationFiles);
        CentralVersionNotice = inventory.CentralVersionsFile is null ? "" : "Central versions: " + inventory.CentralVersionsFile + ". Updating a shared version can affect other projects.";
        if (project is not null && project.ProjectPath.Equals(projectPath, StringComparison.OrdinalIgnoreCase))
        {
            await AddInstalledExtrasAsync(project, token);
        }
        OnPropertyChanged(nameof(InstallLabel));
        OnPropertyChanged(nameof(InstalledVersionLabel));
        RemoveCommand.NotifyCanExecuteChanged();
    }

    private async Task RunAsync(string status, Func<CancellationToken, Task> action)
    {
        if (IsBusy || _disposed)
        {
            return;
        }
        using var operation = new CancellationTokenSource();
        _operation = operation;
        IsBusy = true;
        Status = status;
        try
        {
            await action(operation.Token);
        }
        catch (OperationCanceledException)
        {
            Status = "Package operation cancelled. Any project changes already made by the CLI are kept; review output before retrying.";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            AppendOutput(ex.Message);
        }
        finally
        {
            _operation = null;
            IsBusy = false;
            if (_refreshAfterOperation && CanRefresh())
            {
                _refreshAfterOperation = false;
                await RefreshAsync();
            }
        }
    }

    private void SetOutput(string text)
    {
        lock (_outputGate)
        {
            _outputBuffer.Clear();
            _outputBuffer.Append(text);
            Output = text;
        }
    }

    private void AppendOutput(string line)
    {
        const int limit = 128 * 1024;
        const string trimBanner = "[Earlier output trimmed]\n";
        // A Progress posts each line to the context it was made on. Made where there is no single-threaded one (a test, a
        // worker thread), two lines can arrive at once, and a plain "+=" would keep only one of them.
        lock (_outputGate)
        {
            _outputBuffer.Append(line).Append(Environment.NewLine);
            if (_outputBuffer.Length > limit)
            {
                var tail = _outputBuffer.ToString(_outputBuffer.Length - limit, limit);
                _outputBuffer.Clear();
                _outputBuffer.Append(trimBanner).Append(tail);
            }
            Output = _outputBuffer.ToString();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _lifetime.Cancel();
        _operation?.Cancel();
        _versionLoads.Cancel();
        _search?.Cancel();
        Versions.CollectionChanged -= VersionsChanged;
        DisposeSolutionTools();
    }
}
