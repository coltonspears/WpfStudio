using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Projects.UserSecrets;

namespace WpfStudio.App.Features.UserSecrets;

/// <summary>
/// The user secrets overlay: a project's secrets.json as a table of keys with masked values, the project's appsettings keys
/// that a secret overrides or that look like secrets kept in the repository, and the commands that enable user secrets for a
/// project and move a value out of appsettings. Secret values stay in this view model and in secrets.json: every status,
/// error and review this class produces names keys and files only, and the values are dropped when the overlay closes.
/// </summary>
public sealed partial class UserSecretsViewModel : ObservableObject
{
    private readonly IUserSecretsHost _host;
    private readonly IClipboardService _clipboard;
    private readonly Func<UserSecretsStore> _createStore;
    private UserSecretsStore? _storeInstance;
    /// <summary>Every secret of the table in file order, new ones last; <see cref="Rows"/> shows them filtered and sorted.</summary>
    private readonly List<UserSecretsRowViewModel> _rows = [];
    /// <summary>Deleted secrets, most recent last, so Undo can bring them back until the overlay closes.</summary>
    private readonly List<(string Key, string Value)> _deleted = [];
    private UserSecretsSnapshot? _snapshot;
    private UserSecretsConfiguration _configuration = UserSecretsConfiguration.Empty;
    private CancellationTokenSource? _loadCancel;
    private int _loadGeneration;
    private bool _switching;
    /// <summary>Raised by <see cref="Clear"/>: a write that finishes after the state it started from was cleared (another project, a closed workspace) leaves the new state alone.</summary>
    private int _stateGeneration;

    /// <param name="createStore">The store of secrets.json files, created when the overlay first reads one: finding the profile folder is not startup work.</param>
    public UserSecretsViewModel(IUserSecretsHost host, IClipboardService clipboard, Func<UserSecretsStore> createStore)
    {
        _host = host;
        _clipboard = clipboard;
        _createStore = createStore;
    }

    public UserSecretsViewModel(IUserSecretsHost host, IClipboardService clipboard, UserSecretsStore store) : this(host, clipboard, () => store) { }

    private UserSecretsStore Store => _storeInstance ??= _createStore();

    public ObservableCollection<WorkspaceProject> Projects { get; } = [];
    /// <summary>The secrets the filter lets through, sorted by key.</summary>
    public ObservableCollection<UserSecretsRowViewModel> Rows { get; } = [];
    /// <summary>appsettings keys that a secret overrides.</summary>
    public ObservableCollection<UserSecretsConfigRowViewModel> Overridden { get; } = [];
    /// <summary>appsettings keys whose values look like secrets kept in the repository.</summary>
    public ObservableCollection<UserSecretsConfigRowViewModel> Flagged { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial WorkspaceProject? SelectedProject { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoaded), nameof(NeedsId), nameof(ShowsTable), nameof(IsMalformed))]
    public partial bool IsLoading { get; private set; }

    /// <summary>Why the project could not be read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoaded), nameof(NeedsId), nameof(ShowsTable), nameof(IsMalformed))]
    public partial string LoadError { get; private set; } = "";

    /// <summary>The project's UserSecretsId; empty when it has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsId), nameof(ShowsTable), nameof(IsMalformed))]
    public partial string Id { get; private set; } = "";

    /// <summary>Where the id comes from, when that matters, or why it cannot name a folder.</summary>
    [ObservableProperty]
    public partial string IdNote { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTable), nameof(IsMalformed))]
    public partial string IdProblem { get; private set; } = "";

    [ObservableProperty]
    public partial string PackageNote { get; private set; } = "";

    [ObservableProperty]
    public partial bool PackageMissing { get; private set; }

    [ObservableProperty]
    public partial string SecretsPath { get; private set; } = "";

    /// <summary>Why secrets.json cannot be read as a table; the file is then never rewritten.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMalformed), nameof(ShowsTable))]
    public partial string FileProblem { get; private set; } = "";

    [ObservableProperty]
    public partial string FileNote { get; private set; } = "";

    [ObservableProperty]
    public partial string ConfigurationNote { get; private set; } = "";

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    partial void OnFilterChanged(string value) => ShowRows();

    [ObservableProperty]
    public partial bool ShowAll { get; set; }

    partial void OnShowAllChanged(bool value)
    {
        foreach (var row in _rows) row.ShowAll = value;
        foreach (var row in Overridden.Concat(Flagged)) row.ShowAll = value;
    }

    [ObservableProperty]
    public partial string NewKey { get; set; } = "";

    partial void OnNewKeyChanged(string value) => AddError = "";

    [ObservableProperty]
    public partial string NewValue { get; set; } = "";

    [ObservableProperty]
    public partial string AddError { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<string> KeyChoices { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool HasChanges { get; private set; }

    /// <summary>
    /// A write is running (Save, Overwrite, Reload, Enable, Move, Open file): the table, its commands and the project list are
    /// locked until it finishes, so nothing typed meanwhile can be lost when the table is rebuilt from what was written.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(OverwriteCommand), nameof(AddCommand), nameof(DeleteCommand), nameof(UndoDeleteCommand),
        nameof(ReloadCommand), nameof(EnableCommand), nameof(OpenFileCommand), nameof(MoveToSecretsCommand), nameof(CloseOverlayCommand))]
    public partial bool IsBusy { get; private set; }

    partial void OnIsBusyChanged(bool value)
    {
        foreach (var row in _rows) row.IsLocked = value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UndoDeleteLabel))]
    [NotifyCanExecuteChangedFor(nameof(UndoDeleteCommand))]
    public partial int DeletedCount { get; private set; }

    /// <summary>secrets.json changed on disk after it was read: Save waits for Reload or Overwrite.</summary>
    [ObservableProperty]
    public partial bool ChangedOnDisk { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    public bool IsLoaded => !IsLoading && LoadError.Length == 0 && SelectedProject is not null;
    public bool NeedsId => IsLoaded && Id.Length == 0;
    public bool ShowsTable => IsLoaded && Id.Length > 0 && IdProblem.Length == 0 && FileProblem.Length == 0;
    public bool IsMalformed => IsLoaded && Id.Length > 0 && IdProblem.Length == 0 && FileProblem.Length > 0;
    public bool IsEmpty => ShowsTable && Rows.Count == 0;
    public string EmptyText => _rows.Count == 0 ? "No secrets yet. Add one below, or move a value out of appsettings.json." : "No secret matches the filter.";
    public string UndoDeleteLabel => DeletedCount > 0 && _deleted.Count > 0 ? $"Undo delete of {_deleted[^1].Key}" : "Undo delete";
    public string Title => SelectedProject is { } project ? $"User secrets of {project.Name}" : "User secrets";

    // ------------------------------------------------------------------ Opening and loading

    /// <summary>Opens the overlay on a project, or on the first SDK-style project when the path is null or not one of them.</summary>
    public async Task OpenAsync(string? projectPath)
    {
        var projects = _host.WorkspaceProjects.Where(project => project.IsSdkStyle).ToList();
        if (projects.Count == 0)
        {
            _host.ReportStatus(_host.WorkspaceProjects.Count == 0 ? "Open a solution or project first" : "User secrets need an SDK-style project; this workspace has none");
            return;
        }
        var target = projects.FirstOrDefault(project => projectPath != null && project.ProjectPath.Equals(projectPath, StringComparison.OrdinalIgnoreCase)) ?? projects[0];
        if (IsBusy)
        {
            Status = "Wait for the current write to finish.";
            return;
        }
        if (IsOpen && HasChanges && SelectedProject is { } shown && shown.ProjectPath != target.ProjectPath)
        {
            Status = $"Save or undo the changes to {shown.Name}'s secrets first, or choose {target.Name} in the project list.";
            return;
        }
        // Undo of a delete belongs to the project it was made in.
        if (SelectedProject?.ProjectPath != target.ProjectPath)
        {
            _deleted.Clear();
            DeletedCount = 0;
        }
        Projects.Clear();
        foreach (var project in projects) Projects.Add(project);
        IsOpen = true;
        _switching = true;
        SelectedProject = Projects.First(project => project.ProjectPath == target.ProjectPath);
        _switching = false;
        if (!HasChanges) await LoadAsync();
    }

    /// <summary>Closes the overlay when the workspace it shows goes away; nothing can be saved for it any more.</summary>
    public void WorkspaceClosed()
    {
        _loadCancel?.Cancel();
        IsOpen = false;
        Projects.Clear();
        Clear();
        _switching = true;
        SelectedProject = null;
        _switching = false;
    }

    partial void OnSelectedProjectChanged(WorkspaceProject? oldValue, WorkspaceProject? newValue)
    {
        OnPropertyChanged(nameof(Title));
        if (_switching || newValue is null) return;
        if (IsBusy)
        {
            // The list is disabled while a write runs; should a choice arrive anyway, the write's project stays shown.
            _switching = true;
            SelectedProject = oldValue;
            _switching = false;
            Status = "Wait for the current write to finish before choosing another project.";
            return;
        }
        _host.GuardAsync(() => SwitchProjectAsync(oldValue)).Forget();
    }

    private async Task SwitchProjectAsync(WorkspaceProject? previous)
    {
        if (HasChanges && previous is not null && !await _host.Dialogs.ConfirmAsync("Discard changes", $"Discard the changes to {previous.Name}'s user secrets?"))
        {
            _switching = true;
            SelectedProject = previous;
            _switching = false;
            return;
        }
        _deleted.Clear();
        DeletedCount = 0;
        await LoadAsync();
    }

    /// <summary>Forgets everything shown, values included.</summary>
    private void Clear()
    {
        _stateGeneration++;
        _rows.Clear();
        Rows.Clear();
        Overridden.Clear();
        Flagged.Clear();
        _deleted.Clear();
        DeletedCount = 0;
        _snapshot = null;
        _configuration = UserSecretsConfiguration.Empty;
        Id = "";
        IdNote = "";
        IdProblem = "";
        PackageNote = "";
        PackageMissing = false;
        SecretsPath = "";
        FileProblem = "";
        FileNote = "";
        ConfigurationNote = "";
        LoadError = "";
        Filter = "";
        ShowAll = false;
        NewKey = "";
        NewValue = "";
        AddError = "";
        KeyChoices = [];
        ChangedOnDisk = false;
        HasChanges = false;
        NotifyTable();
    }

    /// <summary>Reads the project file, its appsettings files and its secrets.json. A load started later wins over one still running.</summary>
    private async Task LoadAsync()
    {
        _loadCancel?.Cancel();
        var cancel = _loadCancel = new CancellationTokenSource();
        var generation = ++_loadGeneration;
        var deleted = _deleted.ToList();
        Clear();
        // Undo of a delete survives a reload, as a secret to add again.
        _deleted.AddRange(deleted);
        DeletedCount = _deleted.Count;
        if (SelectedProject is not { } project) return;
        IsLoading = true;
        Status = "";
        try
        {
            var path = project.ProjectPath;
            var directory = Path.GetDirectoryName(path)!;
            var (text, _, exists) = await VerifiedFileWriter.ReadAsync(path, cancel.Token);
            if (!exists) throw new FileNotFoundException($"{Path.GetFileName(path)} is no longer on disk.");
            var inherited = await Task.Run(() => InheritedProperties.Find(directory), cancel.Token);
            var document = ProjectPropertyDocument.Parse(text, inherited);
            var assets = await ReadAssetsAsync(project.ProjectAssetsPath, cancel.Token);
            var info = UserSecretsProjectFile.Read(document, assets);
            var configuration = await Task.Run(() => UserSecretsAppSettings.Read(directory, cancel.Token), cancel.Token);
            UserSecretsSnapshot? snapshot = null;
            var idProblem = info.Id is { } id ? UserSecretsLocation.CheckId(id) : null;
            if (info.Id is { } valid && idProblem is null) snapshot = await Store.ReadAsync(valid, cancel.Token);
            if (generation != _loadGeneration) return;

            Id = info.Id ?? "";
            IdNote = info.Source switch
            {
                PropertySource.Inherited => "Set in Directory.Build.props, so other projects may share these secrets.",
                PropertySource.Conditioned => "Set under a condition in the project file.",
                _ => "",
            };
            IdProblem = idProblem is null ? "" : idProblem + " Correct the UserSecretsId in the project file.";
            PackageNote = info.PackageNote;
            PackageMissing = info.PackageUse == UserSecretsPackageUse.Missing;
            _configuration = configuration;
            ConfigurationNote = string.Join(Environment.NewLine, configuration.Problems);
            if (snapshot is not null)
            {
                _snapshot = snapshot;
                SecretsPath = snapshot.Path;
                FileProblem = snapshot.Content.Problem is { } problem ? problem + " It is shown as it is and never rewritten here: open the file to correct it." : "";
                FileNote = snapshot.IsMalformed ? "" : !snapshot.Exists ? "secrets.json does not exist yet; saving creates it."
                    : snapshot.Content.IsNested ? "secrets.json uses nested sections; saving writes every key in the flat Section:Key form, as dotnet user-secrets does." : "";
                foreach (var pair in snapshot.Content.Pairs) _rows.Add(NewRow(pair.Key, pair.Value, pair.Value));
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidOperationException)
        {
            if (generation != _loadGeneration) return;
            LoadError = $"{project.Name} could not be read: {exception.Message}";
        }
        finally
        {
            if (generation == _loadGeneration) IsLoading = false;
        }
        Recount();
        ShowRows();
        ShowConfiguration();
    }

    private static async Task<string?> ReadAssetsAsync(string? path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            // The assets file of a large solution runs to megabytes; only a mention of the package is looked for.
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 64 * 1024 * 1024) return null;
            return await File.ReadAllTextAsync(path, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private UserSecretsRowViewModel NewRow(string key, string value, string? original) => new(key, value, original, Recount) { ShowAll = ShowAll, IsLocked = IsBusy };

    private bool IsIdle() => !IsBusy;

    /// <summary>Runs a write with the table locked; a second one asked for meanwhile does nothing.</summary>
    private async Task RunBusyAsync(Func<Task> operation)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            await operation();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Recount()
    {
        var originalKeys = _snapshot?.Content.Pairs.Select(pair => pair.Key).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        HasChanges = _rows.Any(row => row.IsChanged) || originalKeys.Count != _rows.Count(row => !row.IsNew);
        SaveCommand.NotifyCanExecuteChanged();
    }

    private void ShowRows()
    {
        Rows.Clear();
        var filter = Filter.Trim();
        // The filter matches keys only: a masked value must not be found by guessing it.
        foreach (var row in _rows.Where(row => filter.Length == 0 || row.Key.Contains(filter, StringComparison.OrdinalIgnoreCase)).OrderBy(row => row.Key, StringComparer.OrdinalIgnoreCase))
            Rows.Add(row);
        NotifyTable();
    }

    private void NotifyTable()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(IsLoaded));
        OnPropertyChanged(nameof(NeedsId));
        OnPropertyChanged(nameof(ShowsTable));
        OnPropertyChanged(nameof(IsMalformed));
    }

    /// <summary>The appsettings keys a secret overrides and the ones that look like secrets, and the keys offered when adding.</summary>
    private void ShowConfiguration()
    {
        Overridden.Clear();
        Flagged.Clear();
        var secrets = _rows.Select(row => row.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in _configuration.Keys)
        {
            var reason = UserSecretsDetector.Reason(key.Key, key.Value);
            var overridden = secrets.Contains(key.Key);
            if (overridden) Overridden.Add(new(key.Key, key.Value, key.FilePath, reason, true) { ShowAll = ShowAll });
            if (reason is not null) Flagged.Add(new(key.Key, key.Value, key.FilePath, reason, overridden) { ShowAll = ShowAll });
        }
        KeyChoices = [.. _configuration.Keys.Select(key => key.Key).Where(key => !secrets.Contains(key)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    // ------------------------------------------------------------------ Table commands

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Add()
    {
        if (!ShowsTable || IsBusy) return;
        var key = UserSecretsKeys.Normalize(NewKey);
        if (UserSecretsKeys.Check(key, _rows.Select(row => row.Key)) is { } problem)
        {
            AddError = problem;
            return;
        }
        // The value was typed in plain sight, so the new row starts shown.
        var row = NewRow(key, NewValue, null);
        row.IsShown = true;
        _rows.Add(row);
        NewKey = "";
        NewValue = "";
        AddError = "";
        Status = $"Added {key}. Save to write it to secrets.json.";
        Recount();
        ShowRows();
        ShowConfiguration();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Delete(UserSecretsRowViewModel? row)
    {
        if (row is null || IsBusy || !_rows.Remove(row)) return;
        // A secret that was never saved goes back as it was typed; a saved one as it is in the file.
        _deleted.Add((row.Key, row.Value));
        DeletedCount = _deleted.Count;
        Status = $"Deleted {row.Key}. Undo brings it back until this window closes; Save removes it from secrets.json.";
        Recount();
        ShowRows();
        ShowConfiguration();
    }

    private bool CanUndoDelete() => DeletedCount > 0 && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanUndoDelete))]
    private void UndoDelete()
    {
        if (_deleted.Count == 0 || !ShowsTable || IsBusy) return;
        var (key, value) = _deleted[^1];
        if (UserSecretsKeys.Check(key, _rows.Select(row => row.Key)) is { } problem)
        {
            Status = problem;
            return;
        }
        _deleted.RemoveAt(_deleted.Count - 1);
        DeletedCount = _deleted.Count;
        var original = _snapshot?.Content.Pairs.LastOrDefault(pair => string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase));
        _rows.Add(NewRow(original?.Key ?? key, value, original?.Value));
        Status = $"Brought back {key}.";
        Recount();
        ShowRows();
        ShowConfiguration();
    }

    [RelayCommand]
    private void CopyValue(UserSecretsMaskedValue? item)
    {
        var (key, value) = item switch
        {
            UserSecretsRowViewModel row => (row.Key, row.Value),
            UserSecretsConfigRowViewModel config => (config.Key, config.Value),
            _ => (null, null),
        };
        if (key is null || value is null) return;
        Status = _clipboard.TrySetText(value) ? $"Copied the value of {key}." : "Another program is holding the clipboard. Try again in a moment.";
    }

    private bool CanSave() => HasChanges && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync() => _host.GuardAsync(() => RunBusyAsync(() => SaveCoreAsync(overwrite: false)));

    /// <summary>Writes the table over a secrets.json that changed on disk since it was read, after the banner offered it.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task OverwriteAsync() => _host.GuardAsync(() => RunBusyAsync(() => SaveCoreAsync(overwrite: true)));

    /// <summary>Runs locked (<see cref="RunBusyAsync"/>), so the table cannot change between taking its pairs and showing what was written.</summary>
    private async Task SaveCoreAsync(bool overwrite)
    {
        if (_snapshot is not { IsMalformed: false } snapshot || SelectedProject is not { } project) return;
        var pairs = _rows.Select(row => new UserSecretsPair(row.Key, row.Value)).ToList();
        var state = _stateGeneration;
        UserSecretsSnapshot written;
        try
        {
            written = await Store.WriteAsync(snapshot, pairs, overwrite, _host.Lifetime);
        }
        catch (UserSecretsChangedOnDiskException exception)
        {
            if (state != _stateGeneration) return;
            ChangedOnDisk = true;
            Status = exception.Message;
            return;
        }
        // The workspace closed meanwhile: the file is written, but what is shown now belongs to something else.
        if (state != _stateGeneration) return;
        _snapshot = written;
        ChangedOnDisk = false;
        var count = pairs.Count;
        Status = $"Saved {count} secret{(count == 1 ? "" : "s")} to secrets.json.";
        _host.ReportStatus($"{project.Name}: user secrets saved");
        await _host.FilesWrittenAsync(null, [_snapshot.Path]);
        RebuildFromSnapshot();
    }

    /// <summary>The table as the file now holds it, keeping which rows were shown.</summary>
    private void RebuildFromSnapshot()
    {
        if (_snapshot is null) return;
        var shown = _rows.Where(row => row.IsShown).Select(row => row.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _rows.Clear();
        foreach (var pair in _snapshot.Content.Pairs)
        {
            var row = NewRow(pair.Key, pair.Value, pair.Value);
            row.IsShown = shown.Contains(pair.Key);
            _rows.Add(row);
        }
        // The file now exists in the flat form, so neither note applies any more.
        FileNote = "";
        Recount();
        ShowRows();
        ShowConfiguration();
    }

    /// <summary>Reads everything again, dropping changes made here after asking.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ReloadAsync() => _host.GuardAsync(() => RunBusyAsync(async () =>
    {
        if (HasChanges && !await _host.Dialogs.ConfirmAsync("Reload user secrets", "Reload secrets.json and discard the changes made here?")) return;
        await LoadAsync();
        Status = "Reloaded secrets.json.";
    }));

    // ------------------------------------------------------------------ Enabling, opening the file, moving values

    /// <summary>Adds a UserSecretsId with a new GUID to the project file, through the change review.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task EnableAsync() => _host.GuardAsync(() => RunBusyAsync(async () =>
    {
        if (SelectedProject is not { } project) return;
        var state = _stateGeneration;
        var path = project.ProjectPath;
        var (text, _, exists) = await VerifiedFileWriter.ReadAsync(path, _host.Lifetime);
        if (!exists) throw new FileNotFoundException($"{Path.GetFileName(path)} is no longer on disk.");
        var inherited = await Task.Run(() => InheritedProperties.Find(Path.GetDirectoryName(path)!), _host.Lifetime);
        var document = ProjectPropertyDocument.Parse(text, inherited);
        var id = UserSecretsProjectFile.NewId();
        var after = UserSecretsProjectFile.PlanEnable(document, id);
        RefuseUnsavedEdits(path);
        var notes = "The id names a folder in your profile that holds this project's secrets.json, outside the repository. "
            + (PackageMissing ? "The project does not reference Microsoft.Extensions.Configuration.UserSecrets yet; no package is added." : "No package is added.");
        if (!await _host.ReviewChangesAsync($"Enable user secrets for {project.Name}", [new FileChange(path, text, after, "UserSecretsId")], notes))
        {
            Status = "User secrets were not enabled.";
            return;
        }
        RefuseUnsavedEdits(path);
        var changes = new Dictionary<string, string?> { [UserSecretsProjectFile.PropertyName] = id };
        await VerifiedFileWriter.WriteAsync(path, text, after, written => ProjectPropertyDocument.Verify(text, written, changes), _host.Lifetime);
        await _host.FilesWrittenAsync(path, [path]);
        _host.ReportStatus($"{project.Name}: user secrets enabled");
        if (state != _stateGeneration) return;
        await LoadAsync();
        Status = "User secrets are enabled. Add a secret below.";
    }));

    private void RefuseUnsavedEdits(string path)
    {
        if (_host.HasUnsavedEdits(path)) throw new InvalidOperationException($"{Path.GetFileName(path)} is open with unsaved edits. Save or undo them first, then try again.");
    }

    /// <summary>Opens the real secrets.json in the editor, creating it as an empty object first when it does not exist.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task OpenFileAsync() => _host.GuardAsync(async () =>
    {
        if (Id.Length == 0 || IdProblem.Length > 0 || IsBusy) return;
        var id = Id;
        if (!await CloseAsync()) return;
        var path = await Store.EnsureFileAsync(id, _host.Lifetime);
        await _host.OpenDocumentAsync(path);
    });

    /// <summary>
    /// Copies a value from an appsettings file into secrets.json, then empties it in that file. The appsettings change goes
    /// through the change review; secrets.json is written first, so the value is never only in neither.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task MoveToSecretsAsync(UserSecretsConfigRowViewModel? item) => _host.GuardAsync(() => RunBusyAsync(async () =>
    {
        if (item is null || _snapshot is not { IsMalformed: false } snapshot || SelectedProject is not { } project) return;
        var state = _stateGeneration;
        if (HasChanges)
        {
            Status = "Save or undo the changes in the table first, then move the value.";
            return;
        }
        var key = item.Key;
        var path = item.FilePath;
        var fileName = item.FileName;
        var (text, _, exists) = await VerifiedFileWriter.ReadAsync(path, _host.Lifetime);
        var parsed = exists ? UserSecretsJson.Parse(text, fileName) : null;
        // The value moved is the one in the file now, which the configuration system takes from the last declaration.
        if (parsed is not { IsValid: true } || parsed.Pairs.LastOrDefault(pair => string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase)) is not { } current
            || UserSecretsAppSettings.EmptyValue(text, key) is not { } after)
            throw new InvalidOperationException($"{fileName} no longer declares {key} as a single value. Reload and try again.");
        if (UserSecretsAppSettings.VerifyEmptied(text, after, key, fileName) is { } problem) throw new InvalidOperationException($"{fileName} was not changed, because {problem}.");

        var pairs = snapshot.Content.Pairs.ToList();
        var index = pairs.FindIndex(pair => string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && pairs[index].Value != current.Value
            && !await _host.Dialogs.ConfirmAsync("Replace secret", $"{key} is already a secret with another value. Replace it with the value from {fileName}?")) return;
        if (index < 0 && UserSecretsKeys.Check(key, pairs.Select(pair => pair.Key)) is { } collision) throw new InvalidOperationException(collision);
        RefuseUnsavedEdits(path);
        var notes = $"The value is copied to this project's secrets.json, outside the repository, before {fileName} changes. "
            + $"If {fileName} was ever committed with the value, it is still in the Git history: change the secret where it was issued.";
        if (!await _host.ReviewChangesAsync($"Move {key} to user secrets", [new FileChange(path, text, after, $"{key} emptied")], notes))
        {
            Status = $"{key} was not moved.";
            return;
        }
        RefuseUnsavedEdits(path);

        if (index >= 0) pairs[index] = new(pairs[index].Key, current.Value); else pairs.Add(new(key, current.Value));
        if (state != _stateGeneration) return;
        UserSecretsSnapshot secrets;
        try
        {
            secrets = await Store.WriteAsync(snapshot, pairs, overwrite: false, _host.Lifetime);
        }
        catch (UserSecretsChangedOnDiskException exception)
        {
            if (state != _stateGeneration) return;
            ChangedOnDisk = true;
            Status = exception.Message + $" {key} was not moved.";
            return;
        }
        // Closed meanwhile: the value is safe in secrets.json; the appsettings file is left as it was.
        if (state != _stateGeneration) return;
        _snapshot = secrets;
        try
        {
            await VerifiedFileWriter.WriteAsync(path, text, after, written => UserSecretsAppSettings.VerifyEmptied(text, written, key, fileName), _host.Lifetime);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await _host.FilesWrittenAsync(null, [secrets.Path]);
            if (state == _stateGeneration) RebuildFromSnapshot();
            throw new InvalidOperationException($"{key} was copied to secrets.json, but {fileName} was not changed: {exception.Message}", exception);
        }
        await _host.FilesWrittenAsync(null, [path, secrets.Path]);
        _host.ReportStatus($"{project.Name}: moved {key} to user secrets");
        if (state != _stateGeneration) return;
        await LoadAsync();
        Status = $"Moved {key} to user secrets and emptied it in {fileName}.";
    }));

    // ------------------------------------------------------------------ Closing

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task CloseOverlayAsync() => CloseAsync();

    /// <summary>Closes the overlay, asking first when changes would be lost, and forgets every value. False when the user kept it open.</summary>
    public async Task<bool> CloseAsync()
    {
        // A write still running would show its result in a closed overlay; it finishes in a moment.
        if (IsBusy)
        {
            Status = "Wait for the current write to finish.";
            return false;
        }
        if (HasChanges && !await _host.Dialogs.ConfirmAsync("Discard changes", "Close user secrets without saving the changes?")) return false;
        _loadCancel?.Cancel();
        IsOpen = false;
        Clear();
        Status = "";
        _switching = true;
        SelectedProject = null;
        _switching = false;
        Projects.Clear();
        return true;
    }
}
