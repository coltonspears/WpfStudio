using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Models;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>One request of a run, as the runner lists it.</summary>
public sealed class RunResultViewModel(RequestRunResult result, bool showIteration)
{
    public RequestRunResult Result { get; } = result;
    /// <summary>Passed, Failed or Error.</summary>
    public string Outcome => Result.Outcome.ToString();
    public string Tone => Result.Outcome switch { RunOutcome.Passed => "Success", RunOutcome.Failed => "ClientError", _ => "ServerError" };
    public string Method => Result.Method;
    public string Name => (showIteration ? $"#{Result.Iteration}  " : "") + (Result.Folder.Length > 0 ? Result.Folder + " / " : "") + Result.Name;
    public string StatusText => Result.StatusCode is { } status ? $"{status} {Result.ReasonPhrase}" : "No response";
    public string TimeText => Result.StatusCode is null ? "" : Result.ElapsedMilliseconds.ToString("N0", CultureInfo.CurrentCulture) + " ms";
    public string TestsText => Result.Tests.Count == 0 ? "" : $"{Result.TestsPassed}/{Result.Tests.Count} tests";
    /// <summary>What went wrong: the error, or each failed test with why.</summary>
    public IReadOnlyList<string> Problems { get; } =
        result.Error is { } error ? [error] : result.Tests.Where(test => !test.Passed).Select(test => test.Description + ": " + test.Message).ToArray();
    public bool HasProblems => Problems.Count > 0;
}

/// <summary>
/// The collection runner: sends every request of a collection or folder in order, with their tests and captures, a
/// number of times, and lists how each went. The results can be saved as JSON or JUnit XML for a build server.
/// </summary>
public sealed partial class ApiRunnerViewModel : ObservableObject
{
    private readonly ApiClientViewModel _owner;
    private bool _finished;

    internal ApiRunnerViewModel(ApiClientViewModel owner, ApiCollection collection, ApiFolder? folder, string environment)
    {
        _owner = owner;
        Collection = collection;
        Folder = folder;
        RequestCount = CollectionRunner.Plan(collection, folder).Count;
        Title = folder is null ? "Run " + collection.Name : $"Run {collection.Name} › {folder.Name}";
        Scope = (RequestCount == 1 ? "1 request" : RequestCount + " requests") + " in the order the sidebar shows them, "
            + (environment.Length > 0 ? $"with the {environment} environment." : "with no environment.")
            + " Values a request captures are there for the requests after it.";
    }

    public ApiCollection Collection { get; }
    public ApiFolder? Folder { get; }
    public string Title { get; }
    public string Scope { get; }
    public int RequestCount { get; }
    public ObservableCollection<RunResultViewModel> Results { get; } = [];

    [ObservableProperty] public partial int Iterations { get; set; } = 1;
    [ObservableProperty] public partial int DelayMilliseconds { get; set; }
    [ObservableProperty] public partial bool StopOnFailure { get; set; }
    [ObservableProperty] public partial string Progress { get; set; } = "";
    [ObservableProperty] public partial double ProgressValue { get; set; }
    [ObservableProperty] public partial double ProgressMaximum { get; set; } = 1;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasReport), nameof(Summary), nameof(SummaryTone)), NotifyCanExecuteChangedFor(nameof(ExportJsonCommand), nameof(ExportJUnitCommand))]
    public partial RunReport? Report { get; set; }

    public bool HasReport => Report is not null;
    public bool CanRun => RequestCount > 0;
    public string Summary => Report?.Summary ?? "";
    public string SummaryTone => Report is null ? "" : Report.Succeeded ? "Success" : Report.Failed + Report.Errors > 0 ? "ServerError" : "Redirect";

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRun))]
    private async Task RunAsync(CancellationToken cancellationToken)
    {
        _finished = false;
        Results.Clear();
        Report = null;
        var iterations = Math.Clamp(Iterations, 1, RunOptions.MaxIterations);
        ProgressMaximum = Math.Max(1, RequestCount * iterations);
        ProgressValue = 0;
        Progress = "Starting…";
        var options = new RunOptions { Iterations = iterations, DelayMilliseconds = Math.Clamp(DelayMilliseconds, 0, RunOptions.MaxDelayMilliseconds), StopOnFailure = StopOnFailure };
        var report = await _owner.RunAsync(this, options, new Progress<RunProgress>(Show), cancellationToken);
        // Progress reports may still be queued: the finished report is the list from here on.
        _finished = true;
        if (report is null) { Progress = ""; return; }
        Results.Clear();
        foreach (var result in report.Results) Results.Add(new RunResultViewModel(result, report.Iterations > 1));
        ProgressValue = report.Results.Count;
        Progress = "";
        Report = report;
    }

    private void Show(RunProgress progress)
    {
        if (_finished) return;
        ProgressValue = progress.Completed;
        if (progress.Starting is { } name) Progress = $"Sending {name} ({progress.Completed + 1} of {progress.Planned})…";
        if (progress.Result is { } result) Results.Add(new RunResultViewModel(result, Iterations > 1));
    }

    [RelayCommand(CanExecute = nameof(HasReport))] private Task ExportJsonAsync() => _owner.ExportRunAsync(Report!, junit: false);
    [RelayCommand(CanExecute = nameof(HasReport))] private Task ExportJUnitAsync() => _owner.ExportRunAsync(Report!, junit: true);
    [RelayCommand] private void Close() => _owner.CloseRunner(this);
}
