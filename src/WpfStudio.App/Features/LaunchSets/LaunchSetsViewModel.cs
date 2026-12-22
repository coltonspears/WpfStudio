using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Run.LaunchSets;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.LaunchSets;

/// <summary>
/// The workspace's launch sets and the editor that makes them. <see cref="Chosen"/> is the set Run and Debug start instead of
/// the single startup project; null leaves them as they are. The editor changes nothing until <see cref="ApplyCommand"/>,
/// which saves the set under its name and chooses it.
/// </summary>
/// <param name="frameworksOf">The target frameworks a project builds for, found off the UI thread; empty when unknown.</param>
/// <param name="report">Says what happened in the status bar.</param>
public sealed partial class LaunchSetsViewModel(LaunchSetStore store, Func<string, CancellationToken, Task<IReadOnlyList<string>>> frameworksOf, Action<string> report)
    : ObservableObject
{
    private string? _workspacePath;
    private LaunchSetDocument _document = LaunchSetDocument.Empty;
    private Task _loading = Task.CompletedTask;
    private int _generation;
    private IReadOnlyList<string> _runnable = [];
    private string? _startupProject;
    private CancellationTokenSource? _frameworks;
    private bool _showing;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    public ObservableCollection<LaunchSetRowViewModel> Rows { get; } = [];

    /// <summary>The name the set is saved under. Left empty, it is named after the projects it starts.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApplyLabel))]
    public partial string Name { get; set; } = "";

    public ObservableCollection<string> SavedSets { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial string? SelectedSavedSet { get; set; }

    /// <summary>Why the set cannot be used yet, one problem per line; empty when it can.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool CanApply { get; private set; }

    /// <summary>The name an unnamed set gets.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApplyLabel))]
    public partial string SuggestedName { get; private set; } = "";

    public string ApplyLabel => $"Use {(string.IsNullOrWhiteSpace(Name) ? SuggestedName : Name.Trim())}";

    /// <summary>The set Run and Debug start, or null for the single startup project.</summary>
    public LaunchSet? Chosen => _document.ChosenSet;

    /// <summary>Reads the sets kept for <paramref name="workspacePath"/>. A refresh of the same workspace keeps what is loaded.</summary>
    public Task SetWorkspaceAsync(string? workspacePath)
    {
        if (string.Equals(workspacePath, _workspacePath, StringComparison.OrdinalIgnoreCase)) return _loading;
        var generation = ++_generation;
        Close();
        _workspacePath = workspacePath;
        _document = LaunchSetDocument.Empty;
        OnPropertyChanged(nameof(Chosen));
        return _loading = workspacePath is null ? Task.CompletedTask : LoadAsync(workspacePath, generation);
    }

    private async Task LoadAsync(string workspacePath, int generation)
    {
        var document = await store.LoadAsync(workspacePath);
        // Another workspace opened while this one's sets were read.
        if (generation != _generation) return;
        _document = document;
        OnPropertyChanged(nameof(Chosen));
    }

    /// <summary>
    /// Shows the editor with the chosen set, else the first saved one, else every runnable project with the startup project set
    /// to Start. Projects the workspace gained since the set was saved are listed after its entries, set to None.
    /// </summary>
    public async Task OpenAsync(IReadOnlyList<WorkspaceProject> runnable, string? startupProject)
    {
        if (_workspacePath is null) return;
        await _loading;
        _runnable = runnable.Select(project => project.ProjectPath).ToArray();
        _startupProject = startupProject;
        var set = _document.ChosenSet ?? _document.Sets.FirstOrDefault();
        await ShowAsync(set);
        IsOpen = true;
    }

    private string WorkspaceDirectory => Path.GetDirectoryName(Path.GetFullPath(_workspacePath!))!;

    private async Task ShowAsync(LaunchSet? set)
    {
        _frameworks?.Cancel();
        var items = LaunchSetRules.Resolve(set, WorkspaceDirectory, _runnable);
        if (set is null && _startupProject is not null)
            items = items.Select(item => item.ProjectPath.Equals(Path.GetFullPath(_startupProject), StringComparison.OrdinalIgnoreCase)
                ? item with { Entry = item.Entry with { Action = LaunchAction.Start } } : item).ToArray();
        // launchSettings.json is read from disk: off the UI thread, once per project.
        var profiles = await Task.Run(() => items.ToDictionary(item => item.ProjectPath, item => item.IsMissing ? [] : ReadProfiles(item.ProjectPath), StringComparer.OrdinalIgnoreCase));
        _showing = true;
        try
        {
            foreach (var row in Rows) row.PropertyChanged -= RowChanged;
            Rows.Clear();
            foreach (var item in items)
            {
                var row = new LaunchSetRowViewModel(item, RelativeFolder(item.ProjectPath), profiles[item.ProjectPath]);
                row.PropertyChanged += RowChanged;
                Rows.Add(row);
            }
            Name = set?.Name ?? "";
            SavedSets.Clear();
            foreach (var saved in _document.Sets) SavedSets.Add(saved.Name);
            SelectedSavedSet = set?.Name;
        }
        finally
        {
            _showing = false;
        }
        Revalidate();
        FindFrameworksAsync(Rows.Where(row => !row.IsMissing).ToArray()).Forget();
    }

    /// <summary>The launch profiles Run can start: those of the project itself or of a program; others belong to IIS and the like.</summary>
    private static IReadOnlyList<string> ReadProfiles(string projectPath)
    {
        try
        {
            return BuildService.ReadLaunchProfiles(projectPath).Where(profile => profile.CommandName is null or "Project" or "Executable").Select(profile => profile.Name).ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private string RelativeFolder(string projectPath)
    {
        var folder = Path.GetRelativePath(WorkspaceDirectory, Path.GetDirectoryName(projectPath)!);
        return folder == "." ? "" : folder;
    }

    /// <summary>One project at a time, and only while the editor shows these rows: each is an MSBuild evaluation.</summary>
    private async Task FindFrameworksAsync(IReadOnlyList<LaunchSetRowViewModel> rows)
    {
        var cancel = new CancellationTokenSource();
        _frameworks = cancel;
        try
        {
            foreach (var row in rows)
            {
                IReadOnlyList<string> frameworks;
                try
                {
                    frameworks = await frameworksOf(row.ProjectPath, cancel.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                // A project MSBuild cannot evaluate keeps its saved framework, or the one the workspace evaluated.
                catch (Exception)
                {
                    continue;
                }
                if (cancel.IsCancellationRequested) return;
                row.SetFrameworks(frameworks);
            }
        }
        finally
        {
            if (ReferenceEquals(_frameworks, cancel)) _frameworks = null;
            cancel.Dispose();
        }
    }

    private void RowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LaunchSetRowViewModel.Action)) Revalidate();
    }

    private void Revalidate()
    {
        if (_showing) return;
        var items = Rows.Select(row => row.ToItem()).ToArray();
        var problems = LaunchSetRules.Validate(items);
        Problem = string.Join(Environment.NewLine, problems);
        CanApply = problems.Count == 0;
        SuggestedName = LaunchSetRules.SuggestName(items);
    }

    partial void OnSelectedSavedSetChanged(string? value)
    {
        if (_showing || value is null || _document.Find(value) is not { } set) return;
        ShowAsync(set).Forget();
    }

    [RelayCommand]
    private void MoveUp(LaunchSetRowViewModel? row) => Move(row, -1);

    [RelayCommand]
    private void MoveDown(LaunchSetRowViewModel? row) => Move(row, 1);

    private void Move(LaunchSetRowViewModel? row, int offset)
    {
        var index = row is null ? -1 : Rows.IndexOf(row);
        if (index < 0 || index + offset < 0 || index + offset >= Rows.Count) return;
        Rows.Move(index, index + offset);
    }

    /// <summary>Takes a project that is gone out of the set for good.</summary>
    [RelayCommand]
    private void Remove(LaunchSetRowViewModel? row)
    {
        if (row is not { IsMissing: true }) return;
        row.PropertyChanged -= RowChanged;
        Rows.Remove(row);
        Revalidate();
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (_workspacePath is not { } workspace) return;
        var items = Rows.Select(row => row.ToItem()).ToArray();
        if (LaunchSetRules.Validate(items) is [var problem, ..])
        {
            Problem = problem;
            return;
        }
        var set = LaunchSetRules.ToSet(string.IsNullOrWhiteSpace(Name) ? LaunchSetRules.SuggestName(items) : Name, items);
        var failure = await SaveAsync(workspace, _document.SaveAndChoose(set));
        Close();
        var (started, debugged) = LaunchSetRules.Plan(items, debug: true);
        report($"Run and Debug start {set.Name}: {LaunchSetRules.Join(started.Select(item => item.Name).ToArray())}" +
            (debugged is null ? ", all without the debugger" : $", with the debugger on {debugged.Name}") + (failure is null ? "" : ". " + failure));
    }

    private bool CanDelete() => SelectedSavedSet is not null;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        if (_workspacePath is not { } workspace || SelectedSavedSet is not { } name) return;
        var failure = await SaveAsync(workspace, _document.Delete(name));
        report($"Deleted the launch set {name}" + (Chosen is null ? ". Run and Debug start the startup project" : "") + (failure is null ? "" : ". " + failure));
        await ShowAsync(_document.Sets.FirstOrDefault());
    }

    /// <summary>Chooses a saved set by name, or with null goes back to the single startup project.</summary>
    public async Task ChooseAsync(string? name)
    {
        if (_workspacePath is not { } workspace || string.Equals(name, _document.Chosen, StringComparison.OrdinalIgnoreCase)) return;
        if (await SaveAsync(workspace, _document.Choose(name)) is { } failure) report(failure);
    }

    /// <summary>
    /// Takes the new sets at once, so that the dropdown and Run follow, then writes them. Returns why the write failed, or null;
    /// the sets stay in use until WpfStudio closes either way.
    /// </summary>
    private async Task<string?> SaveAsync(string workspace, LaunchSetDocument document)
    {
        var chosen = Chosen;
        _document = document;
        if (!Equals(chosen, Chosen)) OnPropertyChanged(nameof(Chosen));
        try
        {
            await store.SaveAsync(workspace, document);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"The launch sets could not be saved, so they last only until WpfStudio closes: {exception.Message}";
        }
    }

    [RelayCommand]
    private void Cancel() => Close();

    private void Close()
    {
        _frameworks?.Cancel();
        IsOpen = false;
    }
}
