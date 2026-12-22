using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Build.Insights;

namespace WpfStudio.App.Features.BuildInsights;

/// <summary>What the timing report needs from the shell.</summary>
public interface IBuildInsightsHost
{
    IClipboardService Clipboard { get; }
    IFileDialogService Files { get; }
    /// <summary>The folder that keeps each workspace's last timed builds.</summary>
    string BuildInsightsDirectory { get; }
    void ReportStatus(string status);
    Task GuardAsync(Func<Task> action);
    /// <summary>Selects the project in Solution Explorer, or opens its project file when it is not in the tree.</summary>
    Task ShowProjectAsync(string projectPath);
    void BuildInsightsOpenChanged();
}

/// <summary>A row of the Projects list. The bar is the project's share of the build's wall time, full at 100%.</summary>
public sealed record BuildInsightProjectRow(BuildInsightProject Project, double Share)
{
    public const double BarLength = 80;
    public string Name => Project.Name;
    public string Path => Project.Path;
    public double Milliseconds => Project.Time.TotalMilliseconds;
    public string TimeText => BuildInsightFormat.Duration(Project.Time);
    public string ShareText => BuildInsightFormat.Percent(Share);
    public double BarWidth => Math.Clamp(Share, 0, 1) * BarLength;
    public string StateText => BuildInsightWriter.StateText(Project.State);
    public int Warnings => Project.Warnings;
    public int Errors => Project.Errors;

    public string ToolTip => Project.References.Count == 0 ? Project.Path
        : $"{Project.Path}{Environment.NewLine}Its time includes waiting for the {(Project.References.Count == 1 ? "project" : Project.References.Count + " projects")} it references: {string.Join(", ", Project.References.Select(BuildInsightFormat.ProjectName))}";
}

/// <summary>A row of the Targets or Tasks list: added over every project, with the number of times it ran.</summary>
public sealed record BuildInsightTimingRow(BuildInsightTiming Timing, double Share)
{
    public string Name => Timing.Name;
    public string Description => BuildInsightFormat.Describe(Timing.Name) ?? "";
    public double Milliseconds => Timing.Time.TotalMilliseconds;
    public int Calls => Timing.Calls;
    public string TimeText => BuildInsightFormat.Duration(Timing.Time);
    public string ShareText => BuildInsightFormat.Percent(Share);
    public double BarWidth => Math.Clamp(Share, 0, 1) * BuildInsightProjectRow.BarLength;
}

/// <summary>A project or target whose time changed since the previous timed build.</summary>
public sealed record BuildInsightChangeRow(BuildInsightChange Change)
{
    public string Name => Change.Name;
    public string BeforeText => BuildInsightFormat.Duration(Change.Before, Change.BeforeAtMost);
    public string NowText => BuildInsightFormat.Duration(Change.Now, Change.NowAtMost);
    public string ChangeText => BuildInsightFormat.Change(Change);
    public bool IsSlower => Change.Difference > TimeSpan.Zero;
}

/// <summary>An earlier timed build in the History dropdown.</summary>
public sealed record BuildInsightHistoryEntry(BuildInsightReport Report)
{
    public string Label => $"{Report.StartedAt.ToLocalTime():g} · {Report.Operation} {Report.Configuration} · {BuildInsightFormat.Duration(Report.Total)} · " + Report.Outcome switch
    {
        BuildInsightOutcome.Succeeded => "succeeded",
        BuildInsightOutcome.Failed => "failed",
        BuildInsightOutcome.Cancelled => "cancelled",
        _ => "did not finish",
    };

    public override string ToString() => Label;
}

/// <summary>
/// The timing report overlay: what a timed build measured, what stands out, and how it compares with the previous timed
/// build of the same scope. Each new report is added to the workspace's history, which the History dropdown opens.
/// </summary>
public sealed partial class BuildInsightsViewModel(IBuildInsightsHost host) : ObservableObject
{
    private IReadOnlyList<BuildInsightProjectRow> _projects = [];
    private IReadOnlyList<BuildInsightTimingRow> _targets = [], _tasks = [];
    private bool _choosing;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial BuildInsightReport? Report { get; private set; }

    [ObservableProperty]
    public partial string Headline { get; private set; } = "";

    [ObservableProperty]
    public partial string Counts { get; private set; } = "";

    [ObservableProperty]
    public partial string Details { get; private set; } = "";

    [ObservableProperty]
    public partial bool DidNotFinish { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<BuildInsightFinding> Findings { get; private set; } = [];

    [ObservableProperty]
    public partial BuildInsightComparison? Comparison { get; private set; }

    [ObservableProperty]
    public partial string ComparisonText { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<BuildInsightChangeRow> ProjectChanges { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<BuildInsightChangeRow> TargetChanges { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<BuildInsightHistoryEntry> History { get; private set; } = [];

    [ObservableProperty]
    public partial BuildInsightHistoryEntry? SelectedRun { get; set; }

    /// <summary>Filters the three lists by name, description or path; terms separated by spaces must all match.</summary>
    [ObservableProperty]
    public partial string Search { get; set; } = "";

    public BulkObservableCollection<BuildInsightProjectRow> Projects { get; } = [];
    public BulkObservableCollection<BuildInsightTimingRow> Targets { get; } = [];
    public BulkObservableCollection<BuildInsightTimingRow> Tasks { get; } = [];
    public bool HasComparison => Comparison is not null;
    public bool HasProjectChanges => ProjectChanges.Count > 0;
    public bool HasTargetChanges => TargetChanges.Count > 0;
    public bool HasTimings => Report?.HasTimings == true;

    /// <summary>Shows a report just measured: adds it to the workspace's history first, so it can be compared and opened again.</summary>
    public async Task ShowNewAsync(BuildInsightReport report)
    {
        IReadOnlyList<BuildInsightReport> runs;
        try
        {
            // History keeps a cut copy of each run. The entry of the run just read holds the report as it is shown, so
            // choosing it again in the list shows the same report, not its cut copy.
            var stored = await new BuildInsightHistory(host.BuildInsightsDirectory).AddAsync(report);
            runs = [report, .. stored.Skip(1)];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The report still shows; only the comparison and history miss it.
            host.ReportStatus("The timing report could not be kept for comparison: " + exception.Message);
            runs = [report];
        }
        Display(report, runs);
        Open();
    }

    /// <summary>Opens the newest timed build of <paramref name="workspace"/>, if there is one.</summary>
    public async Task<bool> ShowLatestAsync(string workspace)
    {
        var runs = await new BuildInsightHistory(host.BuildInsightsDirectory).LoadAsync(workspace);
        if (runs.Count == 0) return false;
        Display(runs[0], runs);
        Open();
        return true;
    }

    private void Open()
    {
        if (IsOpen) return;
        IsOpen = true;
        host.BuildInsightsOpenChanged();
    }

    [RelayCommand]
    private void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        host.BuildInsightsOpenChanged();
    }

    private void Display(BuildInsightReport report, IReadOnlyList<BuildInsightReport> runs)
    {
        Report = report;
        Headline = BuildInsightWriter.Headline(report);
        Counts = BuildInsightWriter.Counts(report);
        Details = string.Join(" · ", new[]
        {
            "Started " + report.StartedAt.ToLocalTime().ToString("g"),
            report.Restore is { } restore ? "restore " + BuildInsightFormat.Duration(restore) : null,
            report.HasTimings ? "project times include waiting for the projects they reference; work that ran side by side adds up to more than 100%" : null,
        }.OfType<string>());
        DidNotFinish = !report.Finished;
        Findings = BuildInsightRules.Evaluate(report);
        _projects = [.. report.Projects.Select(project => new BuildInsightProjectRow(project, report.ShareOf(project.Time)))];
        _targets = [.. report.Targets.Select(target => new BuildInsightTimingRow(target, report.ShareOf(target.Time)))];
        _tasks = [.. report.Tasks.Select(task => new BuildInsightTimingRow(task, report.ShareOf(task.Time)))];
        Filter();
        Comparison = BuildInsightHistory.PreviousOf(runs, report) is { } previous ? BuildInsightCompare.Compare(previous, report) : null;
        ComparisonText = Comparison is { } comparison
            ? $"Compared with the timed build of {comparison.Previous.StartedAt.ToLocalTime():g}: {BuildInsightFormat.Duration(comparison.TotalBefore)} then, {BuildInsightFormat.Duration(comparison.TotalNow)} now ({BuildInsightFormat.Change(comparison.Difference)})"
            : "No earlier timed build of this scope, configuration and kind (build or rebuild) to compare with.";
        ProjectChanges = Comparison is null ? [] : [.. Comparison.Projects.Select(change => new BuildInsightChangeRow(change))];
        TargetChanges = Comparison is null ? [] : [.. Comparison.Targets.Select(change => new BuildInsightChangeRow(change))];
        OnPropertyChanged(nameof(HasComparison));
        OnPropertyChanged(nameof(HasTimings));
        OnPropertyChanged(nameof(HasProjectChanges));
        OnPropertyChanged(nameof(HasTargetChanges));
        _choosing = true;
        try
        {
            History = [.. runs.Select(run => new BuildInsightHistoryEntry(run))];
            SelectedRun = History.FirstOrDefault(entry => ReferenceEquals(entry.Report, report)) ?? History.FirstOrDefault(entry => entry.Report.StartedAt == report.StartedAt);
        }
        finally
        {
            _choosing = false;
        }
    }

    partial void OnSelectedRunChanged(BuildInsightHistoryEntry? value)
    {
        if (_choosing || value is null || ReferenceEquals(value.Report, Report)) return;
        Display(value.Report, [.. History.Select(entry => entry.Report)]);
    }

    partial void OnSearchChanged(string value) => Filter();

    private void Filter()
    {
        var terms = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool Matches(params string[] fields) => terms.All(term => fields.Any(field => field.Contains(term, StringComparison.OrdinalIgnoreCase)));
        Projects.ReplaceAll(_projects.Where(row => Matches(row.Name, row.Path, row.StateText)));
        Targets.ReplaceAll(_targets.Where(row => Matches(row.Name, row.Description)));
        Tasks.ReplaceAll(_tasks.Where(row => Matches(row.Name, row.Description)));
    }

    [RelayCommand]
    private void ClearSearch() => Search = "";

    [RelayCommand]
    private void CopyAsText()
    {
        if (Report is not { } report) return;
        host.ReportStatus(host.Clipboard.TrySetText(BuildInsightWriter.ToText(report, Findings, Comparison))
            ? "Copied the timing report as text"
            : "The clipboard is in use by another program. Try Copy as text again.");
    }

    [RelayCommand]
    private Task SaveCsvAsync() => host.GuardAsync(async () =>
    {
        if (Report is not { } report) return;
        var name = $"{Path.GetFileNameWithoutExtension(report.Scope)}-build-times-{report.StartedAt.ToLocalTime():yyyyMMdd-HHmmss}.csv";
        if (await host.Files.SaveFileAsync("Save the timing report as CSV", "CSV files (*.csv)|*.csv", name) is not { } path) return;
        await File.WriteAllTextAsync(path, BuildInsightWriter.ToCsv(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        host.ReportStatus("Saved the timing report to " + path);
    });

    /// <summary>Double-click on a project: shows it in Solution Explorer.</summary>
    [RelayCommand]
    private Task ShowProjectAsync(BuildInsightProjectRow? row) => row is null ? Task.CompletedTask : host.GuardAsync(async () =>
    {
        Close();
        await host.ShowProjectAsync(row.Path);
    });
}
