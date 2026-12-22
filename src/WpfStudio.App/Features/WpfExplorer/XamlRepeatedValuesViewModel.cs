using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.App.Features.WpfExplorer;

/// <summary>What the Repeated values section needs from the shell: the worker, the open buffers, navigation and the change review.</summary>
public interface IXamlRepeatedValuesHost
{
    WorkspaceSnapshot? Workspace { get; }
    CancellationToken Lifetime { get; }
    /// <summary>Changes whenever XAML or C# text may have changed, on disk or in an editor.</summary>
    long SourceRevision { get; }
    /// <summary>Raised on the UI thread after <see cref="SourceRevision"/> may have moved.</summary>
    event Action? SourcesChanged;
    Task GuardAsync(Func<Task> action);
    void ReportStatus(string status);
    IReadOnlyList<XamlDocumentOverlay> OpenXamlOverlays();
    Task<XamlRepeatedValuesResult> FindXamlRepeatedValuesAsync(XamlRepeatedValuesRequest request, CancellationToken token);
    Task<XamlRefactoringResult> EditXamlRepeatedValuesAsync(XamlRepeatedValueEditRequest request, CancellationToken token);
    Task NavigateAsync(string path, int line, int column);
    /// <summary>Shows the worker's edit in the change review and applies it when the user accepts; false when nothing was applied.</summary>
    Task<bool> ReviewAsync(string title, WorkspaceEditResult edit);
}

/// <summary>One place a repeated value is written, as the section lists it: ticked to be changed unless the chosen target cannot serve it.</summary>
public sealed partial class XamlRepeatedValueOccurrenceItem(XamlRepeatedValueOccurrence occurrence, int index, string relativePath) : ObservableObject
{
    public XamlRepeatedValueOccurrence Occurrence { get; } = occurrence;
    public int Index { get; } = index;
    public string Location { get; } = $"{relativePath}:{occurrence.Line}";
    public string What => Occurrence.Property.Length == 0 ? Occurrence.Element : $"{Occurrence.Element}.{Occurrence.Property} = {Occurrence.Text}";

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = occurrence.Excluded is null;

    /// <summary>Why the chosen target cannot serve this place; null when it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheck))]
    public partial string? Reason { get; set; } = occurrence.Excluded;

    public bool CanCheck => Reason is null;
}

/// <summary>One repeated value or style candidate with the choices for turning it into a resource.</summary>
public sealed partial class XamlRepeatedValueGroupItem : ObservableObject
{
    private readonly string? _folder;
    private IReadOnlyList<XamlRepeatedValueOccurrenceItem>? _occurrences;

    public XamlRepeatedValueGroupItem(XamlRepeatedValueGroup group, string? folder)
    {
        Group = group;
        _folder = folder;
        // The key first: choosing the target reads it.
        Key = group.Targets.FirstOrDefault()?.ExistingKey is null ? group.SuggestedKey : "";
        Target = group.Targets.FirstOrDefault();
    }

    public XamlRepeatedValueGroup Group { get; }
    public string Display => Group.Display;
    public string KindTitle => XamlRepeatedValueKinds.Title(Group.Kind);
    public int Count => Group.Occurrences.Count;
    public bool IsStyle => Group.Kind == XamlRepeatedValueKinds.Style;
    public IReadOnlyList<string> Properties => Group.Properties ?? [];
    /// <summary>The existing resource of this value, such as "= {StaticResource PanelBackground} (Colors.xaml:4)".</summary>
    public string Resource => Group.ResourceKey is { } key ? $"= {{StaticResource {key}}} ({Path.GetFileName(Group.ResourcePath)}:{Group.ResourceLine})" : "";
    public IReadOnlyList<XamlRepeatedValueTarget> Targets => Group.Targets;

    /// <summary>The places, made when the group is first opened: a long list costs nothing until then.</summary>
    public IReadOnlyList<XamlRepeatedValueOccurrenceItem> Occurrences
    {
        get
        {
            if (_occurrences is not null) return _occurrences;
            _occurrences = [.. Group.Occurrences.Select((occurrence, index) => new XamlRepeatedValueOccurrenceItem(occurrence, index, XamlCleanupReport.Relative(occurrence.Path, _folder)))];
            foreach (var item in _occurrences) item.PropertyChanged += OccurrenceChanged;
            ApplyExclusions();
            return _occurrences;
        }
    }

    private void OccurrenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(XamlRepeatedValueOccurrenceItem.IsChecked) or nameof(XamlRepeatedValueOccurrenceItem.Reason)) OnPropertyChanged(nameof(Chosen));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNewResource), nameof(KeyProblem), nameof(KeyNote), nameof(Chosen))]
    public partial XamlRepeatedValueTarget? Target { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyProblem), nameof(KeyNote))]
    public partial string Key { get; set; }

    [ObservableProperty]
    public partial bool IsDynamic { get; set; }

    public bool IsNewResource => Target is { ExistingKey: null };

    /// <summary>
    /// Why the key cannot name a new resource in the chosen dictionary, checked as it is typed; null when it can. A key that a dictionary
    /// searched first already holds at every place the target serves is refused too: no place would find the new resource.
    /// </summary>
    public string? KeyProblem
    {
        get
        {
            if (Target is not { ExistingKey: null } target) return null;
            if (XamlResourceKeys.Problem(Key, target.Label, target.Keys) is { } problem) return problem;
            var (shadowed, served) = Shadowing(target);
            return shadowed > 0 && shadowed == served ? $"'{Key.Trim()}' already means another resource at every place this target serves. Choose another key." : null;
        }
    }

    /// <summary>"'Gap' already means another resource at 2 places…": those places are unticked and say why.</summary>
    public string? KeyNote
    {
        get
        {
            if (Target is not { ExistingKey: null } target || XamlResourceKeys.Problem(Key, target.Label, target.Keys) is not null) return null;
            var (shadowed, served) = Shadowing(target);
            return shadowed > 0 && shadowed < served
                ? $"'{Key.Trim()}' already means another resource at {(shadowed == 1 ? "1 place, which stays" : $"{shadowed} places, which stay")} as written. Choose another key to change {(shadowed == 1 ? "it" : "them")} too."
                : null;
        }
    }

    /// <summary>How many of the places the target can serve already find another resource of the key, and how many it can serve.</summary>
    private (int Shadowed, int Served) Shadowing(XamlRepeatedValueTarget target)
    {
        var excluded = target.Excluded.Select(exclusion => exclusion.Occurrence).ToHashSet();
        var served = Enumerable.Range(0, Count).Where(index => !excluded.Contains(index) && Group.Occurrences[index].Excluded is null).ToHashSet();
        return (target.ShadowedBy(Key).Select(exclusion => exclusion.Occurrence).Where(served.Contains).Distinct().Count(), served.Count);
    }

    /// <summary>"12 of 17 places", counting the ticked places the target can serve.</summary>
    public string Chosen => $"{ChosenIndexes().Count} of {Count} places";

    public IReadOnlyList<int> ChosenIndexes() => [.. Occurrences.Where(item => item.IsChecked && item.Reason is null).Select(item => item.Index)];

    partial void OnTargetChanged(XamlRepeatedValueTarget? value)
    {
        IsDynamic = value?.Dynamic ?? false;
        if (value?.ExistingKey is null && string.IsNullOrEmpty(Key)) Key = Group.SuggestedKey;
        ApplyExclusions();
    }

    partial void OnKeyChanged(string value) => ApplyExclusions();

    /// <summary>
    /// Shows, and unticks, the places the chosen target cannot serve, and those where a nearer dictionary already has the key; ticks again
    /// those it can.
    /// </summary>
    private void ApplyExclusions()
    {
        if (_occurrences is null) return;
        var reasons = (Target?.Excluded ?? []).Concat(Target?.ShadowedBy(Key) ?? [])
            .GroupBy(exclusion => exclusion.Occurrence).ToDictionary(group => group.Key, group => group.First().Reason);
        foreach (var item in _occurrences)
        {
            var reason = item.Occurrence.Excluded ?? reasons.GetValueOrDefault(item.Index);
            if (reason == item.Reason) continue;
            bool wasExcluded = item.Reason is not null;
            item.Reason = reason;
            if (reason is not null) item.IsChecked = false;
            else if (wasExcluded) item.IsChecked = true;
        }
    }
}

/// <summary>
/// The Repeated values section of the Cleanup tab: an on-demand search for literal values the solution's XAML writes again and again,
/// and the reviewed edit that turns chosen ones into resource references. Results stay until XAML changes, then show as out of date.
/// </summary>
public sealed partial class XamlRepeatedValuesViewModel(Func<string?> scope) : ObservableObject
{
    private const string Idle = "Find colors, thicknesses, sizes, fonts and durations written again and again, and attribute sets several elements repeat.";
    private IXamlRepeatedValuesHost? _host;
    private XamlRepeatedValuesResult? _result;
    private string? _workspacePath;
    private long _generation, _searchedRevision;

    public BulkObservableCollection<XamlRepeatedValueGroupItem> Groups { get; } = [];
    /// <summary>How many times a value must be written to be listed; a value an existing resource holds is listed from its second place.</summary>
    public IReadOnlyList<int> Minimums { get; } = [2, 3, 4, 5, 8, 10];

    [ObservableProperty]
    public partial int Minimum { get; set; } = 4;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    public partial XamlRepeatedValueGroupItem? SelectedGroup { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool IsStale { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial string Summary { get; set; } = Idle;

    [ObservableProperty]
    public partial string Limits { get; set; } = "";

    public bool HasResults => _result is not null;
    public bool CanReview => !IsRunning && SelectedGroup is not null;
    public string EmptyText => _result is null ? "Nothing searched yet." : "No value is repeated often enough. Lower the minimum to see more.";

    /// <summary>Connects the section to the shell; the shell calls this once.</summary>
    public void Attach(IXamlRepeatedValuesHost host)
    {
        _host = host;
        host.SourcesChanged += CheckStale;
    }

    private IXamlRepeatedValuesHost Host => _host ?? throw new InvalidOperationException("The Repeated values section is not connected to the shell yet.");

    /// <summary>Forgets results that belong to another workspace.</summary>
    public void SetWorkspace(WorkspaceSnapshot? workspace)
    {
        if (string.Equals(workspace?.Path, _workspacePath, StringComparison.OrdinalIgnoreCase)) return;
        if (IsRunning)
        {
            FindCancelCommand.Execute(null);
            IsRunning = false;
        }
        _generation++;
        _workspacePath = workspace?.Path;
        _result = null;
        Groups.ReplaceAll([]);
        SelectedGroup = null;
        Summary = Idle;
        Limits = "";
        IsStale = false;
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(EmptyText));
    }

    private void CheckStale()
    {
        if (_host is { } host && _result is not null && !IsRunning && host.SourceRevision != _searchedRevision) IsStale = true;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private Task FindAsync(CancellationToken cancel) => Host.GuardAsync(() => SearchAsync(cancel));

    /// <summary>Runs the search; true when it produced a result that is now shown.</summary>
    private async Task<bool> SearchAsync(CancellationToken cancel)
    {
        var host = Host;
        if (host.Workspace is not { } workspace)
        {
            Summary = "Open a solution to search its XAML.";
            return false;
        }
        if (!string.Equals(workspace.Path, _workspacePath, StringComparison.OrdinalIgnoreCase)) SetWorkspace(workspace);
        long generation = ++_generation, revision = host.SourceRevision;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, host.Lifetime);
        IsRunning = true;
        IsExpanded = true;
        Summary = "Searching the solution's XAML for repeated values…";
        XamlRepeatedValuesResult result;
        try
        {
            result = await host.FindXamlRepeatedValuesAsync(new(generation, host.OpenXamlOverlays(), scope(), Minimum), linked.Token);
        }
        catch (OperationCanceledException) when (!host.Lifetime.IsCancellationRequested)
        {
            if (generation == _generation) Summary = _result is null ? Idle : "Search cancelled; the groups below are from the previous search.";
            return false;
        }
        finally
        {
            if (generation == _generation) IsRunning = false;
        }
        if (generation != _generation) return false;
        if (!result.Accepted)
        {
            Summary = result.Status ?? "The search could not run. Try again.";
            return false;
        }
        _result = result;
        _searchedRevision = revision;
        var folder = Path.GetDirectoryName(workspace.Path);
        var selected = SelectedGroup?.Group.Id;
        Groups.ReplaceAll(result.Groups.Select(group => new XamlRepeatedValueGroupItem(group, folder)));
        SelectedGroup = Groups.FirstOrDefault(group => group.Group.Id == selected);
        var withResource = result.Groups.Count(group => group.ResourceKey is not null);
        Summary = $"{Count(result.XamlFiles, "XAML file")}, {result.ElapsedMilliseconds / 1000d:0.0} s · {Count(result.Groups.Count, "group")}"
            + (withResource > 0 ? $", {withResource} matching an existing resource" : "")
            + (result.Truncated ? " (the list stops there; raise the minimum or narrow the scope)" : "");
        Limits = string.Join(" ", (result.Limits ?? []).Select(limit => limit + "."));
        IsStale = host.SourceRevision != revision;
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(EmptyText));
        host.ReportStatus(result.Groups.Count == 0 ? "No repeated XAML values found" : $"Repeated XAML values: {Count(result.Groups.Count, "group")}");
        return true;
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count:N0} {noun}s";

    [RelayCommand]
    private Task OpenAsync(XamlRepeatedValueOccurrenceItem? item) => item is null ? Task.CompletedTask
        : Host.GuardAsync(() => Host.NavigateAsync(item.Occurrence.Path, item.Occurrence.Line, item.Occurrence.Column));

    [RelayCommand]
    private Task ReviewAsync() => Host.GuardAsync(async () =>
    {
        if (SelectedGroup is { } group) await ReviewGroupAsync(group);
    });

    /// <summary>Has the worker compute the edit for the group's chosen places and target, then shows it in the change review.</summary>
    private async Task ReviewGroupAsync(XamlRepeatedValueGroupItem group)
    {
        var host = Host;
        CheckStale();
        if (IsStale)
        {
            host.ReportStatus("XAML changed since the search. Search again before changing anything.");
            return;
        }
        if (group.Target is not { } target)
        {
            host.ReportStatus("Choose where the resource goes.");
            return;
        }
        if (group.KeyProblem is { } problem)
        {
            host.ReportStatus(problem);
            return;
        }
        var chosen = group.ChosenIndexes();
        if (chosen.Count == 0)
        {
            host.ReportStatus("Tick at least one place this target can serve.");
            return;
        }
        var key = target.ExistingKey ?? group.Key.Trim();
        var result = await host.EditXamlRepeatedValuesAsync(new(group.Group, chosen, target.Id, key, group.IsDynamic, host.OpenXamlOverlays()), host.Lifetime);
        if (result.Error is { } error)
        {
            host.ReportStatus(error);
            return;
        }
        if (result.Edit is not { Documents.Count: > 0 } edit)
        {
            host.ReportStatus("This would change nothing.");
            return;
        }
        var title = group.IsStyle ? $"Use style '{key}' in {Count(chosen.Count, "place")}" : $"Use resource '{key}' in {Count(chosen.Count, "place")}";
        if (!await host.ReviewAsync(title, edit)) return;
        IsStale = true;
        host.ReportStatus($"Applied: {title}. Search again to see what is left.");
    }

    /// <summary>
    /// "Use resource 'Key' everywhere" from the editor: searches again, so that every place is current, then reviews the change of each
    /// place in the group of that value that can use the resource.
    /// </summary>
    public Task UseResourceEverywhereAsync(string kind, string value, string key) => Host.GuardAsync(async () =>
    {
        var host = Host;
        IsExpanded = true;
        if (!await SearchAsync(host.Lifetime)) return;
        var group = Groups.FirstOrDefault(item => item.Group.Kind == kind && item.Group.Value == value);
        var target = group?.Targets.FirstOrDefault(candidate => candidate.ExistingKey == key);
        if (group is null || target is null)
        {
            host.ReportStatus($"No other place can use '{key}' now.");
            return;
        }
        SelectedGroup = group;
        group.Target = target;
        foreach (var item in group.Occurrences) item.IsChecked = item.Reason is null;
        await ReviewGroupAsync(group);
    });
}
