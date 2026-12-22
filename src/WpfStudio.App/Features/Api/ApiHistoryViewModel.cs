using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.History;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>One kept response in a request's History list.</summary>
public sealed partial class ApiHistoryEntryViewModel(ResponseRecord record) : ObservableObject
{
    public ResponseRecord Record { get; } = record;
    public string Id => Record.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial bool IsExample { get; set; } = record.IsExample;

    public string StatusText => $"{Record.StatusCode} {Record.ReasonPhrase}".Trim();
    public string Tone => Record.StatusCode switch { >= 200 and < 300 => "Success", >= 300 and < 400 => "Redirect", >= 400 and < 500 => "ClientError", >= 500 => "ServerError", _ => "Error" };
    public string When => Record.ReceivedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    public string Detail => Record.ElapsedMilliseconds.ToString("N0", CultureInfo.CurrentCulture) + " ms · " + ApiResponseViewModel.FormatSize(Record.SizeBytes);
    /// <summary>How the entry reads in the Compare with list.</summary>
    public string Label => (IsExample ? "Example · " : "") + StatusText + " · " + When;
    public string ToolTip => Record.Request.Method + " " + Record.Request.Url + (Record.BodyNote is { } note ? Environment.NewLine + note : "");
}

/// <summary>
/// A request's kept responses: the last <see cref="ResponseHistory.DefaultLimit"/> and the ones saved as examples. One
/// can be looked at or compared with another; after each send the new response is compared with the newest example, so
/// a change in what an endpoint answers shows without writing a test. Saved requests keep their history on disk, per
/// solution; a request not saved to a collection keeps it while its tab is open.
/// </summary>
public sealed partial class ApiHistoryViewModel : ObservableObject
{
    private readonly ApiClientViewModel _owner;
    private readonly ApiRequestTabViewModel _tab;
    private ResponseHistoryFile _file = new();
    private Task? _loading;
    private string? _loadedFor;
    private ResponseHistoryStore? _loadedFrom;

    internal ApiHistoryViewModel(ApiClientViewModel owner, ApiRequestTabViewModel tab)
    {
        _owner = owner;
        _tab = tab;
    }

    public ObservableCollection<ApiHistoryEntryViewModel> Entries { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompareChoices))]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(ViewText))]
    [NotifyPropertyChangedFor(nameof(ViewLanguage))]
    [NotifyPropertyChangedFor(nameof(DiffFileName))]
    public partial ApiHistoryEntryViewModel? Selected { get; set; }

    /// <summary>The entry the selected one is compared with; null shows the selected one alone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsComparing))]
    public partial ApiHistoryEntryViewModel? CompareWith { get; set; }

    [ObservableProperty]
    public partial string? DiffBefore { get; set; }

    [ObservableProperty]
    public partial string? DiffAfter { get; set; }

    /// <summary>Shown instead of a diff when the two are the same.</summary>
    [ObservableProperty]
    public partial string? DiffMessage { get; set; }

    [ObservableProperty]
    public partial string DiffSummary { get; set; } = "";

    /// <summary>"Same as the example" or what differs, after a send; empty when the request has no example.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVerdict))]
    public partial string ExampleVerdict { get; set; } = "";

    [ObservableProperty]
    public partial string ExampleTone { get; set; } = "Success";

    public bool HasEntries => Entries.Count > 0;
    public bool HasSelection => Selected is not null;
    public bool IsComparing => CompareWith is not null;
    public bool HasVerdict => ExampleVerdict.Length > 0;
    public bool IsDraft => _tab.SavedRequestId is null;
    /// <summary>"12" beside the History section.</summary>
    public string CountLabel => Entries.Count == 0 ? "" : Entries.Count.ToString(CultureInfo.CurrentCulture);

    public string Summary => Entries.Count == 0
        ? IsDraft ? "Responses to this request are listed here while its tab is open. Save it to a collection to keep them." : "Responses to this request are listed here, the last 20 and the ones saved as examples."
        : $"{Entries.Count} kept, {Entries.Count(entry => entry.IsExample)} saved as examples." + (IsDraft ? " Save the request to keep them after its tab closes." : "");

    public IReadOnlyList<ApiHistoryEntryViewModel> CompareChoices => Entries.Where(entry => !ReferenceEquals(entry, Selected)).ToList();
    /// <summary>The selected response as the comparison reads it: the body indented, then status and headers.</summary>
    public string ViewText => Selected is null ? "" : ResponseComparison.Text(Selected.Record);

    public string ViewLanguage => Selected?.Record.MediaType switch
    {
        { } type when type.Contains("json", StringComparison.OrdinalIgnoreCase) => "json",
        { } type when type.Contains("xml", StringComparison.OrdinalIgnoreCase) || type.Contains("html", StringComparison.OrdinalIgnoreCase) => "xml",
        _ => "text",
    };

    /// <summary>For the diff's highlighting.</summary>
    public string DiffFileName => ViewLanguage switch { "json" => "response.json", "xml" => "response.xml", _ => "response.txt" };

    /// <summary>Reads the request's history the first time it is wanted, and again after the solution or the saved request changed.</summary>
    internal Task EnsureLoadedAsync()
    {
        var store = _owner.ResponseHistory;
        var key = _tab.SavedRequestId;
        // A load that failed is tried again rather than failing every later send.
        if (_loading is { IsFaulted: false } && key == _loadedFor && ReferenceEquals(store, _loadedFrom)) return _loading;
        var previous = _file;
        _loadedFor = key;
        _loadedFrom = store;
        return _loading = LoadAsync(store, key, previous);
    }

    private async Task LoadAsync(ResponseHistoryStore store, string? key, ResponseHistoryFile previous)
    {
        ResponseHistoryFile file;
        if (key is null) file = previous.RequestId.Length == 0 ? previous : new ResponseHistoryFile();
        else
        {
            try
            {
                file = await store.LoadAsync(key, _owner.Lifetime);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            // A request just saved for the first time takes the responses its tab received before.
            if (previous.RequestId.Length == 0 && previous.Entries.Count > 0 && file.Entries.Count == 0)
            {
                file.Entries.AddRange(previous.Entries);
                await SaveAsync(file, store);
            }
        }
        if (key != _loadedFor || !ReferenceEquals(store, _loadedFrom)) return;
        _file = file;
        Rebuild();
    }

    /// <summary>The solution changed, or the tab now edits another saved request: the history is read again when next wanted.</summary>
    internal void Reset()
    {
        _loading = null;
        if (Entries.Count > 0 || _tab.ResponseSection == ApiRequestTabViewModel.HistorySection) EnsureLoadedAsync().Forget(fault => _owner.Report("Response history could not be read: " + fault.Message));
        OnPropertyChanged(nameof(Summary));
    }

    /// <summary>Keeps a response the request received and compares it with the newest example.</summary>
    internal async Task RecordAsync(ApiResponse response, ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, Func<string, string> redact)
    {
        await EnsureLoadedAsync();
        var record = await Task.Run(() => ResponseHistory.Record(response, request, collection, environment, redact), _owner.Lifetime);
        ResponseHistory.Add(_file, record);
        Rebuild();
        Selected = Entries.FirstOrDefault();
        await SaveAsync(_file, _owner.ResponseHistory);
        if (ResponseHistory.LatestExample(_file) is { } example && !ReferenceEquals(example, record))
        {
            var diff = await Task.Run(() => ResponseComparison.Compare(example, record), _owner.Lifetime);
            ExampleVerdict = diff.Same ? "Same as the example" : "Differs from the example: " + string.Join(", ", diff.Differences);
            ExampleTone = diff.Same ? "Success" : "ServerError";
        }
        else ExampleVerdict = "";
    }

    internal void ClearVerdict() => ExampleVerdict = "";

    private async Task SaveAsync(ResponseHistoryFile file, ResponseHistoryStore store)
    {
        if (_tab.SavedRequestId is not { } key) return;
        file.RequestId = key;
        try
        {
            await store.SaveAsync(file, _owner.Lifetime);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _owner.Report("Response history could not be saved: " + exception.Message);
        }
        catch (OperationCanceledException) { }
    }

    private void Rebuild()
    {
        var selected = Selected?.Id;
        var compared = CompareWith?.Id;
        Entries.Clear();
        foreach (var record in _file.Entries) Entries.Add(new ApiHistoryEntryViewModel(record));
        Selected = Entries.FirstOrDefault(entry => entry.Id == selected) ?? Entries.FirstOrDefault();
        CompareWith = Entries.FirstOrDefault(entry => entry.Id == compared && !ReferenceEquals(entry, Selected));
        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(CountLabel));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(CompareChoices));
        UpdateDiff();
    }

    partial void OnSelectedChanged(ApiHistoryEntryViewModel? value)
    {
        if (value is not null && ReferenceEquals(value, CompareWith)) CompareWith = null;
        UpdateDiff();
    }

    partial void OnCompareWithChanged(ApiHistoryEntryViewModel? value) => UpdateDiff();

    private void UpdateDiff()
    {
        if (Selected is not { } after || CompareWith is not { } before)
        {
            DiffBefore = DiffAfter = DiffMessage = null;
            DiffSummary = "";
            return;
        }
        var diff = ResponseComparison.Compare(before.Record, after.Record);
        DiffBefore = diff.Before;
        DiffAfter = diff.After;
        DiffMessage = diff.Same ? "The two responses are the same. Headers that change on every response, such as Date, are not compared." : null;
        DiffSummary = diff.Same ? "Same" : "Differs: " + string.Join(", ", diff.Differences);
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Shows the newest response next to the newest example.</summary>
    [RelayCommand]
    private async Task CompareWithExampleAsync()
    {
        await EnsureLoadedAsync();
        _tab.ResponseSection = ApiRequestTabViewModel.HistorySection;
        var example = Entries.FirstOrDefault(entry => entry.IsExample);
        if (example is null)
        {
            _owner.Report("This request has no example yet. Choose a response under History and save it as an example.");
            return;
        }
        var latest = Entries.FirstOrDefault(entry => !entry.IsExample) ?? Entries.FirstOrDefault(entry => !ReferenceEquals(entry, example));
        if (latest is null)
        {
            Selected = example;
            _owner.Report("Send the request to compare its response with the example.");
            return;
        }
        Selected = latest;
        CompareWith = example;
    }

    [RelayCommand]
    private async Task SaveAsExampleAsync(ApiHistoryEntryViewModel? entry)
    {
        entry ??= Selected;
        if (entry is null) return;
        if (!ResponseHistory.Pin(_file, entry.Id))
        {
            _owner.Report($"A request keeps up to {ResponseHistory.MaxExamples} examples. Remove one first.");
            return;
        }
        entry.IsExample = true;
        await SaveAsync(_file, _owner.ResponseHistory);
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(CompareChoices));
        _owner.Report(IsDraft ? "Saved as an example. Save the request to a collection to keep it." : "Saved as an example: it is kept, and each new response is compared with it.");
    }

    [RelayCommand]
    private async Task RemoveExampleAsync(ApiHistoryEntryViewModel? entry)
    {
        entry ??= Selected;
        if (entry is null || !ResponseHistory.Unpin(_file, entry.Id)) return;
        await SaveAsync(_file, _owner.ResponseHistory);
        Rebuild();
    }

    [RelayCommand]
    private void StopComparing() => CompareWith = null;

    [RelayCommand]
    internal async Task ClearAsync()
    {
        if (!await _owner.ConfirmAsync("Clear response history", "Forget every response kept for this request, examples included?")) return;
        await ForgetAsync();
    }

    /// <summary>Forgets every kept response without asking; the sidebar's menu asks first.</summary>
    internal async Task ForgetAsync()
    {
        _file = new ResponseHistoryFile { RequestId = _file.RequestId };
        ExampleVerdict = "";
        Rebuild();
        if (_tab.SavedRequestId is { } key)
        {
            try
            {
                await _owner.ResponseHistory.DeleteAsync(key, _owner.Lifetime);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _owner.Report("Response history could not be cleared: " + exception.Message);
            }
            catch (OperationCanceledException) { }
        }
    }
}
