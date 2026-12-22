using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// A column of the data file in the runner's preview: whether a request of the run refers to it as <c>{{name}}</c>, or
/// whether it is the expectedStatus column the run checks each response's status against.
/// </summary>
public sealed class ApiDataRunColumnViewModel(string name, bool used, bool checksStatus = false)
{
    public string Name { get; } = name;
    public bool IsUsed { get; } = used || checksStatus;
    public bool ChecksStatus { get; } = checksStatus;
    public bool IsSecret { get; } = ApiDataRunFile.LooksSecret(name);
    public string Usage => ChecksStatus ? "status check" : IsUsed ? "used" : "unused";

    public string ToolTip => (ChecksStatus ? "Each response's status is checked against this column, as an extra test."
            : IsUsed ? $"A request of this run uses {{{{{Name}}}}}." : $"No request of this run uses {{{{{Name}}}}}, so its values are not sent.")
        + (IsSecret ? " Its values are hidden here and in saved results, since the name looks secret." : "");
}

/// <summary>A value in the preview: one line of it, and the whole of it as a tooltip.</summary>
public sealed record ApiDataRunCell(string Text, string ToolTip);

/// <summary>A row of the data file in the runner's preview.</summary>
public sealed record ApiDataRunPreviewRow(int Number, IReadOnlyList<ApiDataRunCell> Cells);

/// <summary>The header of a data row's results in the runner's list: the row's number and first two values, and how its requests went.</summary>
public sealed partial class ApiDataRunGroupViewModel(int index, string title) : ObservableObject
{
    private int _passed;
    private int _failed;
    private int _errors;

    /// <summary>The row, by index from 0.</summary>
    public int Index { get; } = index;

    [ObservableProperty]
    public partial string Title { get; set; } = title;

    /// <summary>"2 requests passed", "1 of 2 failed".</summary>
    [ObservableProperty]
    public partial string Outcome { get; private set; } = "";

    [ObservableProperty]
    public partial string Tone { get; private set; } = "Success";

    internal void Add(RequestRunResult result)
    {
        if (result.Outcome == RunOutcome.Passed) _passed++;
        else if (result.Outcome == RunOutcome.Failed) _failed++;
        else _errors++;
        var count = _passed + _failed + _errors;
        Outcome = _failed + _errors == 0 ? (count == 1 ? "1 request passed" : $"{count} requests passed") : $"{_failed + _errors} of {count} failed";
        Tone = _errors > 0 ? "ServerError" : _failed > 0 ? "ClientError" : "Success";
    }
}

/// <summary>
/// The Data row of the collection runner: a CSV or JSON file whose rows become the run's passes. It shows the first
/// rows, which columns the requests use, and the variables the requests use that nothing defines; it picks the rows to
/// run; and it remembers the file and the rows that failed, per collection and solution, for the next time the runner opens.
/// </summary>
public sealed partial class ApiDataRunViewModel : ObservableObject
{
    public const int PreviewRows = 20;
    public const int PreviewColumns = 40;
    private const int MaxCellCharacters = 120;
    private const int MaxToolTipCharacters = 1000;
    private readonly ApiRunnerViewModel _runner;
    private readonly ApiClientViewModel _owner;
    private readonly IMessenger _messenger;
    private readonly ApiDataRunSettings _settings;
    private CancellationTokenSource? _loading;
    private Task _load = Task.CompletedTask;
    private (long Length, DateTime WrittenUtc) _stamp;

    internal ApiDataRunViewModel(ApiRunnerViewModel runner, ApiClientViewModel owner, IMessenger? messenger = null)
    {
        _runner = runner;
        _owner = owner;
        _messenger = messenger ?? owner.Messenger;
        _settings = owner.DataRunSettings;
        Restoring = RestoreAsync();
        Restoring.Forget();
    }

    /// <summary>The reading of the file this collection last ran with, which starts when the runner opens.</summary>
    public Task Restoring { get; }

    public ObservableCollection<ApiDataRunColumnViewModel> Columns { get; } = [];
    public ObservableCollection<ApiDataRunPreviewRow> Preview { get; } = [];

    /// <summary>The file in use, or null for a run that repeats the same values.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFile))]
    [NotifyPropertyChangedFor(nameof(RowCount))]
    [NotifyPropertyChangedFor(nameof(LastRow))]
    [NotifyPropertyChangedFor(nameof(Summary))]
    [NotifyPropertyChangedFor(nameof(PreviewNote))]
    [NotifyPropertyChangedFor(nameof(HasSecretColumns))]
    [NotifyPropertyChangedFor(nameof(SelectedRows))]
    [NotifyPropertyChangedFor(nameof(SelectionText))]
    [NotifyPropertyChangedFor(nameof(IterationsText))]
    public partial ApiDataRunFile? DataFile { get; private set; }

    /// <summary>The file's path, also while it could not be read, so the problem can be put right.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPath))]
    [NotifyCanExecuteChangedFor(nameof(ClearCommand))]
    public partial string FilePath { get; private set; } = "";

    /// <summary>Why the file cannot be used, with its line when it is malformed.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    /// <summary>What was read in a way people may not expect, such as rows left out or nested JSON used as text.</summary>
    [ObservableProperty]
    public partial string Notes { get; private set; } = "";

    /// <summary>The variables the requests use that are not in the file and that no environment or collection defines.</summary>
    [ObservableProperty]
    public partial string MissingVariables { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedRows))]
    [NotifyPropertyChangedFor(nameof(SelectionText))]
    [NotifyPropertyChangedFor(nameof(IterationsText))]
    public partial int FromRow { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedRows))]
    [NotifyPropertyChangedFor(nameof(SelectionText))]
    [NotifyPropertyChangedFor(nameof(IterationsText))]
    public partial int ToRow { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedRows))]
    [NotifyPropertyChangedFor(nameof(SelectionText))]
    [NotifyPropertyChangedFor(nameof(IterationsText))]
    public partial bool OnlyFailed { get; set; }

    /// <summary>Rows, by index, where a request failed or could not be sent in the last run with this file.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailedRows))]
    [NotifyPropertyChangedFor(nameof(FailedRowsText))]
    [NotifyPropertyChangedFor(nameof(SelectedRows))]
    [NotifyPropertyChangedFor(nameof(SelectionText))]
    [NotifyPropertyChangedFor(nameof(IterationsText))]
    public partial IReadOnlyList<int> FailedRows { get; private set; } = [];

    /// <summary>Shows the values of columns whose names look secret, here only: saved results always hide them.</summary>
    [ObservableProperty]
    public partial bool ShowSecrets { get; set; }

    public bool HasFile => DataFile is not null;
    public bool HasPath => FilePath.Length > 0;
    public int RowCount => DataFile?.Rows.Count ?? 0;
    /// <summary>The highest row number the From and To boxes take.</summary>
    public int LastRow => Math.Max(1, RowCount);
    public string Summary => DataFile?.Summary ?? "";
    public bool HasFailedRows => FailedRows.Count > 0;
    /// <summary>A column's name looks secret, so its values are hidden until Show hidden values is chosen.</summary>
    public bool HasSecretColumns => DataFile?.Columns.Any(ApiDataRunFile.LooksSecret) == true;
    public string FailedRowsText => FailedRows.Count == 0 ? "No row failed in the last run with this file." : "Rows that failed last time: " + Numbers(FailedRows);

    public string PreviewNote => DataFile is null ? "" : (DataFile.Rows.Count > PreviewRows ? $"The first {PreviewRows} of {DataFile.Rows.Count:N0} rows." : "")
        + (DataFile.Columns.Count > PreviewColumns ? $" The first {PreviewColumns} of {DataFile.Columns.Count} columns." : "");

    /// <summary>The rows, by index, that Run sends.</summary>
    public IReadOnlyList<int> SelectedRows => DataFile is null ? [] : ApiDataRunRows.Select(RowCount, FromRow, ToRow, OnlyFailed ? FailedRows : null);

    /// <summary>"Every row", "Rows 3 to 8", or why no row would be sent.</summary>
    public string SelectionText
    {
        get
        {
            if (DataFile is null) return "";
            if (RowCount == 0) return "The file has no rows.";
            var selected = SelectedRows.Count;
            if (OnlyFailed && FailedRows.Count == 0) return "No row failed last time.";
            if (Math.Clamp(ToRow, 1, RowCount) < Math.Clamp(FromRow, 1, RowCount)) return "From row is after To row.";
            if (OnlyFailed) return selected == 0 ? "No row that failed last time is in this range." : selected == 1 ? "The row that failed last time" : "The rows that failed last time";
            return FromRow <= 1 && ToRow >= RowCount ? "Every row" : $"Rows {Math.Clamp(FromRow, 1, RowCount)} to {Math.Clamp(ToRow, 1, RowCount)}";
        }
    }

    /// <summary>What the iterations box says while a file is set: the passes are the rows.</summary>
    public string IterationsText => DataFile is null ? "" : SelectedRows.Count == 0 ? "No rows" : $"{SelectionText} ({SelectedRows.Count:N0})";

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(SelectedRows) or nameof(DataFile))
        {
            _messenger.Send(new ApiDataRunChangedMessage(this, e.PropertyName));
        }
    }

    partial void OnShowSecretsChanged(bool value)
    {
        RebuildPreview();
        _messenger.Send(new ApiDataRunChangedMessage(this, nameof(ShowSecrets)));
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var folder = FilePath.Length > 0 ? Path.GetDirectoryName(FilePath) : null;
        if (await _owner.PickDataFileAsync(folder is not null && Directory.Exists(folder) ? folder : null) is not { } path) return;
        await LoadAsync(path);
    }

    /// <summary>Reads a data file and makes it the run's; a file that cannot be used is reported and not kept.</summary>
    public Task LoadAsync(string path) => _load = LoadAsync(path, remembered: null);

    /// <summary>Waits for the remembered file, or one just chosen, to be read, so a run started at once still uses it.</summary>
    internal async Task SettledAsync()
    {
        await Restoring;
        await _load;
    }

    private async Task LoadAsync(string path, ApiDataRunMemory? remembered)
    {
        // A load still running is superseded. Its source is cancelled, not disposed: the read may still hold its token.
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        var token = loading.Token;
        IsLoading = true;
        FilePath = path;
        Problem = "";
        try
        {
            // Off the UI thread: a file can be 10 MB.
            var (file, stamp) = await Task.Run(async () =>
            {
                var read = await ApiDataRunFile.ReadAsync(path, token).ConfigureAwait(false);
                var info = new FileInfo(path);
                return (read, (info.Length, info.LastWriteTimeUtc));
            }, token);
            if (token.IsCancellationRequested) return;
            _stamp = stamp;
            Show(file);
            FailedRows = remembered?.FailedRowsIn(new FileInfo(path)) ?? [];
            if (remembered is null) await RememberAsync([]);
        }
        catch (Exception exception) when (exception is ApiDataRunFileException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (token.IsCancellationRequested) return;
            Show(null);
            Problem = (exception is FileNotFoundException ? "The data file is not there any more." : Path.GetFileName(path) + " cannot be used. " + exception.Message)
                + " Choose another file, or Clear to run without one.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_loading, loading)) IsLoading = false;
        }
    }

    /// <summary>Runs without a data file again, and forgets the file for this collection.</summary>
    [RelayCommand(CanExecute = nameof(HasPath))]
    private async Task ClearAsync()
    {
        _loading?.Cancel();
        IsLoading = false;
        FilePath = "";
        Problem = "";
        Show(null);
        await ForgetAsync();
    }

    /// <summary>After a run with this file: which rows failed, for "Only rows that failed last time", here and next time.</summary>
    internal Task RunFinishedAsync(RunReport report)
    {
        if (report.Data is null || !ReferenceEquals(report.Data, DataFile)) return Task.CompletedTask;
        FailedRows = ApiDataRunRows.Failed(report);
        // Once none fails, the choice no longer selects anything: the next run is of the range again.
        if (FailedRows.Count == 0) OnlyFailed = false;
        return RememberAsync(FailedRows);
    }

    /// <summary>The header of a row's group in the results: its number and its first two values.</summary>
    internal string RowTitle(ApiDataRunFile file, int index)
    {
        if (index < 0 || index >= file.Rows.Count) return "Row " + (index + 1).ToString(CultureInfo.CurrentCulture);
        var row = file.Rows[index];
        var values = Enumerable.Range(0, Math.Min(2, file.Columns.Count)).Select(column => Display(file.Columns[column], row.Values[column]));
        return string.Join("  ·  ", values.Prepend("Row " + row.Number.ToString("N0", CultureInfo.CurrentCulture)));
    }

    private void Show(ApiDataRunFile? file)
    {
        DataFile = file;
        FailedRows = [];
        OnlyFailed = false;
        FromRow = 1;
        ToRow = Math.Max(1, file?.Rows.Count ?? 1);
        Columns.Clear();
        MissingVariables = "";
        Notes = file is null ? "" : string.Join(" ", file.Warnings);
        if (file is not null)
        {
            var usage = ApiDataRunUsage.Analyze(_runner.Collection, _runner.Folder, _owner.CurrentEnvironment, file.Columns);
            var status = file.ExpectedStatusIndex;
            for (var column = 0; column < file.Columns.Count && column < PreviewColumns; column++)
                Columns.Add(new ApiDataRunColumnViewModel(file.Columns[column], usage.IsUsed(file.Columns[column]), column == status));
            if (usage.Missing.Count > 0)
                MissingVariables = (usage.Missing.Count == 1 ? "This variable is" : "These variables are") + " used by the requests, but not in the file, and no environment defines "
                    + (usage.Missing.Count == 1 ? "it: " : "them: ") + string.Join(", ", usage.Missing.Select(name => "{{" + name + "}}")) + ".";
        }
        RebuildPreview();
    }

    private void RebuildPreview()
    {
        Preview.Clear();
        if (DataFile is not { } file) return;
        foreach (var row in file.Rows.Take(PreviewRows))
        {
            var cells = new List<ApiDataRunCell>(Math.Min(file.Columns.Count, PreviewColumns));
            for (var column = 0; column < file.Columns.Count && column < PreviewColumns; column++)
            {
                var text = Display(file.Columns[column], row.Values[column]);
                cells.Add(new ApiDataRunCell(OneLine(text), text.Length > MaxToolTipCharacters ? text[..MaxToolTipCharacters] + "…" : text));
            }
            Preview.Add(new ApiDataRunPreviewRow(row.Number, cells));
        }
    }

    private string Display(string column, string? value) => value is null ? "–" : ApiDataRunFile.LooksSecret(column) && !ShowSecrets && value.Length > 0 ? VariablePreview.Mask : value;

    private static string OneLine(string text)
    {
        var line = text.Length > MaxCellCharacters ? text[..MaxCellCharacters] + "…" : text;
        return line.Replace("\r\n", " ⏎ ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ');
    }

    private static string Numbers(IReadOnlyList<int> rows) =>
        string.Join(", ", rows.Take(12).Select(index => (index + 1).ToString(CultureInfo.CurrentCulture))) + (rows.Count > 12 ? $" and {rows.Count - 12} more" : "");

    private async Task RestoreAsync()
    {
        ApiDataRunMemory? remembered;
        try
        {
            remembered = await _settings.LoadAsync(_runner.Collection.Id);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return;
        }
        // A file chosen while the settings were read wins.
        if (remembered is null || remembered.DataFile.Length == 0 || FilePath.Length > 0) return;
        await (_load = LoadAsync(remembered.DataFile, remembered));
    }

    private async Task RememberAsync(IReadOnlyList<int> failed)
    {
        if (DataFile is not { Path.Length: > 0 } file) return;
        try
        {
            await _settings.SaveAsync(
                _runner.Collection.Id,
                new ApiDataRunMemory { DataFile = file.Path, FailedRows = [.. failed], Length = _stamp.Length, WrittenUtc = _stamp.WrittenUtc });
        }
        // Only a reminder: the run itself is not affected.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
        }
    }

    private async Task ForgetAsync()
    {
        try
        {
            await _settings.SaveAsync(_runner.Collection.Id, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
        }
    }
}
