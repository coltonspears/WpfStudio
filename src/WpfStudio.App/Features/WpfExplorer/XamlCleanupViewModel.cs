using System.Collections;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.IO;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.App.Features.WpfExplorer;

/// <summary>What the Cleanup tab needs from the shell: the worker, the open buffers, navigation, the change review and storage.</summary>
public interface IXamlCleanupHost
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
    Task<XamlCleanupResult> AnalyzeXamlCleanupAsync(XamlCleanupRequest request, CancellationToken token);
    Task NavigateAsync(string path, int line, int column);
    /// <summary>The text the change review will compare against: the open buffer, or the file.</summary>
    Task<string> ReadCurrentTextAsync(string path, CancellationToken token);
    /// <summary>Runs <paramref name="body"/>, then closes the files among <paramref name="paths"/> it opened that no editor kept.</summary>
    Task ReleasingOpenedFilesAsync(IReadOnlyList<string> paths, Func<Task> body);
    /// <summary>Shows the change review and applies the changes when the user accepts them.</summary>
    Task<bool> ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string warnings);
    bool CopyText(string text);
    Task<string?> PickExportPathAsync(string suggestedFileName);
    Task<IReadOnlyList<string>> LoadIgnoredAsync(string workspacePath, CancellationToken token);
    Task SaveIgnoredAsync(string workspacePath, IReadOnlyList<string> keys, CancellationToken token);
}

/// <summary>A scope the analysis can report in: the whole solution or one project.</summary>
public sealed record XamlCleanupScope(string Title, string? ProjectPath)
{
    public override string ToString() => Title;
}

/// <summary>One finding as the Cleanup tab lists it.</summary>
public sealed partial class XamlCleanupItem(XamlCleanupFinding finding, string ignoreKey, string relativePath) : ObservableObject
{
    public XamlCleanupFinding Finding { get; } = finding;
    public string IgnoreKey { get; } = ignoreKey;
    public string KindTitle { get; } = XamlCleanupReport.Title(finding.Kind);
    public string RelativePath { get; } = relativePath;
    public string FileName => Path.GetFileName(Finding.Path);
    public string Subject => Finding.Subject;
    public int Line => Finding.Line;
    public string Reason => Finding.Reason;
    public string? Fix => Finding.Fix;
    public bool IsCertain => Finding.Confidence == "Certain";
    public string Confidence => Finding.Confidence;
    public bool CanRemove => Finding.RemoveStart >= 0;
    public string Related => Finding.RelatedPath is null ? "" : $"See {Path.GetFileName(Finding.RelatedPath)}:{Finding.RelatedLine}";
    public string ToolTip => Fix is null ? Reason : Reason + Environment.NewLine + Fix;

    [ObservableProperty]
    public partial bool IsIgnored { get; set; }
}

/// <summary>
/// The Cleanup tab of WPF Explorer: an on-demand search for XAML nobody uses and StaticResource uses that fail at run time.
/// Results stay until XAML or C# changes, then show as out of date. Nothing is removed without the change review.
/// </summary>
public sealed partial class XamlCleanupViewModel : ObservableObject
{
    private const string Idle = "Analyze to find unused resources, names and aliases, keys hidden by duplicates, and StaticResource uses that fail at run time.";
    private IXamlCleanupHost? _host;
    private List<XamlCleanupItem> _all = [];
    private HashSet<string> _ignored = new(StringComparer.Ordinal);
    private XamlCleanupResult? _result;
    private string? _workspacePath;
    private long _generation, _analyzedRevision;

    public BulkObservableCollection<XamlCleanupItem> Items { get; } = [];
    public BulkObservableCollection<XamlCleanupScope> Scopes { get; } = [new("Whole solution", null)];

    [ObservableProperty]
    public partial XamlCleanupScope? Scope { get; set; }

    [ObservableProperty]
    public partial bool ShowIgnored { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAct))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool IsStale { get; set; }

    [ObservableProperty]
    public partial string Summary { get; set; } = Idle;

    [ObservableProperty]
    public partial string Limits { get; set; } = "";

    /// <summary>Bound to the tab, so the WPF menu's command can bring it forward.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public bool HasResults => _result is not null;
    public bool CanAct => !IsRunning && _result is not null;
    public string EmptyText => _result is null ? "Nothing analyzed yet." : _all.Count == 0 ? "Nothing to clean up was found." : "Every finding is ignored. Turn on Show ignored to see them.";

    public XamlCleanupViewModel()
    {
        Scope = Scopes[0];
        Repeated = new(() => Scope?.ProjectPath);
    }

    /// <summary>The Repeated values section of this tab, which searches the same scope.</summary>
    public XamlRepeatedValuesViewModel Repeated { get; }

    /// <summary>Connects the tab to the shell; the shell calls this once.</summary>
    public void Attach(IXamlCleanupHost host)
    {
        _host = host;
        host.SourcesChanged += CheckStale;
    }

    private IXamlCleanupHost Host => _host ?? throw new InvalidOperationException("The Cleanup tab is not connected to the shell yet.");

    partial void OnShowIgnoredChanged(bool value) => RefreshItems();

    /// <summary>Lists the workspace's projects as scopes and forgets results that belong to another workspace.</summary>
    public void SetWorkspace(WorkspaceSnapshot? workspace)
    {
        Repeated.SetWorkspace(workspace);
        var selected = Scope?.ProjectPath;
        Scopes.ReplaceAll([new("Whole solution", null), .. (workspace?.Projects ?? []).DistinctBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase)
            .OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase).Select(project => new XamlCleanupScope(project.Name, project.ProjectPath))]);
        Scope = Scopes.FirstOrDefault(scope => string.Equals(scope.ProjectPath, selected, StringComparison.OrdinalIgnoreCase)) ?? Scopes[0];
        if (string.Equals(workspace?.Path, _workspacePath, StringComparison.OrdinalIgnoreCase)) return;
        // A run for the previous workspace is stopped: its result would be dropped anyway, and it must not keep the tab busy.
        if (IsRunning)
        {
            AnalyzeCancelCommand.Execute(null);
            IsRunning = false;
        }
        _generation++;
        _workspacePath = workspace?.Path;
        _result = null;
        _all = [];
        _ignored = new(StringComparer.Ordinal);
        Summary = Idle;
        Limits = "";
        IsStale = false;
        RefreshItems();
    }

    private void CheckStale()
    {
        if (_host is { } host && _result is not null && !IsRunning && host.SourceRevision != _analyzedRevision) IsStale = true;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private Task AnalyzeAsync(CancellationToken cancel) => Host.GuardAsync(async () =>
    {
        var host = Host;
        if (host.Workspace is not { } workspace)
        {
            Summary = "Open a solution to analyze its XAML.";
            return;
        }
        if (!string.Equals(workspace.Path, _workspacePath, StringComparison.OrdinalIgnoreCase)) SetWorkspace(workspace);
        long generation = ++_generation, revision = host.SourceRevision;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, host.Lifetime);
        IsRunning = true;
        Summary = "Analyzing the solution's XAML…";
        XamlCleanupResult result;
        IReadOnlyList<string> ignored;
        try
        {
            result = await host.AnalyzeXamlCleanupAsync(new(generation, host.OpenXamlOverlays(), Scope?.ProjectPath), linked.Token);
            ignored = await host.LoadIgnoredAsync(workspace.Path, linked.Token);
        }
        catch (OperationCanceledException) when (!host.Lifetime.IsCancellationRequested)
        {
            if (generation == _generation) Summary = _result is null ? Idle : "Analysis cancelled; the results below are from the previous run.";
            return;
        }
        finally
        {
            if (generation == _generation) IsRunning = false;
        }
        if (generation != _generation) return;
        if (!result.Accepted)
        {
            Summary = result.Status ?? "The analysis could not run. Try again.";
            return;
        }
        _result = result;
        _analyzedRevision = revision;
        _ignored = new(ignored, StringComparer.Ordinal);
        var folder = Path.GetDirectoryName(workspace.Path);
        _all = [.. result.Findings.Select(finding => new XamlCleanupItem(finding, XamlCleanupReport.IgnoreKey(finding, folder), XamlCleanupReport.Relative(finding.Path, folder))
            { IsIgnored = _ignored.Contains(XamlCleanupReport.IgnoreKey(finding, folder)) })];
        Summary = SummaryText(result);
        Limits = string.Join(" ", (result.Limits ?? []).Select(limit => limit + ".").Append(XamlCleanupReport.Blind));
        IsStale = host.SourceRevision != revision;
        RefreshItems();
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(CanAct));
        host.ReportStatus(result.Findings.Count == 0 ? "XAML cleanup found nothing to clean up" : $"XAML cleanup: {Count(result.Findings.Count, "finding")}");
    });

    private string SummaryText(XamlCleanupResult result)
    {
        var scope = Scope?.ProjectPath is null ? "" : $" · findings in {Scope.Title} only";
        var text = $"{Count(result.XamlFiles, "XAML file")}, {Count(result.Projects, "project")}, {result.ElapsedMilliseconds / 1000d:0.0} s{scope} · {Count(result.Findings.Count, "finding")}";
        return result.Truncated ? text + " (the list stops there; clean up and analyze again for the rest)" : text;
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count:N0} {noun}s";

    private void RefreshItems()
    {
        Items.ReplaceAll(_all.Where(item => ShowIgnored || !item.IsIgnored));
        OnPropertyChanged(nameof(EmptyText));
    }

    [RelayCommand]
    private Task OpenAsync(XamlCleanupItem? item) => item is null ? Task.CompletedTask
        : Host.GuardAsync(() => Host.NavigateAsync(item.Finding.Path, item.Finding.Line, item.Finding.Column));

    [RelayCommand]
    private Task RemoveAsync(IList? selection) => Host.GuardAsync(async () =>
    {
        var host = Host;
        var items = Selected(selection).Where(item => item.CanRemove).ToList();
        if (items.Count == 0)
        {
            host.ReportStatus("Select findings that can be removed: unused resources, identical duplicates, unused names and unused aliases.");
            return;
        }
        CheckStale();
        if (IsStale)
        {
            host.ReportStatus("XAML or C# changed since the analysis. Analyze again before removing anything.");
            return;
        }
        bool applied = false;
        // Reading a closed file opens it; whether the review is accepted, declined or refused, a file nobody kept open is closed
        // again, so no hidden buffer outlives this command and later analyses read the file from disk.
        await host.ReleasingOpenedFilesAsync([.. items.Select(item => item.Finding.Path).Distinct(StringComparer.OrdinalIgnoreCase)], async () =>
        {
            var changes = new List<FileChange>();
            foreach (var file in items.GroupBy(item => item.Finding.Path, StringComparer.OrdinalIgnoreCase))
            {
                var text = await host.ReadCurrentTextAsync(file.Key, host.Lifetime);
                if (DocumentStore.Hash(Encoding.UTF8.GetBytes(text)) != file.First().Finding.TextHash)
                {
                    host.ReportStatus($"{Path.GetFileName(file.Key)} changed since the analysis. Analyze again before removing anything.");
                    return;
                }
                var after = XamlCleanupEdits.Apply(text, file.Select(item => (item.Finding.RemoveStart, item.Finding.RemoveLength)));
                changes.Add(new(file.Key, text, after, Describe(file.ToList())));
            }
            int likely = items.Count(item => !item.IsCertain);
            // Even a Certain finding rests only on what the solution shows; the review always says what no analysis here can see.
            var warnings = (likely == 0 ? "Nothing in the solution's XAML or C# uses what these changes remove."
                : $"{Count(likely, "removal")} {(likely == 1 ? "is" : "are")} only Likely to be unused: read each reason before applying.")
                + " " + XamlCleanupReport.Blind;
            applied = await host.ReviewAndApplyAsync(items.Count == 1 ? $"Remove {items[0].Subject}" : $"Remove {items.Count} unused XAML items", changes, warnings);
        });
        if (!applied) return;
        foreach (var item in items) _all.Remove(item);
        IsStale = true;
        RefreshItems();
        host.ReportStatus($"Removed {Count(items.Count, "item")}. Analyze again to check what is left.");
    });

    private static string Describe(IReadOnlyList<XamlCleanupItem> items) =>
        items.Count == 1 ? $"Remove '{items[0].Subject}'" : $"Remove {items.Count} unused items";

    [RelayCommand]
    private Task IgnoreAsync(IList? selection) => SetIgnoredAsync(selection, true);

    [RelayCommand]
    private Task StopIgnoringAsync(IList? selection) => SetIgnoredAsync(selection, false);

    private Task SetIgnoredAsync(IList? selection, bool ignore) => Host.GuardAsync(async () =>
    {
        var items = Selected(selection).ToList();
        if (items.Count == 0 || _workspacePath is not { } workspace) return;
        // One key covers every finding it names, such as the same alias reported twice.
        var keys = items.Select(item => item.IgnoreKey).ToHashSet(StringComparer.Ordinal);
        if (ignore) _ignored.UnionWith(keys); else _ignored.ExceptWith(keys);
        foreach (var item in _all.Where(item => keys.Contains(item.IgnoreKey))) item.IsIgnored = ignore;
        RefreshItems();
        await Host.SaveIgnoredAsync(workspace, [.. _ignored.Order(StringComparer.Ordinal)], Host.Lifetime);
        Host.ReportStatus(ignore ? $"Ignoring {Count(keys.Count, "finding")} in this workspace" : $"No longer ignoring {Count(keys.Count, "finding")}");
    });

    [RelayCommand]
    private void CopyReport()
    {
        if (_result is null) return;
        var text = XamlCleanupReport.Markdown(Items.Where(item => !item.IsIgnored).Select(item => item.Finding), Summary, _result.Limits, Folder());
        Host.ReportStatus(Host.CopyText(text) ? "XAML cleanup report copied as Markdown" : "The clipboard is in use by another application. Try again.");
    }

    [RelayCommand]
    private Task ExportAsync() => Host.GuardAsync(async () =>
    {
        if (_result is null) return;
        var path = await Host.PickExportPathAsync("xaml-cleanup.json");
        if (path is null) return;
        var json = XamlCleanupReport.Json(Items.Where(item => !item.IsIgnored).Select(item => item.Finding), Summary, _result.Limits, Folder());
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes(json), Host.Lifetime);
        Host.ReportStatus("Exported the XAML cleanup report to " + Path.GetFileName(path));
    });

    private string? Folder() => _workspacePath is null ? null : Path.GetDirectoryName(_workspacePath);

    private IEnumerable<XamlCleanupItem> Selected(IList? selection) => selection?.OfType<XamlCleanupItem>().ToArray() ?? [];
}
