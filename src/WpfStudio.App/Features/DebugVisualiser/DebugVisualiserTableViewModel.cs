using System.Globalization;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Core.Debugging.DebugVisualiser;

namespace WpfStudio.App.Features.DebugVisualiser;

/// <summary>
/// The table visualiser: a collection's items as rows, read a page of 100 at a time, with their public members as
/// columns. Sorting and the filter work on the rows read so far; copying and exporting take the rows shown.
/// </summary>
public sealed partial class DebugVisualiserTableViewModel(DebugVisualiserCollectionReader reader, string name, IDebugVisualiserHost host, Func<DebugVisualiserCell, Task> openText, CancellationToken cancellation) : ObservableObject
{
    private readonly List<DebugVisualiserRow> loaded = [];

    /// <summary>Fixed by the first page: later pages fill the same columns, so rows never change shape under the user.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Columns { get; private set; } = [];

    /// <summary>The rows read so far that match the filter, in the chosen order.</summary>
    public BulkObservableCollection<DebugVisualiserRow> Rows { get; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    partial void OnFilterChanged(string value) => Refresh();

    /// <summary>The column the rows are sorted by; null keeps the collection's own order.</summary>
    [ObservableProperty]
    public partial int? SortColumn { get; private set; }

    [ObservableProperty]
    public partial bool SortDescending { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))]
    public partial bool IsLoading { get; private set; }

    /// <summary>Why the items cannot be listed; empty when they can.</summary>
    [ObservableProperty]
    public partial string Unsupported { get; private set; } = "";

    /// <summary>How many items are read and shown, and what sorting covers.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>A message after Copy, Export or a failed read: what happened, or what went wrong and what to do.</summary>
    [ObservableProperty]
    public partial string Notice { get; private set; } = "";

    public bool HasMore => reader.HasMore;
    public string LoadMoreText => "Load " + DebugVisualiserCollectionReader.PageSize.ToString(CultureInfo.CurrentCulture) + " more";

    private bool CanLoadMore() => !IsLoading && reader.HasMore;

    /// <summary>Reads the next page of items. The first call also finds where the collection keeps them and sets the columns.</summary>
    [RelayCommand(CanExecute = nameof(CanLoadMore))]
    public async Task LoadMoreAsync()
    {
        if (IsLoading || cancellation.IsCancellationRequested) return;
        IsLoading = true;
        try
        {
            await reader.OpenAsync(cancellation);
            if (reader.Unsupported is { } reason)
            {
                Unsupported = reason;
                return;
            }
            var page = await reader.ReadPageAsync(cancellation);
            if (cancellation.IsCancellationRequested) return;
            // A page of only removed slots says nothing about the items' members: take the columns from the first page with items.
            if (Columns.Count == 0 && (page.Count > 0 || !reader.HasMore)) Columns = DebugVisualiserTable.Columns(page, reader.IsDictionary);
            foreach (var item in page) loaded.Add(DebugVisualiserTable.Row(item, Columns));
            Notice = "";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Notice = "Could not read more items: " + ex.Message;
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(HasMore));
            LoadMoreCommand.NotifyCanExecuteChanged();
        }
        Refresh();
    }

    /// <summary>Sorts the rows read so far by a column; choosing it again reverses the order.</summary>
    public void SortBy(int column)
    {
        if (column < 0 || column >= Columns.Count) return;
        SortDescending = SortColumn == column && !SortDescending;
        SortColumn = column;
        Refresh();
    }

    /// <summary>Opens a string cell whole in the text visualiser; other cells show all they have already.</summary>
    [RelayCommand]
    private async Task OpenCellAsync(DebugVisualiserCell? cell)
    {
        if (cell is not { IsString: true }) return;
        try
        {
            await openText(cell);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Notice = "Could not read the text: " + ex.Message;
        }
    }

    /// <summary>Copies the rows shown, with the column names, tab-separated for pasting into a spreadsheet.</summary>
    [RelayCommand]
    private void Copy() => Notice = host.Clipboard.TrySetText(DebugVisualiserDelimited.ToTabSeparated(Columns, Rows.Select(Texts)))
        ? "Copied " + DebugVisualiserTextViewModel.Count(Rows.Count, "row") + "." : "The clipboard is in use by another application. Try again.";

    /// <summary>Saves the rows shown as CSV, UTF-8 with a byte order mark so spreadsheets read it as UTF-8.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        var path = await host.Files.SaveFileAsync("Export the items as CSV", "CSV files (*.csv)|*.csv|All files (*.*)|*.*", DebugVisualiserFile.SuggestedName(name, ".csv"));
        if (string.IsNullOrEmpty(path)) return;
        var text = DebugVisualiserDelimited.ToCsv(Columns, Rows.Select(Texts).ToArray());
        try
        {
            await File.WriteAllTextAsync(path, text, new UTF8Encoding(true));
            Notice = "Exported " + DebugVisualiserTextViewModel.Count(Rows.Count, "row") + " to " + path + ".";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = "Could not save the file: " + ex.Message + " Choose another place.";
        }
    }

    private static IReadOnlyList<string> Texts(DebugVisualiserRow row) => [.. row.Cells.Select(cell => cell.Text)];

    /// <summary>Applies the filter and the sort to the rows read so far; a stable sort keeps the collection's order among equal cells.</summary>
    private void Refresh()
    {
        var filter = Filter.Trim();
        IEnumerable<DebugVisualiserRow> rows = loaded.Where(row => row.Matches(filter));
        if (SortColumn is { } column && column < Columns.Count)
        {
            var descending = SortDescending;
            rows = rows.OrderBy(row => row.Cells[column].Text, Comparer<string>.Create((left, right) => DebugVisualiserTable.Compare(left, right, descending)));
        }
        Rows.ReplaceAll(rows.ToArray());
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var read = loaded.Count.ToString("N0", CultureInfo.CurrentCulture);
        var text = reader.Count is { } total ? $"{read} of {DebugVisualiserTextViewModel.Count(total, "item")} read" : $"{DebugVisualiserTextViewModel.Count(loaded.Count, "item")} read" + (reader.HasMore ? ", more to read" : "");
        if (Rows.Count != loaded.Count) text += $" · {Rows.Count.ToString("N0", CultureInfo.CurrentCulture)} match the filter";
        if (SortColumn is { } column && column < Columns.Count && reader.HasMore) text += $" · sorted by {Columns[column]} among the items read so far";
        Summary = text;
    }
}
