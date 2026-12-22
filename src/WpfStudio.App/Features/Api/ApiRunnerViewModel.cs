using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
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
/// number of times or once per row of a data file, and lists how each went. The results can be saved as JSON or
/// JUnit XML for a build server, or as CSV.
/// </summary>
public sealed partial class ApiRunnerViewModel : ObservableObject, IRecipient<ApiDataRunChangedMessage>, IDisposable
{
    private readonly ApiClientViewModel _owner;
    private readonly IMessenger _messenger;
    private bool _finished;
    // The data file of the run being listed, for its rows' headers, and the header results are being added under.
    private ApiDataRunFile? _listedData;
    private ApiDataRunGroupViewModel? _group;

    internal ApiRunnerViewModel(ApiClientViewModel owner, ApiCollection collection, ApiFolder? folder, string environment)
    {
        _owner = owner;
        _messenger = owner.Messenger;
        Collection = collection;
        Folder = folder;
        RequestCount = CollectionRunner.Plan(collection, folder).Count;
        Title = folder is null ? "Run " + collection.Name : $"Run {collection.Name} › {folder.Name}";
        Scope = (RequestCount == 1 ? "1 request" : RequestCount + " requests") + " in the order the sidebar shows them, "
            + (environment.Length > 0 ? $"with the {environment} environment." : "with no environment.")
            + " Values a request captures are there for the requests after it.";
        Data = new ApiDataRunViewModel(this, owner, _messenger);
        _messenger.RegisterAll(this);
    }

    public void Dispose() => _messenger.UnregisterAll(this);

    public void Receive(ApiDataRunChangedMessage message)
    {
        if (!ReferenceEquals(message.Source, Data))
        {
            return;
        }
        switch (message.PropertyName)
        {
            case nameof(ApiDataRunViewModel.SelectedRows):
                RunCommand.NotifyCanExecuteChanged();
                break;
            case nameof(ApiDataRunViewModel.DataFile):
                OnPropertyChanged(nameof(IterationsEnabled));
                break;
            case nameof(ApiDataRunViewModel.ShowSecrets):
                RefreshGroups();
                break;
        }
    }

    public ApiCollection Collection { get; }
    public ApiFolder? Folder { get; }
    public string Title { get; }
    public string Scope { get; }
    public int RequestCount { get; }
    public ObservableCollection<RunResultViewModel> Results { get; } = [];
    /// <summary>The data file whose rows are the passes, and the rows to run.</summary>
    public ApiDataRunViewModel Data { get; }
    /// <summary>What the results list shows: each result, under a header per row in a run with a data file.</summary>
    public ObservableCollection<object> ListedResults { get; } = [];

    [ObservableProperty]
    public partial int Iterations { get; set; } = 1;

    [ObservableProperty]
    public partial int DelayMilliseconds { get; set; }

    [ObservableProperty]
    public partial bool StopOnFailure { get; set; }

    [ObservableProperty]
    public partial string Progress { get; set; } = "";

    [ObservableProperty]
    public partial double ProgressValue { get; set; }

    [ObservableProperty]
    public partial double ProgressMaximum { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    [NotifyPropertyChangedFor(nameof(Summary))]
    [NotifyPropertyChangedFor(nameof(SummaryTone))]
    [NotifyCanExecuteChangedFor(nameof(ExportJsonCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportJUnitCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportCsvCommand))]
    public partial RunReport? Report { get; set; }

    public bool HasReport => Report is not null;
    /// <summary>A data file sets the number of passes: one per row.</summary>
    public bool IterationsEnabled => !Data.HasFile;
    public bool CanRun => RequestCount > 0 && (!Data.HasFile || Data.SelectedRows.Count > 0);
    public string Summary => Report?.Summary ?? "";
    public string SummaryTone => Report is null ? "" : Report.Succeeded ? "Success" : Report.Failed + Report.Errors > 0 ? "ServerError" : "Redirect";

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanRun))]
    private async Task RunAsync(CancellationToken cancellationToken)
    {
        _finished = false;
        ClearResults();
        Report = null;
        // A remembered or just chosen file still being read is waited for, so the run uses it.
        await Data.SettledAsync();
        var data = Data.DataFile;
        var rows = data is null ? null : Data.SelectedRows;
        if (rows is { Count: 0 }) return;
        var iterations = Math.Clamp(Iterations, 1, RunOptions.MaxIterations);
        ProgressMaximum = Math.Max(1, RequestCount * (rows?.Count ?? iterations));
        ProgressValue = 0;
        Progress = "Starting…";
        _listedData = data;
        var options = new RunOptions { Iterations = iterations, DelayMilliseconds = Math.Clamp(DelayMilliseconds, 0, RunOptions.MaxDelayMilliseconds), StopOnFailure = StopOnFailure, Data = data, DataRows = rows };
        var report = await _owner.RunAsync(this, options, new Progress<RunProgress>(Show), cancellationToken);
        // Progress reports may still be queued: the finished report is the list from here on.
        _finished = true;
        if (report is null)
        {
            Progress = "";
            return;
        }
        ClearResults();
        _listedData = report.Data;
        foreach (var result in report.Results) Add(new RunResultViewModel(result, report.Data is null && report.Iterations > 1));
        ProgressValue = report.Results.Count;
        Progress = "";
        Report = report;
        await Data.RunFinishedAsync(report);
    }

    private void Show(RunProgress progress)
    {
        if (_finished) return;
        ProgressValue = progress.Completed;
        if (progress.Starting is { } name) Progress = $"Sending {name} ({progress.Completed + 1} of {progress.Planned})…";
        if (progress.Result is { } result) Add(new RunResultViewModel(result, _listedData is null && Iterations > 1));
    }

    private void ClearResults()
    {
        Results.Clear();
        ListedResults.Clear();
        _group = null;
    }

    /// <summary>Lists a result, under its row's header when the run has a data file: a new header where a new row starts.</summary>
    private void Add(RunResultViewModel item)
    {
        Results.Add(item);
        if (_listedData is { } data && item.Result.DataRowIndex is { } row)
        {
            if (_group?.Index != row) ListedResults.Add(_group = new ApiDataRunGroupViewModel(row, Data.RowTitle(data, row)));
            _group.Add(item.Result);
        }
        ListedResults.Add(item);
    }

    /// <summary>The rows' headers again, after the choice to show secret-looking values changed.</summary>
    internal void RefreshGroups()
    {
        if (_listedData is not { } data) return;
        foreach (var group in ListedResults.OfType<ApiDataRunGroupViewModel>()) group.Title = Data.RowTitle(data, group.Index);
    }

    [RelayCommand(CanExecute = nameof(HasReport))]
    private Task ExportJsonAsync() => _owner.ExportRunAsync(Report!, junit: false);

    [RelayCommand(CanExecute = nameof(HasReport))]
    private Task ExportJUnitAsync() => _owner.ExportRunAsync(Report!, junit: true);

    [RelayCommand(CanExecute = nameof(HasReport))]
    private Task ExportCsvAsync() => _owner.ExportRunCsvAsync(Report!);

    [RelayCommand]
    private void Close() => _owner.CloseRunner(this);
}
