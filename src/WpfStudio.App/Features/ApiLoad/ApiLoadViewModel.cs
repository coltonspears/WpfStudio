using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Load;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.App.Features.Api;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.App.Features.ApiLoad;

/// <summary>A dropdown entry: the words shown, and the value they stand for.</summary>
public sealed record ApiLoadChoice<T>(string Text, T Value)
{
    public override string ToString() => Text;
}

/// <summary>
/// Tools › API load run: picks a request (or a whole collection) of the API client, an environment and a load from
/// dropdowns, runs it with <see cref="ApiLoadRunner"/>, shows the numbers twice a second while it runs, and keeps the
/// last runs of each workspace to compare a new one with. Nothing here is typed: every value comes from a list.
/// </summary>
public sealed partial class ApiLoadViewModel : ObservableObject
{
    /// <summary>How often the numbers on screen are brought up to date while a run goes on: never per request.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(500);
    private readonly ApiClientViewModel _client;
    private readonly IClipboardService _clipboard;
    private readonly IFileDialogService _files;
    private readonly ApiLoadHistory _history;
    private readonly Func<string?> _workspacePath;
    private readonly TimeProvider _time;
    private CancellationTokenSource? _stop;

    /// <param name="historyDirectory">The folder the last runs of each workspace are kept in.</param>
    /// <param name="workspacePath">The open solution, whose runs are compared with each other.</param>
    public ApiLoadViewModel(ApiClientViewModel client, IClipboardService clipboard, IFileDialogService files, string historyDirectory, Func<string?> workspacePath, TimeProvider? time = null)
    {
        _client = client;
        _clipboard = clipboard;
        _files = files;
        _workspacePath = workspacePath;
        _time = time ?? TimeProvider.System;
        _history = new ApiLoadHistory(historyDirectory);
        SelectedUsers = UserChoices[2];
        SelectedStopAfter = StopAfterChoices[0];
        SelectedDuration = DurationChoices[1];
        SelectedIterations = IterationChoices[1];
        SelectedRampUp = RampUpChoices[0];
        SelectedPause = PauseChoices[0];
        SelectedPercentile95 = Percentile95Choices[0];
        SelectedErrorRate = ErrorRateChoices[0];
    }

    // ------------------------------------------------------------------ The choices

    public IReadOnlyList<ApiLoadChoice<int>> UserChoices { get; } = [.. new[] { 1, 5, 10, 25, 50, 100, 200 }.Select(users => new ApiLoadChoice<int>(users == 1 ? "1 user" : users + " users", users))];
    public IReadOnlyList<ApiLoadChoice<ApiLoadStopAfter>> StopAfterChoices { get; } = [new("A time", ApiLoadStopAfter.Time), new("A number of iterations", ApiLoadStopAfter.Iterations)];
    public IReadOnlyList<ApiLoadChoice<TimeSpan>> DurationChoices { get; } = [.. new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5) }.Select(span => new ApiLoadChoice<TimeSpan>(ApiLoadText.Span(span), span))];
    public IReadOnlyList<ApiLoadChoice<int>> IterationChoices { get; } = [.. new[] { 10, 100, 1000 }.Select(count => new ApiLoadChoice<int>(ApiLoadText.Count(count) + " per user", count))];
    public IReadOnlyList<ApiLoadChoice<TimeSpan>> RampUpChoices { get; } = [new("None: all users at once", TimeSpan.Zero), .. new[] { 5, 10, 30 }.Select(seconds => new ApiLoadChoice<TimeSpan>(seconds + " s", TimeSpan.FromSeconds(seconds)))];
    public IReadOnlyList<ApiLoadChoice<TimeSpan>> PauseChoices { get; } = [new("None", TimeSpan.Zero), new("100 ms", TimeSpan.FromMilliseconds(100)), new("500 ms", TimeSpan.FromMilliseconds(500)), new("1 s", TimeSpan.FromSeconds(1))];
    public IReadOnlyList<ApiLoadChoice<TimeSpan?>> Percentile95Choices { get; } = [new("No limit", null), .. new[] { 100, 250, 500, 1000, 2000 }.Select(ms => new ApiLoadChoice<TimeSpan?>(ApiLoadText.Span(TimeSpan.FromMilliseconds(ms)), TimeSpan.FromMilliseconds(ms)))];
    public IReadOnlyList<ApiLoadChoice<double?>> ErrorRateChoices { get; } = [new("No limit", null), new("0 %: no errors at all", 0), new("1 %", 1), new("5 %", 5)];

    [ObservableProperty]
    public partial ApiLoadChoice<int> SelectedUsers { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimed))]
    public partial ApiLoadChoice<ApiLoadStopAfter> SelectedStopAfter { get; set; }

    [ObservableProperty]
    public partial ApiLoadChoice<TimeSpan> SelectedDuration { get; set; }

    [ObservableProperty]
    public partial ApiLoadChoice<int> SelectedIterations { get; set; }

    [ObservableProperty]
    public partial ApiLoadChoice<TimeSpan> SelectedRampUp { get; set; }

    [ObservableProperty]
    public partial ApiLoadChoice<TimeSpan> SelectedPause { get; set; }

    [ObservableProperty]
    public partial ApiLoadChoice<TimeSpan?> SelectedPercentile95 { get; set; }

    [ObservableProperty]
    public partial ApiLoadChoice<double?> SelectedErrorRate { get; set; }

    /// <summary>The run stops after a time, so the time dropdown shows rather than the iterations one.</summary>
    public bool IsTimed => SelectedStopAfter.Value == ApiLoadStopAfter.Time;

    public ObservableCollection<ApiCollection> Collections { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial ApiCollection? SelectedCollection { get; set; }

    /// <summary>"Every request in order" (a null id) first, then each request of the collection.</summary>
    public ObservableCollection<ApiLoadChoice<string?>> Requests { get; } = [];

    [ObservableProperty]
    public partial ApiLoadChoice<string?>? SelectedRequest { get; set; }

    /// <summary>The API client's environments, "No environment" first.</summary>
    public ObservableCollection<ApiEnvironment> Environments => _client.Environments;

    [ObservableProperty]
    public partial ApiEnvironment? SelectedEnvironment { get; set; }

    public bool HasCollections => Collections.Count > 0;

    partial void OnSelectedCollectionChanged(ApiCollection? value)
    {
        var previous = SelectedRequest?.Value;
        Requests.Clear();
        if (value is null)
        {
            SelectedRequest = null;
            return;
        }
        Requests.Add(new ApiLoadChoice<string?>(ApiLoadRunner.EveryRequest, null));
        foreach (var (request, name) in ApiLoadRunner.Requests(value, null))
            Requests.Add(new ApiLoadChoice<string?>((request.Method.Trim().Length == 0 ? "GET" : request.Method.Trim().ToUpperInvariant()) + "  " + name, request.Id));
        SelectedRequest = Requests.FirstOrDefault(choice => choice.Value is not null && choice.Value == previous) ?? Requests[0];
    }

    /// <summary>The load the dropdowns describe.</summary>
    public ApiLoadPlan Plan => new ApiLoadPlan
    {
        VirtualUsers = SelectedUsers.Value,
        StopAfter = SelectedStopAfter.Value,
        Duration = SelectedDuration.Value,
        Iterations = SelectedIterations.Value,
        RampUp = SelectedRampUp.Value,
        Pause = SelectedPause.Value,
        Percentile95Limit = SelectedPercentile95.Value,
        ErrorRateLimit = SelectedErrorRate.Value,
    }.Normalized();

    // ------------------------------------------------------------------ The overlay

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(CopySummaryCommand), nameof(ExportCommand))]
    public partial bool IsRunning { get; set; }

    /// <summary>The form can be changed: not while a run goes on.</summary>
    public bool CanEdit => !IsRunning;

    /// <summary>Why the run could not start, or what went wrong with saving or copying it.</summary>
    [ObservableProperty]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>The numbers on screen: the run under way, or the last one.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopySummaryCommand), nameof(ExportCommand))]
    public partial ApiLoadDisplay? Display { get; set; }

    /// <summary>"95th percentile 412 ms, 18 % slower than the last run", once a run has finished and been kept.</summary>
    [ObservableProperty]
    public partial string Comparison { get; set; } = "";

    /// <summary>Opens the overlay with the API client's collections and environments as they are now.</summary>
    [RelayCommand]
    public async Task OpenAsync()
    {
        IsOpen = true;
        await _client.InitializeAsync();
        if (!IsRunning) RefreshChoices();
    }

    [RelayCommand]
    private void Close()
    {
        // A run does not go on behind a closed overlay.
        Stop();
        IsOpen = false;
    }

    private void RefreshChoices()
    {
        var collectionId = SelectedCollection?.Id;
        var environmentId = SelectedEnvironment?.Id;
        var requestId = SelectedRequest?.Value;
        Collections.Clear();
        foreach (var collection in _client.Collections) Collections.Add(collection);
        OnPropertyChanged(nameof(HasCollections));
        // Rebuilt even when the same collection stays chosen: its requests may have changed since.
        SelectedCollection = null;
        SelectedCollection = Collections.FirstOrDefault(collection => collection.Id == collectionId) ?? Collections.FirstOrDefault();
        if (SelectedCollection is not null && SelectedCollection.Id == collectionId) SelectedRequest = Requests.FirstOrDefault(choice => choice.Value == requestId) ?? Requests[0];
        SelectedEnvironment = Environments.FirstOrDefault(environment => environmentId is not null && environment.Id == environmentId) ?? _client.ActiveEnvironment;
        if (Collections.Count == 0) Error = null;
    }

    // ------------------------------------------------------------------ Running

    private bool CanStart() => !IsRunning && SelectedCollection is not null;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (IsRunning) return;
        if (SelectedCollection is not { } collection)
        {
            Error = "There is no collection to run. Save a request into a collection in the API client first.";
            return;
        }
        Error = null;
        Comparison = "";
        Status = "";
        var environment = SelectedEnvironment is { Id.Length: > 0 } chosen ? chosen : null;
        ApiLoadRunner runner;
        try
        {
            runner = new ApiLoadRunner(collection, SelectedRequest?.Value, environment, Plan, new ApiLoadRunnerOptions { Time = _time, ResolveProxy = (request, owner) => _client.Sender.ProxyFor(request, owner) });
        }
        catch (ArgumentException exception)
        {
            Error = exception.Message;
            return;
        }
        using var stop = new CancellationTokenSource();
        using var ticks = new CancellationTokenSource();
        _stop = stop;
        IsRunning = true;
        Display = new ApiLoadDisplay(runner.Snapshot());
        ApiLoadSnapshot? final = null;
        var refreshing = RefreshAsync(runner, ticks.Token);
        try
        {
            final = await runner.RunAsync(stop.Token);
        }
        catch (ApiRequestException exception)
        {
            Error = "The load run did not start, and nothing was sent. " + exception.Message;
        }
        finally
        {
            await ticks.CancelAsync();
            await refreshing;
            _stop = null;
            IsRunning = false;
        }
        if (final is null)
        {
            Display = null;
            return;
        }
        Display = new ApiLoadDisplay(final);
        await RememberAsync(final);
    }

    private bool CanStop() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => _stop?.Cancel();

    private async Task RefreshAsync(ApiLoadRunner runner, CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(RefreshInterval, _time);
            while (await timer.WaitForNextTickAsync(cancellationToken)) Display = new ApiLoadDisplay(runner.Snapshot());
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Keeps the run in the workspace's history and says how it compares with the last one like it.</summary>
    private async Task RememberAsync(ApiLoadSnapshot final)
    {
        if (final.Totals.Completed == 0)
        {
            Comparison = "No request completed, so the run was not kept.";
            return;
        }
        var record = ApiLoadRecord.From(final);
        try
        {
            var previous = await _history.AddAsync(_workspacePath(), record, CancellationToken.None);
            Comparison = final.Stopped ? "Stopped early, so it is kept but not compared." : ApiLoadComparison.Describe(record, previous);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Comparison = "The run could not be kept for comparing with later ones: " + exception.Message;
        }
    }

    // ------------------------------------------------------------------ Afterwards

    private bool HasFinishedRun() => !IsRunning && Display is { Snapshot.Finished: true };

    [RelayCommand(CanExecute = nameof(HasFinishedRun))]
    private void CopySummary()
    {
        if (Display is not { Snapshot: { Finished: true } snapshot }) return;
        Status = _clipboard.TrySetText(ApiLoadExport.ToMarkdown(snapshot, Comparison)) ? "Copied the summary as a Markdown table." : "Another application is using the clipboard. Try again.";
    }

    [RelayCommand(CanExecute = nameof(HasFinishedRun))]
    private async Task ExportAsync()
    {
        if (Display is not { Snapshot: { Finished: true } snapshot }) return;
        var name = string.Concat((snapshot.Collection + " load run").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".csv";
        var path = await _files.SaveFileAsync("Save the load run as CSV", "CSV (*.csv)|*.csv", name);
        if (path is null) return;
        try
        {
            // With a byte order mark, so a spreadsheet reads the names as UTF-8.
            await AtomicFile.WriteAsync(path, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(ApiLoadExport.ToCsv(snapshot))]);
            Status = "Saved the load run to " + path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Error = "The load run could not be saved: " + exception.Message;
        }
    }
}

/// <summary>One row of the numbers table, as text.</summary>
public sealed class ApiLoadDisplayRow(ApiLoadFigures figures)
{
    public string Name { get; } = figures.Method.Length > 0 ? figures.Method + "  " + figures.Name : figures.Name;
    public string Requests { get; } = ApiLoadText.Count(figures.Completed);
    public string PerSecond { get; } = ApiLoadText.Rate(figures.RequestsPerSecond);
    public string Errors { get; } = ApiLoadText.Percent(figures.ErrorRate);
    public string Median { get; } = Time(figures, figures.Median);
    public string Percentile90 { get; } = Time(figures, figures.Percentile90);
    public string Percentile95 { get; } = Time(figures, figures.Percentile95);
    public string Percentile99 { get; } = Time(figures, figures.Percentile99);
    public string Slowest { get; } = Time(figures, figures.Slowest);
    public bool HasErrors { get; } = figures.Errors > 0;

    private static string Time(ApiLoadFigures figures, double milliseconds) => figures.Timed == 0 ? "–" : ApiLoadText.Milliseconds(milliseconds);
}

/// <summary>A snapshot of a run as the overlay shows it: built once per refresh, so bindings read plain text.</summary>
public sealed class ApiLoadDisplay
{
    public ApiLoadDisplay(ApiLoadSnapshot snapshot)
    {
        Snapshot = snapshot;
        Totals = new ApiLoadDisplayRow(snapshot.Totals);
        Requests = [.. snapshot.Requests.Select(row => new ApiLoadDisplayRow(row))];
        var plan = snapshot.Plan;
        var elapsed = ApiLoadText.Span(TimeSpan.FromSeconds(Math.Floor(snapshot.Elapsed.TotalSeconds)));
        Progress = snapshot.Finished
            ? (snapshot.Stopped ? "Stopped after " : "Finished in ") + elapsed + " · " + plan.Describe()
            : plan.StopAfter == ApiLoadStopAfter.Time
                ? $"{elapsed} of {ApiLoadText.Span(plan.Duration)} · {snapshot.ActiveUsers} of {plan.VirtualUsers} users sending"
                : $"{elapsed} · {snapshot.ActiveUsers} of {plan.VirtualUsers} users sending · {plan.Iterations} iterations each";
        StatusCodes = snapshot.Totals.StatusCodes.Count == 0 ? "None yet" : string.Join("  ·  ", snapshot.Totals.StatusCodes.Select(count => count.Label + " × " + ApiLoadText.Count(count.Count)));
        Failures = snapshot.Totals.Failures.Count == 0 ? "None" : string.Join("  ·  ", snapshot.Totals.Failures.Select(count => count.Label + " × " + ApiLoadText.Count(count.Count)));
        Seconds = snapshot.Seconds;
        PeakRate = snapshot.Seconds.Count == 0 ? "" : "Peak " + ApiLoadText.Count(snapshot.Seconds.Max(second => second.Requests)) + " requests a second";
        PeakPercentile = snapshot.Seconds.Count == 0 ? "" : "Highest 95th percentile in a second " + ApiLoadText.Milliseconds(snapshot.Seconds.Max(second => second.Percentile95));
    }

    public ApiLoadSnapshot Snapshot { get; }
    public string Title => Snapshot.Title;
    public string Progress { get; }
    public ApiLoadDisplayRow Totals { get; }
    /// <summary>A row per request when every request ran in order.</summary>
    public IReadOnlyList<ApiLoadDisplayRow> Requests { get; }
    public bool HasRequests => Requests.Count > 0;
    public string StatusCodes { get; }
    public string Failures { get; }
    public IReadOnlyList<ApiLoadSecond> Seconds { get; }
    public bool HasChart => Seconds.Count > 1;
    public string PeakRate { get; }
    public string PeakPercentile { get; }
    /// <summary>A verdict shows once the run has finished and when it had limits to meet.</summary>
    public bool HasVerdict => Snapshot.Finished && Snapshot.Verdict.Passed is not null;
    public bool Passed => Snapshot.Verdict.Passed == true;
    public string Verdict => Snapshot.Verdict.Text;
}
