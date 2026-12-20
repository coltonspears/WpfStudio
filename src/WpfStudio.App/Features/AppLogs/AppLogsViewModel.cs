using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.AppLogs;

namespace WpfStudio.App.Features.AppLogs;

/// <summary>What Debug › App logs… needs from the shell. Every member is called on the UI thread.</summary>
public interface IAppLogsHost
{
    /// <summary>The projects of the open solution whose logs can be shown, the startup project first; empty when nothing is open.</summary>
    IReadOnlyList<AppLogProjectChoice> AppLogProjects();
    /// <summary>When WpfStudio last started this project's app (Run, Debug, Hot Reload, live inspection); null when it has not in this session.</summary>
    DateTimeOffset? AppRunStarted(string projectPath);
    /// <summary>The active editor's file when it is one the viewer reads (.log, .clef, .json, .jsonl, .txt); null otherwise.</summary>
    string? ActiveLogDocument { get; }
    /// <summary>The solution's folder, where Browse… starts when the project has no build yet.</summary>
    string? SolutionDirectory { get; }
    /// <summary>The source files of the open solution, for a stack frame whose path is not on this machine.</summary>
    IEnumerable<string> SolutionFiles();
    CancellationToken Lifetime { get; }
    Task<string?> BrowseAppLogAsync(string? initialDirectory);
    Task ShowAppLogSourceAsync(string path, int line);
    bool CopyAppLogText(string text);
    void ShowStatus(string status);
    void AppLogsOpenChanged(bool isOpen);
    void ReportFault(Exception fault);
}

/// <summary>
/// Debug › App logs…: the log files the app writes, found from its project, read as entries in a list that holds any number of them.
/// The file is indexed in the background and followed as it grows; filters run in the background too, and a change cancels the one
/// before it. Only one piece of work touches the index at a time.
/// </summary>
public sealed partial class AppLogsViewModel : ObservableObject
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(500);
    public const int MostCategories = 500, MostGroups = 200, MostDays = 31, TopMessagesTab = 1;
    private static readonly string[] LogExtensions = [".log", ".clef", ".json", ".jsonl", ".ndjson", ".txt"];

    private readonly IAppLogsHost _host;
    private readonly TimeSpan _pollInterval;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<AppLogFileChoice> _chosen = [];
    private AppLogSession? _session;
    private CancellationTokenSource? _finding, _details, _grouping;
    private int[] _levelCounts = new int[6];
    private bool _choosing;

    /// <param name="pollInterval">How often a followed file is read for what it gained; tests make it short.</param>
    public AppLogsViewModel(IAppLogsHost host, TimeSpan? pollInterval = null)
    {
        _host = host;
        _pollInterval = pollInterval ?? DefaultPollInterval;
        Rows = new AppLogRows(ReadPage);
        Levels = [.. AppLogLevels.All.Select(level => new AppLogLevelChip(level, FiltersChanged))];
        Hours = [.. Enumerable.Range(0, 24)];
        Minutes = [.. Enumerable.Range(0, 60)];
    }

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    partial void OnIsOpenChanged(bool value)
    {
        _host.AppLogsOpenChanged(value);
        if (value) _session?.Wake();
    }

    // ------------------------------------------------------------------ Sources

    public ObservableCollection<AppLogProjectChoice> Projects { get; } = [];

    [ObservableProperty]
    public partial AppLogProjectChoice? SelectedProject { get; set; }

    partial void OnSelectedProjectChanged(AppLogProjectChoice? value)
    {
        if (_choosing) return;
        RefreshTimeRanges();
        FindLogsAsync().Forget(_host.ReportFault);
    }

    public ObservableCollection<AppLogFileChoice> Files { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRolling))]
    public partial AppLogFileChoice? SelectedFile { get; set; }

    partial void OnSelectedFileChanged(AppLogFileChoice? value)
    {
        if (_choosing || value is null) return;
        ShowSetFiles(value, value.FirstPath);
        Open(value.FirstPath);
    }

    /// <summary>The files of the selected rolling set, newest first, to read an older one.</summary>
    public ObservableCollection<AppLogSetFileChoice> SetFiles { get; } = [];
    public bool IsRolling => SelectedFile?.Set is { IsRolling: true };

    [ObservableProperty]
    public partial AppLogSetFileChoice? SelectedSetFile { get; set; }

    partial void OnSelectedSetFileChanged(AppLogSetFileChoice? value)
    {
        if (!_choosing && value is not null) Open(value.Path);
    }

    [ObservableProperty]
    public partial bool IsFinding { get; private set; }

    /// <summary>Why the list is empty: nothing open, or where the search looked.</summary>
    [ObservableProperty]
    public partial string? FindMessage { get; private set; }

    /// <summary>The active editor's log file, offered beside the list; null when the active file is not one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveFileLabel))]
    public partial string? ActiveFile { get; private set; }

    public string ActiveFileLabel => ActiveFile is null ? "" : "Open " + Path.GetFileName(ActiveFile);

    // ------------------------------------------------------------------ The open file

    [ObservableProperty]
    public partial string? FilePath { get; private set; }

    [ObservableProperty]
    public partial string FormatText { get; private set; } = "";

    /// <summary>Reading the file or filtering it: the busy sweep shows.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>What changed with the file (truncated, replaced, gone), or why it cannot be read.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    public AppLogRows Rows { get; }

    [ObservableProperty]
    public partial AppLogRowViewModel? SelectedRow { get; set; }

    partial void OnSelectedRowChanged(AppLogRowViewModel? value) => LoadDetailsAsync(value).Forget(_host.ReportFault);

    [ObservableProperty]
    public partial AppLogDetailsViewModel? Details { get; private set; }

    /// <summary>Keeps the newest entry in view; scrolling up turns it off.</summary>
    [ObservableProperty]
    public partial bool Follow { get; set; } = true;

    partial void OnFollowChanged(bool value)
    {
        UpdateStatus();
        if (value) EndRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops reading the file: what it gains waits until Pause is turned off.</summary>
    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    partial void OnIsPausedChanged(bool value)
    {
        UpdateStatus();
        if (!value) _session?.Wake();
    }

    /// <summary>Raised when the view should show the last row: new rows while following, or Follow turned on.</summary>
    public event EventHandler? EndRequested;

    // ------------------------------------------------------------------ Filters

    public IReadOnlyList<AppLogLevelChip> Levels { get; }
    public ObservableCollection<AppLogCategoryChoice> Categories { get; } = [];

    /// <summary>The chosen category; empty for all.</summary>
    [ObservableProperty]
    public partial string CategoryFilter { get; set; } = "";

    partial void OnCategoryFilterChanged(string value) => FiltersChanged();

    /// <summary>Free text: what to look for in messages, exceptions, categories and properties cannot be offered as a list.</summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    partial void OnSearchTextChanged(string value)
    {
        CheckPattern();
        FiltersChanged();
    }

    [ObservableProperty]
    public partial bool IsRegex { get; set; }

    partial void OnIsRegexChanged(bool value)
    {
        CheckPattern();
        FiltersChanged();
    }

    /// <summary>Why the pattern is not valid; while it is not, the text filter is left out.</summary>
    [ObservableProperty]
    public partial string? PatternProblem { get; private set; }

    public ObservableCollection<AppLogTimeRangeChoice> TimeRanges { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomRange))]
    public partial AppLogTimeRange TimeRange { get; set; } = AppLogTimeRange.All;

    partial void OnTimeRangeChanged(AppLogTimeRange value)
    {
        if (value == AppLogTimeRange.Custom && FromDay is null) DefaultCustomRange();
        FiltersChanged();
    }

    public bool IsCustomRange => TimeRange == AppLogTimeRange.Custom;
    /// <summary>The days the file's entries span, newest last, for the custom range's two pickers.</summary>
    public ObservableCollection<AppLogDayChoice> Days { get; } = [];
    public IReadOnlyList<int> Hours { get; }
    public IReadOnlyList<int> Minutes { get; }

    [ObservableProperty]
    public partial DateOnly? FromDay { get; set; }

    [ObservableProperty]
    public partial int FromHour { get; set; }

    [ObservableProperty]
    public partial int FromMinute { get; set; }

    [ObservableProperty]
    public partial DateOnly? ToDay { get; set; }

    [ObservableProperty]
    public partial int ToHour { get; set; } = 23;

    [ObservableProperty]
    public partial int ToMinute { get; set; } = 59;

    partial void OnFromDayChanged(DateOnly? value) => CustomRangeChanged();
    partial void OnFromHourChanged(int value) => CustomRangeChanged();
    partial void OnFromMinuteChanged(int value) => CustomRangeChanged();
    partial void OnToDayChanged(DateOnly? value) => CustomRangeChanged();
    partial void OnToHourChanged(int value) => CustomRangeChanged();
    partial void OnToMinuteChanged(int value) => CustomRangeChanged();

    /// <summary>Only the entries of one repeated message, chosen in Top messages.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroupFilter))]
    public partial string? GroupFilter { get; private set; }

    public bool HasGroupFilter => GroupFilter is not null;

    // ------------------------------------------------------------------ Top messages

    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    partial void OnSelectedTabChanged(int value)
    {
        if (value == TopMessagesTab) RegroupAsync().Forget(_host.ReportFault);
    }

    [ObservableProperty]
    public partial IReadOnlyList<AppLogGroupViewModel> Groups { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsGrouping { get; private set; }

    // ------------------------------------------------------------------ Opening

    /// <summary>Opens the view: the projects as they are now, and the newest log of the startup project unless a file is open already.</summary>
    public async Task OpenAsync()
    {
        IsOpen = true;
        ActiveFile = _host.ActiveLogDocument;
        var projects = _host.AppLogProjects();
        string? selected = SelectedProject?.Info.ProjectPath;
        _choosing = true;
        try
        {
            Projects.Clear();
            foreach (var project in projects) Projects.Add(project);
            SelectedProject = Projects.FirstOrDefault(project => string.Equals(project.Info.ProjectPath, selected, StringComparison.OrdinalIgnoreCase)) ?? Projects.FirstOrDefault();
        }
        finally
        {
            _choosing = false;
        }
        RefreshTimeRanges();
        await FindLogsAsync();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    /// <summary>WpfStudio started the app again: This run starts from now.</summary>
    public void RunStarted()
    {
        RefreshTimeRanges();
        if (TimeRange == AppLogTimeRange.ThisRun) FiltersChanged();
    }

    /// <summary>Searches the project's folders again, for a log the app has started writing since.</summary>
    [RelayCommand]
    private Task Refresh() => FindLogsAsync();

    [RelayCommand]
    private async Task BrowseAsync()
    {
        string? start = FilePath is { } open ? Path.GetDirectoryName(open) : SelectedProject?.Info.OutputFolder ?? _host.SolutionDirectory;
        if (await _host.BrowseAppLogAsync(start) is { } path) Choose(path, "chosen with Browse…");
    }

    [RelayCommand]
    private void OpenActiveFile()
    {
        if (ActiveFile is { } path) Choose(path, "the editor");
    }

    /// <summary>Whether the viewer reads a file of this kind, as the editor's Open the active file offers it.</summary>
    public static bool IsLogFile(string? path) => path is not null && LogExtensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    private void Choose(string path, string origin)
    {
        var choice = AppLogFileChoice.Chosen(path, origin);
        _chosen.RemoveAll(other => string.Equals(other.Path, choice.Path, StringComparison.OrdinalIgnoreCase));
        _chosen.Insert(0, choice);
        var shown = Files.FirstOrDefault(file => string.Equals(file.Path, choice.Path, StringComparison.OrdinalIgnoreCase));
        if (shown is not null) Files.Remove(shown);
        Files.Insert(0, choice);
        SelectedFile = choice;
    }

    /// <summary>The project's log files, found in the background; the first opens unless the open file is among them.</summary>
    private async Task FindLogsAsync()
    {
        _finding?.Cancel();
        if (SelectedProject is not { } project)
        {
            ShowFiles([]);
            FindMessage = "Open a solution to find its app's logs, or choose a log file with Browse…";
            return;
        }
        var finding = _finding = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        var runStarted = _host.AppRunStarted(project.Info.ProjectPath);
        IsFinding = true;
        try
        {
            var found = await Task.Run(() => AppLogDiscovery.Find(project.Info, runStarted, finding.Token), finding.Token);
            if (finding.IsCancellationRequested) return;
            ShowFiles([.. found.Sets.Select(set => AppLogFileChoice.Found(set, runStarted))]);
            FindMessage = found.Sets.Count > 0 ? (found.Truncated ? "The search stopped at its limits; a log deeper in the folders may be missing." : null)
                : found.Searched.Count == 0 ? $"{project.Name} has no build output yet. Run it, then Refresh, or choose a log file with Browse…"
                : $"No log files found for {project.Name}. Searched {string.Join(", ", found.Searched.Take(4))}{(found.Searched.Count > 4 ? $" and {found.Searched.Count - 4} more folders" : "")}.";
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(_finding, finding))
            {
                IsFinding = false;
                _finding = null;
            }
            finding.Dispose();
        }
    }

    private void ShowFiles(IReadOnlyList<AppLogFileChoice> found)
    {
        string? open = FilePath;
        _choosing = true;
        try
        {
            Files.Clear();
            foreach (var file in _chosen) Files.Add(file);
            foreach (var file in found) Files.Add(file);
            // The open file stays open; its entry in the list is selected again.
            SelectedFile = open is null ? null : Files.FirstOrDefault(file => file.Set is { } set
                ? set.Files.Any(each => string.Equals(each.Path, open, StringComparison.OrdinalIgnoreCase))
                : string.Equals(file.Path, open, StringComparison.OrdinalIgnoreCase));
            ShowSetFiles(SelectedFile, open);
        }
        finally
        {
            _choosing = false;
        }
        // Nothing open yet, or the open file is not in this project's list: its newest log opens.
        if (SelectedFile is null && found.Count > 0) SelectedFile = found[0];
    }

    /// <summary>The files of a rolling set, with the open one selected, without opening anything.</summary>
    private void ShowSetFiles(AppLogFileChoice? choice, string? open)
    {
        bool choosing = _choosing;
        _choosing = true;
        SetFiles.Clear();
        if (choice?.Set is { IsRolling: true } set)
            foreach (var file in set.Files) SetFiles.Add(new(file.Path, $"{Path.GetFileName(file.Path)} · {AppLogText.Size(file.Size)} · {AppLogText.When(file.LastWrite)}"));
        SelectedSetFile = SetFiles.FirstOrDefault(file => string.Equals(file.Path, open, StringComparison.OrdinalIgnoreCase));
        _choosing = choosing;
    }

    /// <summary>Reads <paramref name="path"/> from its start and follows it; the file open before stops being read.</summary>
    private void Open(string path)
    {
        if (_session is { } current && string.Equals(current.Index.Path, path, StringComparison.OrdinalIgnoreCase)) return;
        _session?.Stop();
        _details?.Cancel();
        _grouping?.Cancel();
        Rows.Reset([]);
        Details = null;
        Groups = [];
        Notice = null;
        GroupFilter = null;
        FormatText = "";
        _levelCounts = new int[6];
        Categories.Clear();
        Days.Clear();
        _choosing = true;
        CategoryFilter = "";
        _choosing = false;
        var session = _session = new AppLogSession(new AppLogIndex(path), _host.Lifetime);
        FilePath = path;
        UpdateCounts();
        PumpAsync(session).Forget(_host.ReportFault);
    }

    // ------------------------------------------------------------------ Reading and filtering

    /// <summary>
    /// The open file's loop: reads what it gained (unless paused or closed), filters the new entries or, after a filter changed, all of
    /// them, and shows the result; then waits for the next poll or the next change.
    /// </summary>
    private async Task PumpAsync(AppLogSession session)
    {
        try
        {
            await ReadAndFollowAsync(session);
        }
        finally
        {
            if (ReferenceEquals(_session, session)) IsBusy = false;
        }
    }

    private async Task ReadAndFollowAsync(AppLogSession session)
    {
        var token = session.Life.Token;
        while (!token.IsCancellationRequested)
        {
            bool read = !session.HasRead || (IsOpen && !IsPaused);
            if (read || session.NeedsFull)
            {
                bool full = session.NeedsFull;
                session.NeedsFull = false;
                var query = Query();
                using var work = session.Work = CancellationTokenSource.CreateLinkedTokenSource(token);
                int from = session.FilteredUpTo;
                if (full || !session.HasRead) IsBusy = true;
                AppLogPass pass;
                try
                {
                    pass = await UnderGateAsync(() => AppLogPass.Run(session.Index, read, full, from, query, work.Token), work.Token);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    session.NeedsFull = true;
                    continue;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    IsBusy = false;
                    Notice = ex is FileNotFoundException or DirectoryNotFoundException
                        ? $"{Path.GetFileName(session.Index.Path)} is gone; a rolling log may have moved on. Refresh finds the newest file."
                        : $"{Path.GetFileName(session.Index.Path)} could not be read: {ex.Message}";
                    session.HasRead = session.Failed = true;
                    await session.NapAsync(_pollInterval * 4);
                    continue;
                }
                finally
                {
                    session.Work = null;
                }
                if (token.IsCancellationRequested) return;
                if (pass.Change.Reason is { } reason) Notice = reason;
                else if (session.Failed) Notice = null;
                session.Failed = false;
                // A filter changed while this ran: its result is for the filters before, and the next pass filters everything.
                if (session.NeedsFull) continue;
                Apply(session, pass);
                session.HasRead = true;
                IsBusy = false;
            }
            await session.NapAsync(_pollInterval);
        }
    }

    private void Apply(AppLogSession session, AppLogPass pass)
    {
        int before = Rows.Count;
        if (pass.Full)
        {
            _levelCounts = [.. pass.Body.LevelCounts.Zip(pass.Tail.LevelCounts, (a, b) => a + b)];
            Rows.Reset(pass.Body.Positions.Concat(pass.Tail.Positions));
            ShowCategories(pass.Categories, rebuild: true);
            ShowDays(pass.First, pass.Last);
            if (SelectedTab == TopMessagesTab) RegroupAsync().Forget(_host.ReportFault);
        }
        else if (pass.Start < pass.Count)
        {
            // The last entry was read again (it grew, or its end arrived): it is counted and filtered again.
            if (pass.Start < session.FilteredUpTo)
            {
                if (session.LastCounted is { } level) _levelCounts[(int)level]--;
                Rows.Reread(pass.Start, pass.Body.Positions.Contains(pass.Start) || pass.Tail.Positions.Contains(pass.Start));
                if (Details?.Entry.Index == pass.Start && SelectedRow is { } selected) LoadDetailsAsync(selected).Forget(_host.ReportFault);
            }
            for (int level = 0; level < _levelCounts.Length; level++) _levelCounts[level] += pass.Body.LevelCounts[level] + pass.Tail.LevelCounts[level];
            Rows.Append(pass.Body.Positions);
            Rows.Append(pass.Tail.Positions);
            ShowCategories(pass.Categories, rebuild: false);
            if (pass.Last is { } last && (Days.Count == 0 || DateOnly.FromDateTime(last.ToLocalTime().DateTime) > Days[^1].Day)) ShowDays(pass.First, last);
        }
        if (pass.Full || pass.Start < pass.Count) session.LastCounted = pass.TailLevel;
        session.FilteredUpTo = pass.Count;
        session.Totals = pass.Totals;
        FormatText = pass.Format;
        UpdateCounts();
        if (Follow && (pass.Full || Rows.Count != before)) EndRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task<T> UnderGateAsync<T>(Func<T> work, CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try
        {
            return await Task.Run(work, token);
        }
        finally
        {
            _gate.Release();
        }
    }

    private AppLogQuery Query()
    {
        var (since, until) = Range();
        return new()
        {
            Levels = Levels.All(chip => chip.IsChecked) ? null : Levels.Where(chip => chip.IsChecked).Select(chip => chip.Level).ToHashSet(),
            Category = CategoryFilter is { Length: > 0 } category ? category : null,
            Text = SearchText.Length == 0 || (IsRegex && PatternProblem is not null) ? null : SearchText,
            IsRegex = IsRegex,
            Since = since,
            Until = until,
            GroupKey = GroupFilter,
        };
    }

    private (DateTimeOffset? Since, DateTimeOffset? Until) Range() => TimeRange switch
    {
        AppLogTimeRange.ThisRun when SelectedProject is { } project => (_host.AppRunStarted(project.Info.ProjectPath), null),
        AppLogTimeRange.LastFiveMinutes => (DateTimeOffset.Now.AddMinutes(-5), null),
        AppLogTimeRange.LastHour => (DateTimeOffset.Now.AddHours(-1), null),
        AppLogTimeRange.Custom => (At(FromDay, FromHour, FromMinute), At(ToDay, ToHour, ToMinute)?.AddMinutes(1).AddTicks(-1)),
        _ => (null, null),
    };

    private static DateTimeOffset? At(DateOnly? day, int hour, int minute) =>
        day is { } date ? new DateTimeOffset(DateTime.SpecifyKind(date.ToDateTime(new TimeOnly(Math.Clamp(hour, 0, 23), Math.Clamp(minute, 0, 59))), DateTimeKind.Local)) : null;

    private void FiltersChanged()
    {
        if (_choosing) return;
        _session?.Refilter();
        UpdateStatus();
    }

    private void CustomRangeChanged()
    {
        if (TimeRange == AppLogTimeRange.Custom) FiltersChanged();
    }

    private void CheckPattern() => PatternProblem = IsRegex ? AppLogSearch.PatternProblem(SearchText) : null;

    private void RefreshTimeRanges()
    {
        var started = SelectedProject is { } project ? _host.AppRunStarted(project.Info.ProjectPath) : null;
        var wanted = new List<AppLogTimeRangeChoice> { new(AppLogTimeRange.All, "All time") };
        if (started is { } run) wanted.Add(new(AppLogTimeRange.ThisRun, $"This run (since {run.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)})"));
        wanted.Add(new(AppLogTimeRange.LastFiveMinutes, "Last 5 minutes"));
        wanted.Add(new(AppLogTimeRange.LastHour, "Last hour"));
        wanted.Add(new(AppLogTimeRange.Custom, "Custom range"));
        if (TimeRanges.SequenceEqual(wanted)) return;
        var range = TimeRange;
        _choosing = true;
        TimeRanges.Clear();
        foreach (var choice in wanted) TimeRanges.Add(choice);
        _choosing = false;
        // This run without a run: every entry, rather than none.
        TimeRange = wanted.Any(choice => choice.Range == range) ? range : AppLogTimeRange.All;
        OnPropertyChanged(nameof(TimeRange));
    }

    private void ShowDays(DateTimeOffset? first, DateTimeOffset? last)
    {
        var to = DateOnly.FromDateTime((last ?? DateTimeOffset.Now).ToLocalTime().DateTime);
        var from = first is { } start ? DateOnly.FromDateTime(start.ToLocalTime().DateTime) : to;
        if (to.DayNumber - from.DayNumber >= MostDays) from = to.AddDays(-(MostDays - 1));
        if (from > to) from = to;
        if (Days.Count > 0 && Days[0].Day == from && Days[^1].Day == to) return;
        // Clearing the list empties the day pickers bound to it: the days chosen are put back.
        var (fromDay, toDay) = (FromDay, ToDay);
        _choosing = true;
        Days.Clear();
        for (var day = from; day <= to; day = day.AddDays(1)) Days.Add(new(day, day.ToString("ddd yyyy-MM-dd", CultureInfo.CurrentCulture)));
        FromDay = fromDay;
        ToDay = toDay;
        _choosing = false;
        OnPropertyChanged(nameof(FromDay));
        OnPropertyChanged(nameof(ToDay));
    }

    private void DefaultCustomRange()
    {
        if (Days.Count == 0) ShowDays(null, null);
        _choosing = true;
        FromDay = Days[0].Day;
        FromHour = 0;
        FromMinute = 0;
        ToDay = Days[^1].Day;
        ToHour = 23;
        ToMinute = 59;
        _choosing = false;
    }

    private void ShowCategories(IReadOnlyList<(string Name, int Count)> found, bool rebuild)
    {
        if (rebuild || Categories.Count == 0)
        {
            _choosing = true;
            // Clearing the list empties the picker bound to it (the binding writes null): the category chosen is put back.
            string wanted = CategoryFilter ?? "";
            Categories.Clear();
            Categories.Add(new("") { Count = found.Sum(category => category.Count) });
            foreach (var (name, count) in found.OrderByDescending(category => category.Count).ThenBy(category => category.Name, StringComparer.Ordinal).Take(MostCategories))
                Categories.Add(new(name) { Count = count });
            CategoryFilter = Categories.Any(category => category.Name == wanted) ? wanted : "";
            _choosing = false;
            OnPropertyChanged(nameof(CategoryFilter));
            return;
        }
        var shown = Categories.ToDictionary(category => category.Name, StringComparer.Ordinal);
        foreach (var (name, count) in found)
        {
            if (shown.TryGetValue(name, out var choice)) choice.Count = count;
            else if (Categories.Count <= MostCategories) Categories.Add(new(name) { Count = count });
        }
        Categories[0].Count = found.Sum(category => category.Count);
    }

    private void UpdateCounts()
    {
        foreach (var chip in Levels) chip.Count = _levelCounts[(int)chip.Level];
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (_session is not { } session)
        {
            StatusText = "";
            return;
        }
        var totals = session.Totals;
        int total = totals.Sum(), errors = totals[(int)AppLogLevel.Error] + totals[(int)AppLogLevel.Fatal];
        string entries = Rows.Count == total ? AppLogText.Count(total, "entry", "entries") : $"{Rows.Count:N0} of {AppLogText.Count(total, "entry", "entries")}";
        StatusText = entries + (errors > 0 ? " · " + AppLogText.Count(errors, "error", "errors") : "") + (IsPaused ? " · paused" : Follow ? " · following" : "");
    }

    // ------------------------------------------------------------------ Rows, details and groups

    private void ReadPage(int generation, int page, int[] positions) => ReadPageAsync(generation, page, positions).Forget(_host.ReportFault);

    private async Task ReadPageAsync(int generation, int page, int[] positions)
    {
        if (_session is not { } session) return;
        IReadOnlyList<AppLogRowData> rows;
        try
        {
            rows = await UnderGateAsync(() => ReadRows(session.Index, positions, session.Life.Token), session.Life.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Rows.Failed(generation, page);
            return;
        }
        if (ReferenceEquals(_session, session)) Rows.Fill(generation, rows, page);
    }

    private static List<AppLogRowData> ReadRows(AppLogIndex index, int[] positions, CancellationToken token) =>
        [.. index.Read(positions.Where(position => position < index.Count), token).Select(entry => new AppLogRowData(entry.Index, entry.Time, entry.TimeHasOffset, entry.Level, entry.Category,
            entry.Message.Length > 0 || entry.Exception is not { } exception ? entry.FirstLine : FirstLine(exception), entry.Exception is not null))];

    private static string FirstLine(string text) => text.IndexOfAny(['\r', '\n']) is var end and >= 0 ? text[..end] : text;

    private async Task LoadDetailsAsync(AppLogRowViewModel? row)
    {
        _details?.Cancel();
        if (row is null || _session is not { } session)
        {
            Details = null;
            return;
        }
        var loading = _details = CancellationTokenSource.CreateLinkedTokenSource(session.Life.Token);
        try
        {
            var entry = await UnderGateAsync(() => row.Position < session.Index.Count ? session.Index.Read(row.Position) : null, loading.Token);
            if (!loading.IsCancellationRequested) Details = entry is null ? null : new AppLogDetailsViewModel(entry);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = $"The entry could not be read: {ex.Message}";
        }
    }

    private async Task RegroupAsync()
    {
        _grouping?.Cancel();
        if (_session is not { } session) return;
        var grouping = _grouping = CancellationTokenSource.CreateLinkedTokenSource(session.Life.Token);
        // Every message the other filters keep, so a group chosen before does not hide the rest.
        var query = Query() with { GroupKey = null };
        IsGrouping = true;
        try
        {
            var groups = await UnderGateAsync(() =>
            {
                var matches = AppLogSearch.Run(session.Index, query, cancellationToken: grouping.Token);
                return AppLogSearch.Group(session.Index.Read(matches.Positions, grouping.Token), MostGroups, grouping.Token);
            }, grouping.Token);
            if (!grouping.IsCancellationRequested) Groups = [.. groups.Select(group => new AppLogGroupViewModel(group))];
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = $"The messages could not be grouped: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_grouping, grouping)) IsGrouping = false;
        }
    }

    /// <summary>Shows only the entries of one repeated message, in the Entries tab.</summary>
    [RelayCommand]
    private void ShowGroup(AppLogGroupViewModel? group)
    {
        if (group is null || group.IsOther) return;
        GroupFilter = group.Key;
        SelectedTab = 0;
        FiltersChanged();
    }

    [RelayCommand]
    private void ClearGroupFilter()
    {
        GroupFilter = null;
        FiltersChanged();
    }

    [RelayCommand]
    private void CopyEntry()
    {
        if (Details is { } details) _host.ShowStatus(_host.CopyAppLogText(details.Entry.ToText()) ? "Copied the entry" : "The clipboard is in use by another application. Try again.");
    }

    [RelayCommand]
    private void CopyJson()
    {
        if (Details is { IsJson: true } details) _host.ShowStatus(_host.CopyAppLogText(details.Json()) ? "Copied the entry as JSON" : "The clipboard is in use by another application. Try again.");
    }

    /// <summary>Opens a frame's file at its line: the path the build wrote when it is on this machine, else the solution's file with that name.</summary>
    [RelayCommand]
    private async Task OpenFrameAsync(AppLogFrameViewModel? frame)
    {
        if (frame is not { HasSource: true, File: { } file }) return;
        var solutionFiles = _host.SolutionFiles().ToArray();
        string? path = await Task.Run(() => File.Exists(file) ? file : AppLogSourceMatch.Find(file, solutionFiles), _host.Lifetime);
        if (path is null)
        {
            _host.ShowStatus($"{Path.GetFileName(file)} is neither at {file} on this machine nor in the solution");
            return;
        }
        await _host.ShowAppLogSourceAsync(path, frame.Line);
    }

    /// <summary>The open file's state: its index, the loop that reads it, and how far the filters have gone.</summary>
    private sealed class AppLogSession(AppLogIndex index, CancellationToken lifetime)
    {
        private TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public AppLogIndex Index { get; } = index;
        public CancellationTokenSource Life { get; } = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        public CancellationTokenSource? Work { get; set; }
        public bool NeedsFull { get; set; } = true;
        public bool HasRead { get; set; }
        /// <summary>The last pass could not read the file; the notice that says so goes once it can.</summary>
        public bool Failed { get; set; }
        /// <summary>The entries filtered so far: the next pass filters from here.</summary>
        public int FilteredUpTo { get; set; }
        /// <summary>The level the last entry was counted under, to count it again when it is read again.</summary>
        public AppLogLevel? LastCounted { get; set; }
        public IReadOnlyList<int> Totals { get; set; } = new int[6];

        public void Wake() => _wake.TrySetResult();

        public void Refilter()
        {
            NeedsFull = true;
            Work?.Cancel();
            Wake();
        }

        public void Stop()
        {
            Life.Cancel();
            Wake();
        }

        public async Task NapAsync(TimeSpan interval)
        {
            var wake = _wake.Task;
            if (!wake.IsCompleted) await Task.WhenAny(wake, Task.Delay(interval, Life.Token));
            if (wake.IsCompleted) _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}

/// <summary>One pass over the open file, run in the background: what it gained, and the filters' result for what changed.</summary>
internal sealed record AppLogPass(AppLogIndexChange Change, bool Full, int Start, int Count, AppLogMatches Body, AppLogMatches Tail, AppLogLevel? TailLevel,
    IReadOnlyList<(string Name, int Count)> Categories, IReadOnlyList<int> Totals, DateTimeOffset? First, DateTimeOffset? Last, string Format)
{
    public static AppLogPass Run(AppLogIndex index, bool read, bool full, int from, AppLogQuery query, CancellationToken token)
    {
        var change = read ? index.Update(token) : new AppLogIndexChange(false, index.Count, index.Count, null);
        full |= change.Reset;
        int count = index.Count;
        int start = full ? 0 : Math.Min(from, change.FirstChanged);
        // Only the last entry can change in place; anything more is filtered again from the start.
        if (!full && start < from - 1)
        {
            full = true;
            start = 0;
        }
        // The last entry is filtered on its own, so the next pass knows how it was counted if it grows.
        int split = Math.Max(start, count - 1);
        var body = AppLogSearch.Run(index, query, start, split, token);
        var tail = AppLogSearch.Run(index, query, split, count, token);
        int tailLevel = tail.LevelCounts.ToList().FindIndex(each => each > 0);
        string format = AppLogFormatDetector.Describe(index.Format);
        // A file larger than the index reads is read from near its end; the line says so.
        if (index.StartOffset > 0) format += $" · only its last {AppLogText.Size(index.Length - index.StartOffset)} of {AppLogText.Size(index.Length)} are read";
        return new(change, full, start, count, body, tail, tailLevel >= 0 ? (AppLogLevel)tailLevel : null, index.Categories(), index.LevelCounts(),
            TimeOf(index, 0, 1), TimeOf(index, count - 1, -1), format);
    }

    /// <summary>The first or last entry's time, looking a little way in when it has none.</summary>
    private static DateTimeOffset? TimeOf(AppLogIndex index, int start, int step)
    {
        for (int position = start, seen = 0; position >= 0 && position < index.Count && seen < 1000; position += step, seen++)
            if (index[position].Time is { } time) return time;
        return null;
    }
}
