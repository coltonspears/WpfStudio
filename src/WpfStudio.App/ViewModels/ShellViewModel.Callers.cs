using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// One list in a walk through the call hierarchy: the calls to (or from) <see cref="Member"/>, as the Search list showed them,
/// so the breadcrumb above the list can go back to it.
/// </summary>
public sealed record CallChainStep(string Member, bool Outgoing, string Title, IReadOnlyList<NavigationResult> Rows, IReadOnlyDictionary<(string, int, int), string> Ids)
{
    public string Label => Outgoing ? "from " + Member : Member;
    public bool IsCurrent { get; init; }
}

/// <summary>
/// Find callers and Find calls from here. The calls are listed in the Search list, each row showing the member the call is in
/// (or the member called) beside the line of the call. Asking again from a row walks one level further, and a breadcrumb above
/// the list shows the way taken, with each earlier list a click away.
/// </summary>
public sealed partial class ShellViewModel
{
    public ObservableCollection<CallChainStep> CallChain { get; } = [];
    public bool HasCallChain => CallChain.Count > 0;

    // The member each row of the call list stands for, by place, since the list's rows are rebuilt when shown.
    private IReadOnlyDictionary<(string, int, int), string> _callIds = new Dictionary<(string, int, int), string>();
    private bool _showingCalls;

    private static (string, int, int) CallKey(NavigationResult row) => (row.Path.ToUpperInvariant(), row.Line, row.Column);

    // Another kind of list replaces the calls: the chain that led to them no longer describes the list.
    partial void ResultsShown()
    {
        if (_showingCalls) return;
        _callIds = new Dictionary<(string, int, int), string>();
        if (CallChain.Count == 0) return;
        CallChain.Clear();
        OnPropertyChanged(nameof(HasCallChain));
    }

    [RelayCommand]
    private Task FindCallersAsync() => CallsAtCaretAsync(outgoing: false);

    [RelayCommand]
    private Task FindCallsFromHereAsync() => CallsAtCaretAsync(outgoing: true);

    /// <summary>Find callers of the member a row of the call list stands for: one level further up.</summary>
    [RelayCommand]
    private Task FindCallersOfRowAsync(NavigationResult? row) => CallsOfRowAsync(row ?? SelectedSearchResult, outgoing: false);

    [RelayCommand]
    private Task FindCallsFromRowAsync(NavigationResult? row) => CallsOfRowAsync(row ?? SelectedSearchResult, outgoing: true);

    /// <summary>Shows an earlier list of the walk again, and forgets the steps after it.</summary>
    [RelayCommand]
    private void BackToCallStep(CallChainStep? step)
    {
        var index = step is null ? -1 : CallChain.IndexOf(step);
        if (index < 0 || step!.IsCurrent) return;
        var kept = CallChain.Take(index + 1).ToArray();
        Show(step, kept[..^1]);
        Status = step.Title;
    }

    private Task CallsAtCaretAsync(bool outgoing) => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsCSharp: true } document)
        {
            Status = "Place the caret on a C# method, property, constructor or event to find its calls";
            return;
        }
        if (!_workspace.IsConnected)
        {
            Status = "Calls are unavailable while the language worker is disconnected.";
            return;
        }
        await document.SyncAsync(_lifetime.Token);
        var state = document.State;
        var request = new CallHierarchyRequest(state.Path, state.CaretOffset, state.Version);
        var result = outgoing ? await _workspace.FindCallsFromAsync(request, _lifetime.Token) : await _workspace.FindCallersAsync(request, _lifetime.Token);
        ShowCalls(result, outgoing, []);
    });

    private Task CallsOfRowAsync(NavigationResult? row, bool outgoing) => GuardAsync(async () =>
    {
        if (row is null || !_callIds.TryGetValue(CallKey(row), out var id))
        {
            Status = "Pick a row of a callers list to follow it; for other rows, open the line and use Find callers there (Ctrl+Alt+H)";
            return;
        }
        if (!_workspace.IsConnected)
        {
            Status = "Calls are unavailable while the language worker is disconnected.";
            return;
        }
        var request = new CallHierarchyRequest(row.Path, 0, 0, id);
        var result = outgoing ? await _workspace.FindCallsFromAsync(request, _lifetime.Token) : await _workspace.FindCallersAsync(request, _lifetime.Token);
        ShowCalls(result, outgoing, CallChain.Select(step => step with { IsCurrent = false }).ToArray());
    });

    private void ShowCalls(CallHierarchyResult result, bool outgoing, IReadOnlyList<CallChainStep> before)
    {
        if (result.Member.Length == 0)
        {
            Status = result.Status ?? "There is no method, property, constructor or event here.";
            return;
        }
        var rows = new List<NavigationResult>(result.Calls.Count);
        var ids = new Dictionary<(string, int, int), string>();
        foreach (var call in result.Calls)
        {
            var row = ResultFor(call.Location, call.Member) with
            {
                Start = 0, ExpectedTextHash = null,
                // The member the call is in (or calls), beside the code: "Editor.Save via IStore.Save · App".
                ProjectName = call.Member + (call.Through is { } through ? " via " + through : "") + (call.Location.ProjectName is { Length: > 0 } project ? " · " + project : "")
            };
            rows.Add(row);
            if (call.MemberId is { } id) ids.TryAdd(CallKey(row), id);
        }
        var title = result.Calls.Count == 0
            ? result.Status ?? (outgoing ? $"{result.Member} calls nothing in the workspace's code" : $"No calls to {result.Member} were found")
            : $"{Count(result.Calls.Count, "call", "calls")} {(outgoing ? "from" : "to")} {result.Member}";
        Show(new CallChainStep(result.Member, outgoing, title, rows, ids), before);
        Status = title;
    }

    private void Show(CallChainStep step, IReadOnlyList<CallChainStep> before)
    {
        _showingCalls = true;
        try
        {
            ShowResults(step.Title, step.Rows);
        }
        finally
        {
            _showingCalls = false;
        }
        _callIds = step.Ids;
        CallChain.Clear();
        foreach (var earlier in before) CallChain.Add(earlier with { IsCurrent = false });
        CallChain.Add(step with { IsCurrent = true });
        OnPropertyChanged(nameof(HasCallChain));
    }

    private IEnumerable<PaletteEntry> CallerCommands()
    {
        yield return Command("Code", "Find callers", FindCallersCommand, shortcut: "Ctrl+Alt+H", icon: "Search", detail: "Calls to the method, property, constructor or event at the caret, including through interfaces and base members");
        yield return Command("Code", "Find calls from here", FindCallsFromHereCommand, icon: "Search", detail: "What the member at the caret calls");
    }
}
