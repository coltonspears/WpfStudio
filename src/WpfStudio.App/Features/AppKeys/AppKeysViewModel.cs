using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Workspace.AppKeys;

namespace WpfStudio.App.Features.AppKeys;

/// <summary>
/// WPF > Keyboard map of this app…: every key of the app the solution builds, read from its XAML and C#, in a table sorted by
/// gesture with where each is written and where it works; the problems with them; and a grid of the shortcuts still free with
/// chosen modifiers in a window or view. Reading runs off the UI thread and a new read cancels the one before; the map shown
/// stays until the new one is ready.
/// </summary>
public sealed partial class AppKeysViewModel(IAppKeysHost host) : ObservableObject
{
    private const string AllProjects = "All WPF projects", AllRoots = "All windows and views";

    private static readonly HashSet<string> ConflictRules =
        [AppKeysRules.BoundTwice, AppKeysRules.Contradicts, AppKeysRules.Shadowed, AppKeysRules.DuplicateAccessKey];

    private CancellationTokenSource? _scan;
    private bool _choosing;
    // The findings written at each row's place, and the gestures of each window that are in a conflict.
    private Dictionary<string, List<AppKeysFinding>> _findingsAt = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _conflicts = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>Raised when the overlay opens or closes, so the designer's native preview can step aside.</summary>
    public event Action? OpenChanged;
    partial void OnIsOpenChanged(bool value) => OpenChanged?.Invoke();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool IsScanning { get; private set; }

    /// <summary>"Reading MainWindow.xaml (Shop)" while reading; what happened otherwise.</summary>
    [ObservableProperty]
    public partial string Progress { get; private set; } = "";

    /// <summary>What the read left out, one note per line.</summary>
    [ObservableProperty]
    public partial string Notes { get; private set; } = "";

    /// <summary>"42 of 57 keys · 3 problems".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>What the last copy put on the clipboard, or why it could not.</summary>
    [ObservableProperty]
    public partial string CopyStatus { get; private set; } = "";

    [ObservableProperty]
    public partial AppKeysMap Map { get; private set; } = AppKeysMap.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<AppKeysChoice> Projects { get; private set; } = [];

    [ObservableProperty]
    public partial AppKeysChoice? Project { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AppKeysChoice> Roots { get; private set; } = [];

    [ObservableProperty]
    public partial AppKeysChoice? Root { get; set; }

    // The chips: none ticked shows every row; each ticked one adds its rows.
    /// <summary>Keys in a conflict: bound twice, named by a menu for another command, taken by a control first, or equal access keys.</summary>
    [ObservableProperty]
    public partial bool ConflictsOnly { get; set; }

    /// <summary>Menu gestures nothing binds: the menu shows the keys, and pressing them does nothing.</summary>
    [ObservableProperty]
    public partial bool ShowsTextOnly { get; set; }

    [ObservableProperty]
    public partial bool AccessKeys { get; set; }

    /// <summary>Gestures of WPF's own commands that a CommandBinding of the app takes up.</summary>
    [ObservableProperty]
    public partial bool BuiltIn { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AppKeysTableRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial AppKeysTableRow? SelectedRow { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AppKeysFindingRow> Findings { get; private set; } = [];

    [ObservableProperty]
    public partial bool UseControl { get; set; } = true;

    [ObservableProperty]
    public partial bool UseAlt { get; set; }

    [ObservableProperty]
    public partial bool UseShift { get; set; }

    /// <summary>Where a free key must be free: a window or view with the views it shows and the windows that show it, or the whole project.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AppKeysChoice> FreeScopes { get; private set; } = [];

    [ObservableProperty]
    public partial AppKeysChoice? FreeScope { get; set; }

    /// <summary>A–Z, 0–9 and F1–F12 with the chosen modifiers, each free or what uses it.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AppKeysKeyState> Keys { get; private set; } = [];

    /// <summary>"31 of 48 keys are free with Ctrl in MainWindow."</summary>
    [ObservableProperty]
    public partial string FreeSummary { get; private set; } = "";

    partial void OnProjectChanged(AppKeysChoice? value)
    {
        if (_choosing) return;
        Choose(() => FillRoots(Root?.Key, FreeScope?.Key));
        ShowRows();
        UpdateKeys();
    }

    partial void OnRootChanged(AppKeysChoice? value)
    {
        if (_choosing) return;
        // The free keys follow the window chosen for the table; another scope can still be chosen for them.
        Choose(() => FreeScope = FreeScopes.FirstOrDefault(choice => Same(choice.Key, value?.Key)) ?? FreeScope);
        ShowRows();
        UpdateKeys();
    }

    partial void OnConflictsOnlyChanged(bool value) => ShowRows();
    partial void OnShowsTextOnlyChanged(bool value) => ShowRows();
    partial void OnAccessKeysChanged(bool value) => ShowRows();
    partial void OnBuiltInChanged(bool value) => ShowRows();
    partial void OnUseControlChanged(bool value) => UpdateKeys();
    partial void OnUseAltChanged(bool value) => UpdateKeys();
    partial void OnUseShiftChanged(bool value) => UpdateKeys();

    partial void OnFreeScopeChanged(AppKeysChoice? value)
    {
        if (!_choosing) UpdateKeys();
    }

    /// <summary>Opens the overlay and reads the solution again; the map from before shows meanwhile, with the same choices.</summary>
    public async Task ShowAsync()
    {
        if (host.WorkspacePath is null)
        {
            host.ReportStatus("Open a solution to see the keyboard map of its app");
            return;
        }
        CopyStatus = "";
        IsOpen = true;
        await ScanAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() => host.GuardAsync(ScanAsync);

    [RelayCommand(CanExecute = nameof(IsScanning))]
    private void Stop() => _scan?.Cancel();

    [RelayCommand]
    private void Close()
    {
        _scan?.Cancel();
        IsOpen = false;
    }

    /// <summary>Reads every WPF project's XAML and C# off the UI thread, open documents as the editor has them.</summary>
    private async Task ScanAsync()
    {
        _scan?.Cancel();
        var sources = AppKeysSolution.Sources(host.LoadedProjects);
        if (sources.Count == 0)
        {
            _scan = null;
            IsScanning = false;
            Apply(AppKeysMap.Empty);
            Progress = "No loaded project has XAML files, so there are no WPF keys to map.";
            return;
        }
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(host.Lifetime);
        _scan = scan;
        var token = scan.Token;
        var open = new Dictionary<string, string>(host.OpenDocumentTexts(), StringComparer.OrdinalIgnoreCase);
        var progress = new AppKeysScanProgress(host.UiDispatcher, text =>
        {
            if (ReferenceEquals(_scan, scan)) Progress = text;
        });
        IsScanning = true;
        Progress = "Reading the projects' XAML and C#…";
        try
        {
            var map = await Task.Run(() => AppKeysSolution.ScanAsync(sources, open, token, progress), token);
            if (!ReferenceEquals(_scan, scan)) return;
            Apply(map);
            Progress = "";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (ReferenceEquals(_scan, scan)) Progress = Map.Projects.Count > 0 ? "Stopped; the map shown is the one read before." : "Stopped.";
        }
        finally
        {
            if (ReferenceEquals(_scan, scan))
            {
                _scan = null;
                IsScanning = false;
            }
        }
    }

    /// <summary>Shows a new map, keeping the project, window and scope chosen when they are still there.</summary>
    private void Apply(AppKeysMap map)
    {
        Map = map;
        _findingsAt = map.Findings.GroupBy(finding => Place(finding.Path, finding.Start), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
        _conflicts = map.Bindings.Where(row => FindingsAt(row).Any(finding => ConflictRules.Contains(finding.Id)))
            .Select(Conflict).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var project = Project?.Key;
        Choose(() =>
        {
            Projects = [new(AllProjects, null), .. map.Projects.Select(item => new AppKeysChoice(item.Name, item.Path))];
            Project = Projects.FirstOrDefault(choice => choice.Key is not null && Same(choice.Key, project)) ?? (map.Projects.Count == 1 ? Projects[1] : Projects[0]);
            FillRoots(Root?.Key, FreeScope?.Key);
        });
        Notes = string.Join(Environment.NewLine, map.Notes);
        ShowRows();
        UpdateKeys();
    }

    /// <summary>The windows and views with keys in the chosen project, for the table and for the free keys.</summary>
    private void FillRoots(string? root, string? freeScope)
    {
        var project = Project?.Key;
        var roots = Map.Roots.Where(item => project is null || item.Project.Equals(project, StringComparison.OrdinalIgnoreCase)).ToList();
        var several = project is null && Map.Projects.Count > 1;
        AppKeysChoice[] listed = [.. roots.Select(item => new AppKeysChoice(Display(item, several), item.Key))];
        Roots = [new(AllRoots, null), .. listed];
        Root = Roots.FirstOrDefault(choice => choice.Key is not null && Same(choice.Key, root)) ?? Roots[0];
        FreeScopes = [new(project is null ? "Every WPF project" : "The whole project", null), .. listed];
        FreeScope = FreeScopes.FirstOrDefault(choice => choice.Key is not null && Same(choice.Key, freeScope))
            ?? FreeScopes.FirstOrDefault(choice => Same(choice.Key, Root.Key)) ?? FreeScopes[0];
    }

    private string Display(AppKeysRoot root, bool withProject)
    {
        var text = $"{root.Name} · {root.Kind}";
        if (!withProject) return text;
        var project = Map.Projects.FirstOrDefault(item => item.Path.Equals(root.Project, StringComparison.OrdinalIgnoreCase));
        return project is null ? text : $"{text} · {project.Name}";
    }

    private void ShowRows()
    {
        var project = Project?.Key;
        var root = Root?.Key;
        var all = Map.RowsOf(project, root).ToList();
        Rows = [.. all.Where(Passes).Select(Row)];
        Findings = [.. Map.FindingsOf(project, root).Select(finding => new AppKeysFindingRow(finding, AppKeysTableRow.LocationOf(finding.Path, finding.Line)))];
        var problems = Findings.Count == 1 ? "1 problem" : $"{Findings.Count} problems";
        Summary = Map.Projects.Count == 0 ? "" : Rows.Count == all.Count ? $"{all.Count} keys · {problems}" : $"{Rows.Count} of {all.Count} keys · {problems}";
    }

    private bool Passes(AppKeysBinding row)
    {
        if (!ConflictsOnly && !ShowsTextOnly && !AccessKeys && !BuiltIn) return true;
        return ConflictsOnly && _conflicts.Contains(Conflict(row))
            || ShowsTextOnly && row.Kind == AppKeysKind.MenuText && FindingsAt(row).Any(finding => finding.Id == AppKeysRules.TextOnly)
            || AccessKeys && row.Kind == AppKeysKind.AccessKey
            || BuiltIn && row.Kind == AppKeysKind.BuiltIn;
    }

    private AppKeysTableRow Row(AppKeysBinding binding)
    {
        var found = FindingsAt(binding);
        var worst = found.OrderBy(finding => AppKeysScanner.Rank(finding.Severity)).FirstOrDefault();
        return new(binding, AppKeysTableRow.KindText(binding.Kind), AppKeysTableRow.LocationOf(binding.Path, binding.Line),
            string.Join(Environment.NewLine, found.Select(finding => $"{finding.Id}: {finding.Message}")), worst?.Severity ?? "");
    }

    private List<AppKeysFinding> FindingsAt(AppKeysBinding row) => _findingsAt.TryGetValue(Place(row.Path, row.Start), out var found) ? found : [];

    private static string Place(string path, int start) => $"{start}|{path}";

    /// <summary>A gesture within a window: the rows a conflict is between share it.</summary>
    private static string Conflict(AppKeysBinding row) => $"{row.RootKey}|{row.GestureText}";

    private void UpdateKeys()
    {
        if (Map.Projects.Count == 0)
        {
            Keys = [];
            FreeSummary = "";
            return;
        }
        var modifiers = (UseControl ? AppKeysModifiers.Control : AppKeysModifiers.None) | (UseAlt ? AppKeysModifiers.Alt : AppKeysModifiers.None)
            | (UseShift ? AppKeysModifiers.Shift : AppKeysModifiers.None);
        Keys = AppKeysFreeKeys.Grid(Map, Project?.Key, FreeScope?.Key, modifiers);
        var free = Keys.Count(key => key.IsFree);
        var with = modifiers == AppKeysModifiers.None ? "no modifier" : AppKeysGestureText.ModifiersDisplay(modifiers);
        var where = FreeScope?.Key is { } scope ? Map.Roots.FirstOrDefault(root => root.Key == scope)?.Name ?? scope
            : Project is { Key: not null } project ? project.Display : "every WPF project";
        FreeSummary = $"{free} of {Keys.Count} keys are free with {with} in {where}.";
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Sets several choices at once, without each one acting as if the user had picked it.</summary>
    private void Choose(Action set)
    {
        var was = _choosing;
        _choosing = true;
        try
        {
            set();
        }
        finally
        {
            _choosing = was;
        }
    }

    // ------------------------------------------------------------------ Free keys

    /// <summary>Puts a KeyBinding for a free key on the clipboard, to paste into the InputBindings of the window it is free in.</summary>
    [RelayCommand(CanExecute = nameof(CanCopyKeyBinding))]
    private void CopyKeyBinding(AppKeysKeyState? key)
    {
        if (key is not { IsFree: true }) return;
        var xaml = AppKeysFreeKeys.KeyBindingXaml(key.Gesture);
        CopyStatus = host.CopyText(xaml)
            ? $"Copied {xaml}. Paste it into the InputBindings of the window and name your command."
            : "Another program is using the clipboard. Try again.";
    }

    private bool CanCopyKeyBinding(AppKeysKeyState? key) => key is { IsFree: true };

    // ------------------------------------------------------------------ Going to the line

    /// <summary>Closes the overlay and opens the file at the row's key.</summary>
    [RelayCommand]
    private Task GoToAsync(AppKeysTableRow? row)
    {
        row ??= SelectedRow;
        return row is null ? Task.CompletedTask : NavigateAsync(row.Binding.Path, row.Binding.Line, row.Binding.Column);
    }

    /// <summary>Closes the overlay and opens the file at the problem.</summary>
    [RelayCommand]
    private Task GoToFindingAsync(AppKeysFindingRow? row) =>
        row is null ? Task.CompletedTask : NavigateAsync(row.Finding.Path, row.Finding.Line, row.Finding.Column);

    private Task NavigateAsync(string path, int line, int column)
    {
        IsOpen = false;
        return host.GuardAsync(() => host.NavigateAsync(path, line, Math.Max(1, column)));
    }

    /// <summary>
    /// Shows the file being read without posting to the UI thread for each one: a report waits for the one posted before it,
    /// and the UI shows the latest.
    /// </summary>
    private sealed class AppKeysScanProgress(IUiDispatcher ui, Action<string> show) : IProgress<string>
    {
        private string _latest = "";
        private int _posted;

        public void Report(string value)
        {
            Volatile.Write(ref _latest, value);
            if (Interlocked.Exchange(ref _posted, 1) == 1) return;
            ui.Post(() =>
            {
                Volatile.Write(ref _posted, 0);
                show(Volatile.Read(ref _latest));
            });
        }
    }
}
