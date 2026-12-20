using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>A call or endpoint found in the solution, offered as a request.</summary>
public sealed partial class ApiCodeRequestItem(HttpCallEntry entry) : ObservableObject
{
    public HttpCallEntry Entry { get; } = entry;
    public string Method => Entry.Method;
    public string Url => Entry.Url;
    public string Name => Entry.Name;
    public string KindLabel => ApiCodeRequestsViewModel.Describe(Entry.Kind);
    public string Location => Path.GetFileName(Entry.Path) + ":" + Entry.Line;
    public string ToolTip => $"{KindLabel} in {Entry.ProjectName}{Environment.NewLine}{Entry.Path}:{Entry.Line}{Environment.NewLine}{Entry.Code}";

    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;
}

/// <summary>
/// "Find in solution": the HttpClient calls, Refit interfaces and ASP.NET Core endpoints of the open solution, read by
/// the language worker from the code as it is, edits included. Each can be opened as a request, gone to in the editor,
/// or added to a collection named after its project.
/// </summary>
public sealed partial class ApiCodeRequestsViewModel : ObservableObject
{
    public const int MaxResults = 2000;
    private readonly ApiClientViewModel _owner;
    private readonly Func<HttpCallSearchRequest, CancellationToken, Task<HttpCallSearchResult>>? _find;
    private bool _hasWorkspace;

    internal ApiCodeRequestsViewModel(ApiClientViewModel owner, Func<HttpCallSearchRequest, CancellationToken, Task<HttpCallSearchResult>>? find)
    {
        _owner = owner;
        _find = find;
    }

    public ObservableCollection<ApiCodeRequestItem> Results { get; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    public partial string Summary { get; set; } = "Find the calls your code makes and the endpoints it declares, ready to send.";

    [ObservableProperty]
    public partial ApiCodeRequestItem? Selected { get; set; }

    public bool HasResults => Results.Count > 0;
    public bool CanSearch => _find is not null && _hasWorkspace;

    internal static string Describe(HttpCallKind kind) => kind switch
    {
        HttpCallKind.ClientCall => "HttpClient call",
        HttpCallKind.ClientInterface => "Refit interface",
        HttpCallKind.ControllerAction => "Controller action",
        _ => "Minimal API",
    };

    internal void WorkspaceChanged(WorkspaceSnapshot? workspace)
    {
        FindCancelCommand.Execute(null);
        _hasWorkspace = workspace is not null;
        Results.Clear();
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(CanSearch));
        Summary = _hasWorkspace ? "Find the calls your code makes and the endpoints it declares, ready to send." : "Open a solution to find the HTTP calls and endpoints in its code.";
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task FindAsync(CancellationToken cancellationToken)
    {
        if (_find is null || !_hasWorkspace)
        {
            Summary = "Open a solution to find the HTTP calls and endpoints in its code.";
            return;
        }
        Summary = "Reading the solution's code…";
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _owner.Lifetime);
        HttpCallSearchResult result;
        try
        {
            result = await _find(new HttpCallSearchRequest(MaxResults), linked.Token);
        }
        catch (OperationCanceledException)
        {
            Summary = "Search stopped.";
            return;
        }
        catch (InvalidOperationException exception)
        {
            Summary = "The solution's code could not be read: " + exception.Message;
            return;
        }
        Results.Clear();
        foreach (var entry in result.Calls) Results.Add(new ApiCodeRequestItem(entry));
        ApplyFilter();
        OnPropertyChanged(nameof(HasResults));
        Summary = result.Status ?? (result.Calls.Count == 0
            ? "No HttpClient calls with a known address, Refit interfaces or ASP.NET Core endpoints were found."
            : $"{Count(result.Calls.Count)} in {result.Calls.Select(call => call.ProjectPath).Distinct(StringComparer.OrdinalIgnoreCase).Count()} project(s)" + (result.Truncated ? $", the first {MaxResults}" : "") + ". Double-click one to open it.");
    }

    private static string Count(int count) => count == 1 ? "1 call or endpoint" : count + " calls and endpoints";

    partial void OnFilterChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var filter = Filter.Trim();
        foreach (var item in Results)
            item.IsVisible = filter.Length == 0 || WpfStudio.Api.Streams.StreamFilter.Matches(filter, item.Method, item.Url, item.Name, item.KindLabel, item.Entry.ProjectName, item.Location);
    }

    /// <summary>Opens the call as a new request, not saved yet, that remembers where it was found.</summary>
    [RelayCommand]
    private void Open(ApiCodeRequestItem? item)
    {
        item ??= Selected;
        if (item is null) return;
        _owner.OpenFromCode(ToRequest(item.Entry));
    }

    [RelayCommand]
    private void GoToCode(ApiCodeRequestItem? item)
    {
        item ??= Selected;
        if (item is not null) _owner.OpenCode(item.Entry.Path, item.Entry.Line, item.Entry.Column);
    }

    /// <summary>Adds the item, or every result the filter shows, to collections named after their projects, skipping requests already there.</summary>
    [RelayCommand]
    private async Task AddToCollectionAsync(ApiCodeRequestItem? item)
    {
        List<ApiCodeRequestItem> items = item is not null ? [item] : Results.Where(result => result.IsVisible).ToList();
        if (items.Count == 0) return;
        var added = 0;
        var names = new List<string>();
        foreach (var project in items.GroupBy(result => result.Entry.ProjectName, StringComparer.OrdinalIgnoreCase))
        {
            var count = await _owner.AddCodeRequestsAsync(project.Key, project.Select(result => ToRequest(result.Entry)).ToList());
            if (count < 0) return;
            added += count;
            names.Add(project.Key);
        }
        _owner.Report(added == 0 ? "Those requests are already in " + string.Join(", ", names) + "."
            : $"Added {(added == 1 ? "1 request" : added + " requests")} to {string.Join(", ", names)}. Set the collection's baseUrl variable to your server's address.");
    }

    internal static ApiRequest ToRequest(HttpCallEntry entry) =>
        CodeRequests.Create(entry.Method, entry.Url, entry.Name, new CodeLink { FilePath = entry.Path, Line = entry.Line, Column = entry.Column, Kind = Describe(entry.Kind) });
}
