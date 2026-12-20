using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Imaging.SnapshotCompare;

namespace WpfStudio.App.Features.Snapshots;

/// <summary>A place snapshots can be kept, as the dropdown names it.</summary>
public sealed record ViewSnapshotLocationChoice(SnapshotLocation Value, string Label, string Description);

/// <summary>
/// The view snapshots overlay: the results of Compare all or of one comparison from the designer on the left, the
/// selected result on the right as the approved and current pictures side by side or with the differences
/// highlighted. Also answers the designer's Approve snapshot. Nothing here runs until one of those is asked for.
/// </summary>
public sealed partial class ViewSnapshotsViewModel : ObservableObject
{
    private readonly IViewSnapshotHost _host;
    private readonly IUiDispatcher _dispatcher;
    private CancellationTokenSource? _run;
    private CancellationTokenSource? _pictures;
    private long _runId;
    private int _planned;
    private string? _locationWorkspace;
    private bool _loadingLocation;

    public ViewSnapshotsViewModel(IViewSnapshotHost host, IUiDispatcher dispatcher, Func<IViewSnapshotRenderer> renderers)
    {
        _host = host;
        _dispatcher = dispatcher;
        Service = new(host, renderers);
    }

    public ViewSnapshotService Service { get; }
    public ObservableCollection<ViewSnapshotItem> Items { get; } = [];

    public IReadOnlyList<ViewSnapshotLocationChoice> Locations { get; } =
    [
        new(SnapshotLocation.ProjectFolder, "Project folder", "Snapshots folder in each project, to commit with it"),
        new(SnapshotLocation.SolutionFolder, "Solution folder", "One Snapshots folder beside the solution, a subfolder per project"),
        new(SnapshotLocation.DataFolder, "This computer only", "The WpfStudio data folder; never in the repository"),
    ];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = "View snapshots";

    [ObservableProperty]
    public partial string Subtitle { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand), nameof(CompareAllCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string ProgressText { get; set; } = "";

    [ObservableProperty]
    public partial int Completed { get; set; }

    [ObservableProperty]
    public partial int Planned { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApproveSelectedCommand), nameof(OpenXamlCommand))]
    public partial ViewSnapshotItem? SelectedItem { get; set; }

    [ObservableProperty]
    public partial BitmapSource? ApprovedImage { get; set; }

    [ObservableProperty]
    public partial BitmapSource? CurrentImage { get; set; }

    [ObservableProperty]
    public partial BitmapSource? DifferencesImage { get; set; }

    [ObservableProperty]
    public partial string ViewerMessage { get; set; } = "Select a result to see the approved and current pictures.";

    [ObservableProperty]
    public partial bool IsLoadingPictures { get; set; }

    /// <summary>0: side by side; 1: differences highlighted.</summary>
    [ObservableProperty]
    public partial int ViewerTab { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocationDescription))]
    public partial SnapshotLocation Location { get; set; } = SnapshotLocation.ProjectFolder;

    public string LocationDescription => Locations.First(choice => choice.Value == Location).Description;
    public bool IsEmpty => Items.Count == 0;
    public string EmptyText => IsRunning ? "Looking for approved snapshots…" : "No results. Approve a snapshot from the designer, then compare.";

    partial void OnIsOpenChanged(bool value) => _host.SnapshotOverlayChanged(value);
    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(EmptyText));

    partial void OnLocationChanged(SnapshotLocation value)
    {
        Service.Location = value;
        if (_loadingLocation || _host.WorkspacePath is not { } workspace) return;
        _host.SaveSnapshotLocationAsync(workspace, value, _host.Lifetime).Forget(fault => _host.ReportStatus(fault.Message));
        if (IsRunning) _run?.Cancel();
        ClearResults();
        Subtitle = "Snapshots are now kept in the " + Locations.First(choice => choice.Value == value).Label.ToLowerInvariant()
            + ". Pictures already approved elsewhere were not moved. Compare all again to use the new place.";
    }

    partial void OnSelectedItemChanged(ViewSnapshotItem? value) => LoadPicturesAsync(value).Forget(fault => ViewerMessage = fault.Message);

    /// <summary>The open workspace's choice of where snapshots are kept, read once per workspace.</summary>
    private async Task EnsureLocationAsync()
    {
        if (_host.WorkspacePath is not { } workspace || string.Equals(workspace, _locationWorkspace, StringComparison.OrdinalIgnoreCase)) return;
        var location = await _host.LoadSnapshotLocationAsync(workspace, _host.Lifetime);
        _locationWorkspace = workspace;
        _loadingLocation = true;
        try
        {
            Location = location;
            Service.Location = location;
        }
        finally
        {
            _loadingLocation = false;
        }
    }

    /// <summary>WPF › Compare all view snapshots…: renders every view that has approved snapshots and lists what changed.</summary>
    [RelayCommand(CanExecute = nameof(CanCompareAll))]
    public async Task CompareAllAsync()
    {
        if (IsRunning) return;
        if (_host.WorkspacePath is null)
        {
            _host.ReportStatus("Open a solution to compare its view snapshots");
            return;
        }
        // Clearing ends any earlier run and moves the run number on; this run's number is taken after that, so its
        // results, progress and end are the ones shown, and an earlier run's late results are dropped.
        ClearResults();
        long id = _runId;
        var run = _run = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        Title = "Compare all view snapshots";
        Subtitle = "Rendering each view that has approved snapshots, " + Service.MaxConcurrentRenders + " at a time…";
        // Running from here on, before the first wait, so a second Compare all started meanwhile does nothing.
        IsOpen = true;
        IsRunning = true;
        bool cancelled = false;
        string? failure = null;
        try
        {
            await EnsureLocationAsync();
            // Taken on the UI thread: the comparison itself runs on pool threads.
            var projects = _host.SnapshotProjects();
            var openTexts = _host.OpenXamlTexts();
            await Service.CompareAllAsync(projects, openTexts, planned => _dispatcher.Post(() =>
            {
                if (id == _runId)
                {
                    _planned = planned;
                    Planned = planned;
                    UpdateProgress();
                }
            }),
                check => _dispatcher.Post(() => Report(id, check)), run.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (Exception exception)
        {
            // Reading an index or a project folder failed outside any one view: say so where the run is shown.
            failure = "Compare all stopped: " + exception.Message;
        }
        finally
        {
            // Every worker has ended: nothing uses this run's cancellation any more.
            if (ReferenceEquals(_run, run)) _run = null;
            run.Dispose();
            // Queued behind the results still on their way to this thread.
            _dispatcher.Post(() => Finish(id, cancelled, failure));
        }
    }

    private bool CanCompareAll() => !IsRunning;

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel() => _run?.Cancel();

    private void Report(long id, ViewSnapshotCheck check)
    {
        if (id != _runId) return;
        var item = new ViewSnapshotItem(check);
        int index = 0;
        while (index < Items.Count && Compare(Items[index], item) <= 0) index++;
        Items.Insert(index, item);
        OnPropertyChanged(nameof(IsEmpty));
        Completed++;
        UpdateProgress();
    }

    private static int Compare(ViewSnapshotItem first, ViewSnapshotItem second)
    {
        int order = first.Order.CompareTo(second.Order);
        if (order == 0) order = string.Compare(first.View, second.View, StringComparison.OrdinalIgnoreCase);
        if (order == 0) order = string.CompareOrdinal(first.Scenario, second.Scenario);
        return order;
    }

    private void UpdateProgress() => ProgressText = Planned == 0 ? "" : $"Compared {Completed} of {Planned}";

    private void Finish(long id, bool cancelled, string? failure)
    {
        if (id != _runId) return;
        IsRunning = false;
        int changed = Items.Count(item => item.Status == SnapshotStatus.Changed), added = Items.Count(item => item.Status == SnapshotStatus.New),
            missing = Items.Count(item => item.Status == SnapshotStatus.Missing), failed = Items.Count(item => item.Status == SnapshotStatus.Failed);
        string prefix = failure is not null ? failure + " " : cancelled ? $"Cancelled after {Completed} of {_planned}. " : "";
        Subtitle = failure is null && !cancelled && Items.Count == 0 ? "No approved snapshots yet. Open a view in the designer and choose Approve snapshot."
            : prefix + $"{Items.Count} compared: {changed} changed, {added} new, {missing} missing, {failed} failed.";
        ProgressText = "";
        _host.ReportStatus(Subtitle);
        SelectedItem ??= Items.FirstOrDefault();
    }

    /// <summary>Empties the list and ends a Compare all that is still running: its late results carry an older run number and are dropped.</summary>
    private void ClearResults()
    {
        _run?.Cancel();
        _run = null;
        _runId++;
        SelectedItem = null;
        Items.Clear();
        OnPropertyChanged(nameof(IsEmpty));
        Completed = 0;
        Planned = 0;
        _planned = 0;
        ProgressText = "";
        IsRunning = false;
    }

    /// <summary>The designer's Approve snapshot: renders the view as the designer is set up and keeps it, asking first before replacing a different approved picture.</summary>
    public async Task<string> ApproveFromDesignerAsync(ViewSnapshotSource source)
    {
        if (IsRunning) return "Compare all is running. Wait for it or cancel it, then approve.";
        await EnsureLocationAsync();
        var token = _host.Lifetime;
        ViewSnapshotCheck check;
        await using (var renderer = Service.CreateRenderer()) check = await Service.CheckAsync(source, renderer, asApproved: false, token);
        string name = Describe(check);
        switch (check.Status)
        {
            case SnapshotStatus.Failed:
                return $"{name} could not be approved: {check.Outcome.Message}";
            case SnapshotStatus.Unchanged:
                return $"{name} already matches its approved snapshot. Nothing was written.";
            case SnapshotStatus.Changed when !await _host.ConfirmAsync("Replace the approved snapshot?",
                $"{name} no longer looks like its approved snapshot ({check.Outcome.Message}). Approving keeps the new look as the one to compare with."):
                return "Approval cancelled. The approved snapshot is unchanged.";
        }
        var entry = await Service.ApproveAsync(check, token);
        return $"Approved {name}: {Path.Combine(check.Store.Folder, entry.File.Replace('/', Path.DirectorySeparatorChar))}";
    }

    /// <summary>The designer's Compare with snapshot: renders the view as it was approved and shows the result here.</summary>
    public async Task<string> CompareFromDesignerAsync(ViewSnapshotSource source)
    {
        if (IsRunning) return "Compare all is running. Wait for it or cancel it, then compare.";
        await EnsureLocationAsync();
        ViewSnapshotCheck check;
        await using (var renderer = Service.CreateRenderer()) check = await Service.CheckAsync(source, renderer, asApproved: true, _host.Lifetime);
        string name = Describe(check);
        if (check.Entry is null && check.Status is SnapshotStatus.New) return $"{name} has no approved snapshot yet. Choose Approve snapshot first.";
        ClearResults();
        var item = new ViewSnapshotItem(check);
        Items.Add(item);
        OnPropertyChanged(nameof(IsEmpty));
        Title = "Compare with snapshot";
        Subtitle = $"{name}: {check.Outcome.Message}";
        IsOpen = true;
        SelectedItem = item;
        return Subtitle;
    }

    private static string Describe(ViewSnapshotCheck check) => $"{Path.GetFileName(check.View)} · {check.Scenario}";

    private bool CanApproveSelected() => SelectedItem?.CanApprove == true;

    /// <summary>Approve as new snapshot: keeps the selected result's render as the approved look.</summary>
    [RelayCommand(CanExecute = nameof(CanApproveSelected))]
    private async Task ApproveSelectedAsync()
    {
        if (SelectedItem is not { CanApprove: true } item) return;
        SnapshotEntry entry;
        try
        {
            entry = await Service.ApproveAsync(item.Check, _host.Lifetime);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ViewerMessage = "The snapshot could not be written: " + exception.Message;
            return;
        }
        item.Update(item.Check with { Entry = entry, Outcome = new(SnapshotStatus.Unchanged, "Approved just now.") });
        ApproveSelectedCommand.NotifyCanExecuteChanged();
        _host.ReportStatus($"Approved {Describe(item.Check)}.");
        if (ReferenceEquals(SelectedItem, item)) await LoadPicturesAsync(item);
    }

    private bool CanOpenXaml() => SelectedItem is not null;

    [RelayCommand(CanExecute = nameof(CanOpenXaml))]
    private async Task OpenXamlAsync()
    {
        if (SelectedItem is not { } item) return;
        string path = item.Check.Source?.ViewPath ?? Path.Combine(item.Check.Project.Directory, item.View.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            ViewerMessage = "The view no longer exists: " + path;
            return;
        }
        IsOpen = false;
        await _host.OpenViewAsync(path);
    }

    [RelayCommand]
    private void OpenFolder()
    {
        string? folder = SelectedItem?.Folder;
        if (folder is null && _host.SnapshotProjects().FirstOrDefault() is { } project) folder = Service.StoreFor(project).Folder;
        if (folder is null) return;
        if (Directory.Exists(folder)) _host.RevealFolder(folder);
        else ViewerMessage = "Nothing has been approved there yet: " + folder;
    }

    [RelayCommand]
    private void Close()
    {
        if (IsRunning) _run?.Cancel();
        IsOpen = false;
    }

    /// <summary>Another workspace opened, or it closed: its results and its choice of place no longer apply. A reload of the same one changes nothing.</summary>
    public void WorkspaceChanged(string? workspacePath)
    {
        if (string.Equals(workspacePath, _locationWorkspace, StringComparison.OrdinalIgnoreCase) || _locationWorkspace is null && Items.Count == 0 && !IsRunning) return;
        _run?.Cancel();
        _locationWorkspace = null;
        ClearResults();
        IsOpen = false;
    }

    private async Task LoadPicturesAsync(ViewSnapshotItem? item)
    {
        _pictures?.Cancel();
        ApprovedImage = null;
        CurrentImage = null;
        DifferencesImage = null;
        if (item is null)
        {
            ViewerMessage = "Select a result to see the approved and current pictures.";
            IsLoadingPictures = false;
            return;
        }
        var cancellation = _pictures = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        IsLoadingPictures = true;
        ViewerMessage = item.Message;
        try
        {
            var check = item.Check;
            byte[]? approved = check.Entry is null ? null : await check.Store.ReadAsync(check.Entry, cancellation.Token);
            var pictures = await ViewSnapshotPictures.CreateAsync(approved, check.CurrentPng, Service.Options, cancellation.Token);
            if (!ReferenceEquals(_pictures, cancellation) || !ReferenceEquals(SelectedItem, item)) return;
            ApprovedImage = pictures.Approved;
            CurrentImage = pictures.Current;
            DifferencesImage = pictures.Differences;
            ViewerMessage = pictures.Problem ?? item.Message;
            if (pictures.Differences is null && ViewerTab == 1 && check.Status != SnapshotStatus.Changed) ViewerTab = 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (ReferenceEquals(_pictures, cancellation)) ViewerMessage = "The pictures could not be read: " + exception.Message;
        }
        finally
        {
            if (ReferenceEquals(_pictures, cancellation)) IsLoadingPictures = false;
        }
    }
}
