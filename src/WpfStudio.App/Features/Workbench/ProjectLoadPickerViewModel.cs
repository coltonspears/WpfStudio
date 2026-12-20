using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// A project of the solution in the picker. <see cref="IsChosen"/> is the user's tick; a project that a chosen project references
/// loads anyway, so it shows as loaded, says which projects need it, and cannot be unticked.
/// </summary>
public sealed partial class ProjectLoadChoice(string path, string folder) : ObservableObject
{
    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileNameWithoutExtension(path);
    /// <summary>The project's folder relative to the solution's, to tell apart projects of the same name.</summary>
    public string Folder { get; } = folder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoaded))]
    public partial bool IsChosen { get; set; }

    /// <summary>"Needed by App and Tools" when chosen projects reference this one; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNeeded), nameof(IsLoaded))]
    public partial string NeededBy { get; set; } = "";

    public bool IsNeeded => NeededBy.Length > 0;

    /// <summary>The tick shown: chosen, or needed by a chosen project. Ticking a needed project chooses it for itself.</summary>
    public bool IsLoaded
    {
        get => IsChosen || IsNeeded;
        set
        {
            if (!IsNeeded || value) IsChosen = value;
        }
    }
}

/// <summary>
/// Chooses which of a solution's projects load. Each chosen project brings the projects it references, read from the project
/// files without MSBuild, and the count says how many will load. Nothing changes until <see cref="ApplyCommand"/> runs.
/// </summary>
public sealed partial class ProjectLoadPickerViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<string>, Task> _apply;
    private IReadOnlyDictionary<string, IReadOnlyList<string>> _references = new Dictionary<string, IReadOnlyList<string>>();
    private IReadOnlyList<ProjectLoadChoice> _all = [];
    private string? _startup;
    private bool _bulk;

    /// <param name="apply">Loads the chosen projects; the ones they need are added by the load.</param>
    public ProjectLoadPickerViewModel(Func<IReadOnlyList<string>, Task> apply) => _apply = apply;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>The projects whose name or folder contains <see cref="Filter"/>, in the solution's order.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ProjectLoadChoice> Projects { get; private set; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    /// <summary>"5 of 87 projects will load", counting the projects the chosen ones need.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial int LoadCount { get; private set; }

    public bool HasStartupProject => _startup is not null;
    public string NoMatches => Projects.Count == 0 && _all.Count > 0 ? "No project's name or folder contains that text" : "";

    /// <summary>
    /// Lists <paramref name="projects"/>, ticks <paramref name="loaded"/>, and shows the picker.
    /// </summary>
    /// <param name="references">Each project's referenced projects, as <see cref="ProjectDiscovery.ReadProjectReferences"/> reads them.</param>
    public void Open(string solutionName, string solutionDirectory, IReadOnlyList<string> projects, IEnumerable<string> loaded,
        IReadOnlyDictionary<string, IReadOnlyList<string>> references, string? startupProject)
    {
        foreach (var choice in _all) choice.PropertyChanged -= ChoiceChanged;
        Title = $"Choose projects to load from {solutionName}";
        _references = references;
        _startup = startupProject is not null && projects.Contains(startupProject, StringComparer.OrdinalIgnoreCase) ? startupProject : null;
        OnPropertyChanged(nameof(HasStartupProject));
        StartupAndReferencesCommand.NotifyCanExecuteChanged();
        var ticked = loaded.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _all = projects.Select(path => new ProjectLoadChoice(path, RelativeFolder(path, solutionDirectory)) { IsChosen = ticked.Contains(path) }).ToArray();
        foreach (var choice in _all) choice.PropertyChanged += ChoiceChanged;
        Filter = "";
        ShowMatches();
        Recount();
        IsOpen = true;
    }

    private static string RelativeFolder(string path, string solutionDirectory)
    {
        var folder = System.IO.Path.GetRelativePath(solutionDirectory, System.IO.Path.GetDirectoryName(path)!);
        return folder == "." ? "" : folder;
    }

    partial void OnFilterChanged(string value) => ShowMatches();

    private void ShowMatches()
    {
        var filter = Filter.Trim();
        Projects = filter.Length == 0 ? _all : _all.Where(choice => choice.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || choice.Folder.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        OnPropertyChanged(nameof(NoMatches));
    }

    private void ChoiceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!_bulk && e.PropertyName == nameof(ProjectLoadChoice.IsChosen)) Recount();
    }

    /// <summary>Marks what the chosen projects need and counts what will load.</summary>
    private void Recount()
    {
        var chosen = _all.Where(choice => choice.IsChosen).Select(choice => choice.Path).ToArray();
        var needed = ProjectDiscovery.NeededBy(chosen, _references);
        foreach (var choice in _all)
            choice.NeededBy = needed.TryGetValue(choice.Path, out var by) ? "Needed by " + Names(by) : "";
        LoadCount = _all.Count(choice => choice.IsLoaded);
        Summary = LoadCount == 0 ? "Choose at least one project" : $"{LoadCount} of {_all.Count} project{(_all.Count == 1 ? "" : "s")} will load";
    }

    private static string Names(IReadOnlyList<string> paths)
    {
        var names = paths.Select(System.IO.Path.GetFileNameWithoutExtension).ToArray();
        return names.Length switch { 1 => names[0]!, 2 => $"{names[0]} and {names[1]}", _ => $"{names[0]} and {names.Length - 1} more" };
    }

    private void Choose(Func<ProjectLoadChoice, bool> chosen)
    {
        _bulk = true;
        try
        {
            foreach (var choice in _all) choice.IsChosen = chosen(choice);
        }
        finally
        {
            _bulk = false;
        }
        Recount();
    }

    /// <summary>Ticks every project, or with a filter typed, every project it shows.</summary>
    [RelayCommand]
    private void All()
    {
        var shown = Projects.ToHashSet();
        Choose(choice => choice.IsChosen || shown.Contains(choice));
    }

    /// <summary>Unticks every project, or with a filter typed, every project it shows.</summary>
    [RelayCommand]
    private void None()
    {
        var shown = Projects.ToHashSet();
        Choose(choice => choice.IsChosen && !shown.Contains(choice));
    }

    [RelayCommand(CanExecute = nameof(HasStartupProject))]
    private void StartupAndReferences() => Choose(choice => string.Equals(choice.Path, _startup, StringComparison.OrdinalIgnoreCase));

    private bool CanApply() => LoadCount > 0;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (!IsOpen || LoadCount == 0) return;
        IsOpen = false;
        await _apply(_all.Where(choice => choice.IsChosen).Select(choice => choice.Path).ToArray());
    }

    [RelayCommand]
    private void Cancel() => IsOpen = false;
}
