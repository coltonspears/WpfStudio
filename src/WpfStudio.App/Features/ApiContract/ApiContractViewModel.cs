using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Contract;
using WpfStudio.Api.Models;
using WpfStudio.Core;
using WpfStudio.Core.IO;

namespace WpfStudio.App.Features.ApiContract;

/// <summary>What the overlay needs from the shell.</summary>
public interface IApiContractHost
{
    /// <summary>The open solution or project; null when none is open.</summary>
    string? WorkspacePath { get; }
    CancellationToken Lifetime { get; }
    /// <summary>An open-file dialog for a description; null when the user cancels.</summary>
    Task<string?> PickDescriptionAsync(string? initialFolder);
    /// <summary>A save-file dialog; null when the user cancels.</summary>
    Task<string?> PickSavePathAsync(string title, string filter, string suggestedFileName);
    /// <summary>The overlay opened or closed, so the designer's native preview can step aside.</summary>
    void OverlayChanged(bool open);
    void ReportStatus(string status);
}

/// <summary>The last choices made for a collection, kept per solution in the profile. Whether to send changing requests is never kept.</summary>
public sealed record ApiContractChoice(string CollectionId, ApiContractDescriptionKind DescriptionKind, string? DescriptionPath, string? EnvironmentId, bool SendNow);

/// <summary>Where the responses come from, as the dropdown offers it.</summary>
public sealed record ApiContractSourceChoice(string Text, bool Send)
{
    public override string ToString() => Text;
}

/// <summary>
/// Tools › Check API against OpenAPI…: a collection, a description and an environment chosen from dropdowns; each request's latest
/// response from the history, or one sent now; then every request with its outcome and findings, and the operations no request calls.
/// Nothing is typed: every value comes from a list or a file dialog.
/// </summary>
public sealed partial class ApiContractViewModel : ObservableObject
{
    /// <summary>How many collections' choices are kept for one solution.</summary>
    public const int MaxRememberedChoices = 100;
    private readonly IApiContractHost _host;
    private readonly ApiContractService _service;
    private readonly WorkspaceStateStore<ApiContractChoice> _store;
    private readonly string _noSolutionKey;
    private readonly List<ApiContractChoice> _choices = [];
    private readonly List<string> _browsed = [];
    private IReadOnlyList<string> _found = [];
    private string? _loadedFor;
    private bool _restoring;
    private CancellationTokenSource? _stop;

    internal ApiContractViewModel(IApiContractHost host, ApiContractService service, string dataDirectory)
    {
        _host = host;
        _service = service;
        _store = new WorkspaceStateStore<ApiContractChoice>("api-contract", dataDirectory);
        _noSolutionKey = Path.Combine(dataDirectory, "api-contract", "no-solution");
        SelectedSource = SourceChoices[0];
    }

    // ------------------------------------------------------------------ The choices

    public IReadOnlyList<ApiContractSourceChoice> SourceChoices { get; } =
        [new("Latest responses from history (sends nothing)", false), new("Send each request now", true)];

    public ObservableCollection<ApiCollection> Collections { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial ApiCollection? SelectedCollection { get; set; }

    /// <summary>The collection's imported description first, then the descriptions found under the solution's folder, then files chosen with Browse.</summary>
    public ObservableCollection<ApiContractDescriptionChoice> Descriptions { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial ApiContractDescriptionChoice? SelectedDescription { get; set; }

    /// <summary>The API client's environments, "No environment" first.</summary>
    public ObservableCollection<ApiEnvironment> Environments => _service.Client.Environments;

    [ObservableProperty]
    public partial ApiEnvironment? SelectedEnvironment { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSending))]
    public partial ApiContractSourceChoice SelectedSource { get; set; }

    /// <summary>Also send requests whose method can change data. Off each time the overlay opens.</summary>
    [ObservableProperty]
    public partial bool IncludeUnsafe { get; set; }

    public bool IsSending => SelectedSource.Send;
    public bool HasCollections => Collections.Count > 0;
    public bool HasDescriptions => Descriptions.Count > 0;

    partial void OnSelectedCollectionChanged(ApiCollection? value)
    {
        // Another collection starts from its own description: the one it was imported from comes first.
        RefreshDescriptions(null);
        if (value is null || _restoring) return;
        // The last choices made for this collection, when there are any.
        if (_choices.FirstOrDefault(choice => choice.CollectionId == value.Id) is { } remembered) Restore(remembered);
    }

    private void Restore(ApiContractChoice choice)
    {
        if (choice.DescriptionKind == ApiContractDescriptionKind.ImportedCopy)
            SelectedDescription = Descriptions.FirstOrDefault(candidate => candidate.Kind == ApiContractDescriptionKind.ImportedCopy) ?? SelectedDescription;
        else if (choice.DescriptionPath is { } path)
        {
            if (FindDescription(path) is null && File.Exists(path))
            {
                _browsed.Add(path);
                RefreshDescriptions(SelectedDescription);
            }
            SelectedDescription = FindDescription(path) ?? SelectedDescription;
        }
        if (choice.EnvironmentId is { } environmentId && Environments.FirstOrDefault(environment => environment.Id == environmentId) is { } environment) SelectedEnvironment = environment;
        SelectedSource = SourceChoices[choice.SendNow ? 1 : 0];
    }

    private ApiContractDescriptionChoice? FindDescription(string path) =>
        Descriptions.FirstOrDefault(candidate => candidate.Path is not null && string.Equals(candidate.Path, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

    /// <summary>Lists the collection's descriptions again and chooses <paramref name="previous"/> when it is still listed, else the first.</summary>
    private void RefreshDescriptions(ApiContractDescriptionChoice? previous)
    {
        Descriptions.Clear();
        if (SelectedCollection is { } collection && ApiContractService.Imported(collection) is { } imported) Descriptions.Add(imported);
        var folder = SolutionFolder;
        foreach (var path in _found.Concat(_browsed))
        {
            if (FindDescription(path) is not null) continue;
            var text = folder is not null && IsUnder(path, folder) ? Path.GetRelativePath(folder, path) : Path.GetFileName(path);
            Descriptions.Add(new ApiContractDescriptionChoice(text, ApiContractDescriptionKind.File, path));
        }
        OnPropertyChanged(nameof(HasDescriptions));
        SelectedDescription = (previous is null ? null : Descriptions.FirstOrDefault(candidate => candidate.Kind == previous.Kind && candidate.Path == previous.Path)) ?? Descriptions.FirstOrDefault();
    }

    private string? SolutionFolder => _host.WorkspacePath is { Length: > 0 } path ? Directory.Exists(path) ? path : Path.GetDirectoryName(path) : null;

    private static bool IsUnder(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // ------------------------------------------------------------------ The overlay

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => _host.OverlayChanged(value);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(CancelCommand), nameof(BrowseCommand), nameof(ExportMarkdownCommand), nameof(ExportJsonCommand))]
    public partial bool IsChecking { get; set; }

    public bool CanEdit => !IsChecking;

    /// <summary>Why the check could not run, or what went wrong saving it.</summary>
    [ObservableProperty]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>"Checking 3 of 12: Get pet" while a check goes on.</summary>
    [ObservableProperty]
    public partial string Progress { get; set; } = "";

    /// <summary>Opens the overlay with the API client's collections and environments as they are now, and the solution's descriptions.</summary>
    [RelayCommand]
    public async Task OpenAsync()
    {
        IsOpen = true;
        IncludeUnsafe = false;
        await _service.Client.InitializeAsync();
        var key = _host.WorkspacePath ?? _noSolutionKey;
        if (!string.Equals(_loadedFor, key, StringComparison.OrdinalIgnoreCase))
        {
            _choices.Clear();
            _browsed.Clear();
            _choices.AddRange(await _store.LoadAsync(key, _host.Lifetime));
            _loadedFor = key;
        }
        try
        {
            _found = await ApiContractService.FindDescriptionsAsync(SolutionFolder, _host.Lifetime);
        }
        catch (OperationCanceledException)
        {
            _found = [];
        }
        if (!IsChecking) RefreshChoices();
    }

    [RelayCommand]
    private void Close()
    {
        // A check does not go on behind a closed overlay.
        _stop?.Cancel();
        IsOpen = false;
    }

    private void RefreshChoices()
    {
        var collectionId = SelectedCollection?.Id;
        var description = SelectedDescription;
        var environmentId = SelectedEnvironment?.Id;
        Collections.Clear();
        foreach (var collection in _service.Client.Collections) Collections.Add(collection);
        OnPropertyChanged(nameof(HasCollections));
        SelectedEnvironment = Environments.FirstOrDefault(environment => environmentId is not null && environment.Id == environmentId) ?? _service.Client.ActiveEnvironment;
        // Chosen again even when it stays the same: its description may have been imported or removed since. The choices kept
        // for it are put back only the first time, so a reopened overlay shows what was chosen in it last.
        _restoring = collectionId is not null;
        SelectedCollection = null;
        SelectedCollection = Collections.FirstOrDefault(collection => collection.Id == collectionId) ?? Collections.FirstOrDefault();
        if (_restoring && SelectedCollection?.Id == collectionId) RefreshDescriptions(description);
        _restoring = false;
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task BrowseAsync()
    {
        var path = await _host.PickDescriptionAsync(SolutionFolder);
        if (path is null) return;
        if (!ApiContractDiscovery.HasDescriptionExtension(path))
        {
            Error = $"{Path.GetFileName(path)} is not a .json, .yaml or .yml file. An OpenAPI description is one of those.";
            return;
        }
        Error = null;
        if (FindDescription(path) is null)
        {
            _browsed.Add(path);
            RefreshDescriptions(SelectedDescription);
        }
        SelectedDescription = FindDescription(path);
    }

    // ------------------------------------------------------------------ Checking

    private bool CanCheck() => !IsChecking && SelectedCollection is not null && SelectedDescription is not null;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        if (IsChecking || SelectedCollection is not { } collection || SelectedDescription is not { } description) return;
        Error = null;
        Status = "";
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        _stop = stop;
        IsChecking = true;
        Progress = "Reading " + description.Text + "…";
        try
        {
            var document = await _service.LoadAsync(collection, description, stop.Token);
            var environment = SelectedEnvironment is { Id.Length: > 0 } chosen ? chosen : null;
            var progress = new Progress<ApiContractProgress>(step => Progress = step.Current is null ? $"Checked {step.Done} of {step.Total} requests" : $"Checking {step.Done + 1} of {step.Total}: {step.Current}");
            var report = await _service.CheckAsync(document, collection, environment, IsSending, IncludeUnsafe, progress, stop.Token);
            Show(report);
            _host.ReportStatus("API contract check: " + report.Summary);
            await RememberAsync(new ApiContractChoice(collection.Id, description.Kind, description.Path, SelectedEnvironment?.Id, IsSending));
        }
        catch (InvalidOperationException exception)
        {
            Error = exception.Message;
        }
        catch (OperationCanceledException)
        {
            Status = "The check was cancelled.";
        }
        finally
        {
            _stop = null;
            IsChecking = false;
            Progress = "";
        }
    }

    private bool CanCancel() => IsChecking;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _stop?.Cancel();

    private async Task RememberAsync(ApiContractChoice choice)
    {
        _choices.RemoveAll(existing => existing.CollectionId == choice.CollectionId);
        _choices.Insert(0, choice);
        if (_choices.Count > MaxRememberedChoices) _choices.RemoveRange(MaxRememberedChoices, _choices.Count - MaxRememberedChoices);
        // Not being able to remember the choices does not spoil the check.
        try
        {
            await _store.SaveAsync(_loadedFor ?? _noSolutionKey, _choices, _host.Lifetime);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException) { }
    }

    // ------------------------------------------------------------------ Results

    /// <summary>The last check; null until one has run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    [NotifyCanExecuteChangedFor(nameof(ExportMarkdownCommand), nameof(ExportJsonCommand))]
    public partial ApiContractReport? Report { get; set; }

    public bool HasReport => Report is not null;
    /// <summary>Every request of the last check, whatever the filters show.</summary>
    public IReadOnlyList<ApiContractResultRow> AllRows { get; private set; } = [];
    /// <summary>The requests the filter chips let through.</summary>
    public ObservableCollection<ApiContractResultRow> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedRow))]
    public partial ApiContractResultRow? SelectedRow { get; set; }

    public bool HasSelectedRow => SelectedRow is not null;
    public IReadOnlyList<ApiContractOperationInfo> NotCalled => Report?.NotCalled ?? [];
    /// <summary>A check ran and every documented operation is called by some request.</summary>
    public bool AllCalled => Report is { NotCalled.Count: 0 };
    public IReadOnlyList<string> Problems => Report?.Problems ?? [];
    public bool HasProblems => Problems.Count > 0;

    [ObservableProperty]
    public partial bool ShowErrors { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowWarnings { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowPassed { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowNotCalled { get; set; } = true;

    partial void OnShowErrorsChanged(bool value) => Filter();
    partial void OnShowWarningsChanged(bool value) => Filter();
    partial void OnShowPassedChanged(bool value) => Filter();

    public string ErrorsText => $"Errors ({Report?.Failed ?? 0})";
    public string WarningsText => $"Warnings ({(Report?.WithWarnings ?? 0) + (Report?.NotChecked ?? 0)})";
    public string PassedText => $"Passed ({Report?.Passed ?? 0})";
    public string NotCalledText => $"Not called ({Report?.NotCalled.Count ?? 0})";
    public bool HasNoVisibleRows => HasReport && Rows.Count == 0;

    private void Show(ApiContractReport report)
    {
        Report = report;
        AllRows = [.. report.Results.Select(result => new ApiContractResultRow(result))];
        OnPropertyChanged(nameof(AllRows));
        OnPropertyChanged(nameof(NotCalled));
        OnPropertyChanged(nameof(AllCalled));
        OnPropertyChanged(nameof(Problems));
        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(ErrorsText));
        OnPropertyChanged(nameof(WarningsText));
        OnPropertyChanged(nameof(PassedText));
        OnPropertyChanged(nameof(NotCalledText));
        Filter();
        // The first request that needs a look, so its findings show at once.
        SelectedRow = Rows.FirstOrDefault(row => row.Outcome == ApiContractOutcome.Failed) ?? Rows.FirstOrDefault(row => row.Outcome != ApiContractOutcome.Passed) ?? Rows.FirstOrDefault();
    }

    private void Filter()
    {
        var selected = SelectedRow;
        Rows.Clear();
        foreach (var row in AllRows.Where(row => row.Outcome switch
        {
            ApiContractOutcome.Failed => ShowErrors,
            ApiContractOutcome.Passed => ShowPassed,
            _ => ShowWarnings,
        })) Rows.Add(row);
        SelectedRow = selected is not null && Rows.Contains(selected) ? selected : Rows.FirstOrDefault();
        OnPropertyChanged(nameof(HasNoVisibleRows));
    }

    // ------------------------------------------------------------------ Exports

    private bool CanExport() => !IsChecking && Report is not null;

    [RelayCommand(CanExecute = nameof(CanExport))]
    private Task ExportMarkdownAsync() => ExportAsync("Save the API contract check as Markdown", "Markdown (*.md)|*.md", ".md", ApiContractExport.ToMarkdown);

    [RelayCommand(CanExecute = nameof(CanExport))]
    private Task ExportJsonAsync() => ExportAsync("Save the API contract check as JSON", "JSON (*.json)|*.json", ".json", ApiContractExport.ToJson);

    private async Task ExportAsync(string title, string filter, string extension, Func<ApiContractReport, string> write)
    {
        if (Report is not { } report) return;
        var name = string.Concat((report.Collection + " contract check").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + extension;
        var path = await _host.PickSavePathAsync(title, filter, name);
        if (path is null) return;
        try
        {
            await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes(write(report)));
            Status = "Saved the check to " + path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Error = "The check could not be saved: " + exception.Message;
        }
    }
}

/// <summary>One request of a check as the list shows it: plain text for the bindings.</summary>
public sealed class ApiContractResultRow(ApiContractRequestResult result)
{
    public ApiContractRequestResult Result => result;
    public string Name { get; } = result.Folder.Length > 0 ? result.Folder + " / " + result.Name : result.Name;
    public string Method => result.Method;
    public string Url => result.Url;
    public string Operation { get; } = result.Operation is { } operation ? operation.Label + (operation.Summary is { Length: > 0 } summary ? " · " + summary : "") : "Not in the description";
    public string Status { get; } = result.StatusCode is { } status ? status.ToString(System.Globalization.CultureInfo.InvariantCulture) : "–";
    public ApiContractOutcome Outcome => result.Outcome;
    public string OutcomeText => ApiContractExport.OutcomeText(result.Outcome);

    /// <summary>The icon beside the request: a check, a warning, an error, or information for one not checked.</summary>
    public string Glyph => result.Outcome switch
    {
        ApiContractOutcome.Passed => "Check",
        ApiContractOutcome.Warning => "Warning",
        ApiContractOutcome.Failed => "Error",
        _ => "Info",
    };

    public string FindingCount => result.FindingCount == 0 ? "" : result.FindingCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public IReadOnlyList<ApiContractFindingLine> Findings { get; } = [.. result.Findings.Select(finding => new ApiContractFindingLine(finding))];
    public bool HasFindings => Findings.Count > 0;
    public string? NotChecked => result.NotChecked;
    public string Omitted => result.FindingsOmitted > 0 ? $"{result.FindingsOmitted} more findings are not listed." : "";
    public string Received => result.ReceivedAt is { } received ? "Response received " + received.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) : "";
}

/// <summary>One finding as the list shows it.</summary>
public sealed class ApiContractFindingLine(ApiContractFinding finding)
{
    public string Where => finding.Where;
    public string Rule => finding.Rule;
    public string Expected => finding.Expected;
    public string Actual => finding.Actual;
    public bool IsError => finding.Severity == ApiContractSeverity.Error;
    public string Severity => IsError ? "Error" : "Warning";
}
