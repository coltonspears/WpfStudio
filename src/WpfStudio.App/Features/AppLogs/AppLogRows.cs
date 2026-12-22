using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.AppLogs;

namespace WpfStudio.App.Features.AppLogs;

/// <summary>What a row shows of an entry, read off the UI thread.</summary>
public sealed record AppLogRowData(int Position, DateTimeOffset? Time, bool HasOffset, AppLogLevel Level, string? Category, string Message, bool HasException);

/// <summary>
/// One row of the list. It exists as soon as the list asks for it, and shows its entry once the page it belongs to has been read;
/// until then its message is empty. Two rows are the same row when they stand for the same entry of the same filtering.
/// </summary>
public sealed partial class AppLogRowViewModel(int position, int generation) : ObservableObject
{
    /// <summary>The entry's position in the file's index.</summary>
    public int Position { get; } = position;
    internal int Generation { get; } = generation;

    [ObservableProperty]
    public partial bool IsLoaded { get; private set; }

    [ObservableProperty]
    public partial string Time { get; private set; } = "";

    /// <summary>The whole time, with date and offset, for the tooltip.</summary>
    [ObservableProperty]
    public partial string FullTime { get; private set; } = "";

    [ObservableProperty]
    public partial AppLogLevel Level { get; private set; } = AppLogLevel.Information;

    [ObservableProperty]
    public partial string LevelText { get; private set; } = "";

    [ObservableProperty]
    public partial string Category { get; private set; } = "";

    /// <summary>The category's last parts, so the column stays narrow; the whole name is the tooltip.</summary>
    [ObservableProperty]
    public partial string ShortCategory { get; private set; } = "";

    /// <summary>The first line of the message, or of the exception when the message is empty.</summary>
    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasException { get; private set; }

    internal void Fill(AppLogRowData data)
    {
        Time = data.Time is { } time ? time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : "";
        FullTime = data.Time is { } full ? full.ToString(data.HasOffset ? "yyyy-MM-dd HH:mm:ss.fff zzz" : "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) : "No time";
        Level = data.Level;
        LevelText = AppLogLevels.Short(data.Level);
        Category = data.Category ?? "";
        ShortCategory = Shorten(data.Category);
        Message = data.Message.Length > 400 ? data.Message[..400] + "…" : data.Message;
        HasException = data.HasException;
        IsLoaded = true;
    }

    /// <summary>The entry changed in the file: what shows stays until it has been read again.</summary>
    internal void Stale() => IsLoaded = false;

    /// <summary>"Microsoft.AspNetCore.Hosting.Diagnostics" as "Hosting.Diagnostics": the last two parts of a long name.</summary>
    internal static string Shorten(string? category)
    {
        if (string.IsNullOrEmpty(category) || category.Length <= 24) return category ?? "";
        int last = category.LastIndexOf('.');
        int before = last > 0 ? category.LastIndexOf('.', last - 1) : -1;
        return before > 0 ? category[(before + 1)..] : last > 0 ? category[(last + 1)..] : category;
    }

    public override bool Equals(object? obj) => obj is AppLogRowViewModel other && other.Position == Position && other.Generation == Generation;
    public override int GetHashCode() => HashCode.Combine(Position, Generation);
}

/// <summary>
/// The rows the filters keep, as a list a virtualizing list view can show however many there are: it holds the entries' positions,
/// makes a row only when the view asks for it, keeps a few thousand rows, and has the pages the view reaches read in the background.
/// It is changed on the UI thread only.
/// </summary>
public sealed class AppLogRows : IList, IReadOnlyList<AppLogRowViewModel>, INotifyCollectionChanged, INotifyPropertyChanged
{
    public const int PageSize = 100, MostRows = 4000;
    /// <summary>More rows than this added at once reset the view instead of adding one by one.</summary>
    public const int MostAddedOneByOne = 200;

    private readonly List<int> _positions = [];
    private readonly Dictionary<int, AppLogRowViewModel> _rows = [];
    private readonly Dictionary<int, AppLogPageRead> _reading = [];
    private readonly Action<int, int, int[]> _readPage;

    /// <param name="readPage">Reads the entries at these positions (generation, page, positions) and hands them to <see cref="Fill"/>.</param>
    public AppLogRows(Action<int, int, int[]> readPage) => _readPage = readPage;

    public event NotifyCollectionChangedEventHandler? CollectionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Changes with every new filtering, so a page read for an earlier one is not shown in this one.</summary>
    public int Generation { get; private set; }
    public int Count => _positions.Count;
    public int LastPosition => _positions.Count > 0 ? _positions[^1] : -1;

    public AppLogRowViewModel this[int index] => Row(index, read: true);

    /// <summary>The positions of every row, for work that reads them all.</summary>
    public int[] Positions() => [.. _positions];

    /// <summary>A new filtering: these rows in place of all.</summary>
    public void Reset(IEnumerable<int> positions)
    {
        _positions.Clear();
        _positions.AddRange(positions);
        _rows.Clear();
        _reading.Clear();
        Generation++;
        Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>Rows after the last one, such as entries the file gained; positions not after the last row are left out.</summary>
    /// <returns>How many were added.</returns>
    public int Append(IReadOnlyList<int> positions)
    {
        int last = LastPosition;
        var added = new List<int>();
        foreach (int position in positions) if (position > last)
        {
            added.Add(position);
            last = position;
        }
        if (added.Count == 0) return 0;
        if (added.Count > MostAddedOneByOne)
        {
            // The view keeps its scroll position across a reset of a list it virtualizes only by chance; Follow puts it at the end again.
            _positions.AddRange(added);
            _rows.Clear();
            _reading.Clear();
            Generation++;
            Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
            return added.Count;
        }
        // One at a time, each change told as it is made: the view checks every change against the list's count.
        for (int each = 0; each < added.Count; each++)
        {
            _positions.Add(added[each]);
            int index = _positions.Count - 1;
            Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, Row(index, read: true), index), countOnly: each < added.Count - 1);
        }
        return added.Count;
    }

    /// <summary>The last row's entry was read again (it grew, or its end arrived): it goes if the filters no longer keep it, else it is read again.</summary>
    public void Reread(int position, bool kept)
    {
        if (LastPosition != position) return;
        int index = _positions.Count - 1;
        if (!kept)
        {
            var row = Row(index, read: false);
            _positions.RemoveAt(index);
            _rows.Remove(position);
            Changed(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, row, index));
            return;
        }
        if (_rows.TryGetValue(position, out var shown))
        {
            shown.Stale();
            _readPage(Generation, -1, [position]);
        }
    }

    /// <summary>Shows what a page read for <paramref name="generation"/> found; the page's other rows are kept for when the view reaches them.</summary>
    public void Fill(int generation, IReadOnlyList<AppLogRowData> rows, int page)
    {
        if (generation != Generation) return;
        foreach (var data in rows)
        {
            if (_rows.TryGetValue(data.Position, out var row)) row.Fill(data);
            else if (page >= 0 && _rows.Count < MostRows)
            {
                row = new AppLogRowViewModel(data.Position, Generation);
                row.Fill(data);
                _rows[data.Position] = row;
            }
        }
        // Rows the page gained while it was being read are read now.
        if (page >= 0 && _reading.Remove(page, out var reading) && reading.Late.Count > 0) Request(page, [.. reading.Late]);
    }

    /// <summary>A page that could not be read: its rows are read again when the view next asks for them.</summary>
    public void Failed(int generation, int page)
    {
        if (generation != Generation) return;
        _reading.Remove(page);
        foreach (var (position, row) in _rows.ToArray())
            if (!row.IsLoaded && _positions.BinarySearch(position) is var at and >= 0 && at / PageSize == page) _rows.Remove(position);
    }

    private AppLogRowViewModel Row(int index, bool read)
    {
        int position = _positions[index];
        if (_rows.TryGetValue(position, out var row)) return row;
        row = new AppLogRowViewModel(position, Generation);
        if (!read) return row;
        if (_rows.Count >= MostRows) Trim(index);
        _rows[position] = row;
        int page = index / PageSize;
        if (_reading.TryGetValue(page, out var reading))
        {
            // The page is being read: a row it did not have when the read began is read after it.
            if (position > reading.Last) reading.Late.Add(position);
        }
        else
        {
            int start = page * PageSize;
            Request(page, [.. _positions.GetRange(start, Math.Min(PageSize, _positions.Count - start))]);
        }
        return row;
    }

    private void Request(int page, int[] positions)
    {
        _reading[page] = new AppLogPageRead(positions[^1]);
        _readPage(Generation, page, positions);
    }

    /// <summary>Forgets the rows far from the one the view reaches; the view keeps those it shows, and asks again for the others.</summary>
    private void Trim(int index)
    {
        foreach (int position in _rows.Keys.ToArray())
        {
            int at = _positions.BinarySearch(position);
            if (at < 0 || Math.Abs(at - index) > MostRows / 2) _rows.Remove(position);
        }
    }

    /// <summary>A page being read: the last position asked for, and the rows the page gained since.</summary>
    private sealed class AppLogPageRead(int last)
    {
        public int Last { get; } = last;
        public List<int> Late { get; } = [];
    }

    private void Changed(NotifyCollectionChangedEventArgs args, bool countOnly = false)
    {
        CollectionChanged?.Invoke(this, args);
        if (countOnly) return;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }

    // ------------------------------------------------------------------ IList, for the view: read-only.

    public int IndexOf(object? value) => value is AppLogRowViewModel row && row.Generation == Generation && _positions.BinarySearch(row.Position) is >= 0 and var at ? at : -1;
    public bool Contains(object? value) => IndexOf(value) >= 0;

    object? IList.this[int index]
    {
        get => this[index];
        set => throw new NotSupportedException();
    }

    bool IList.IsReadOnly => true;
    bool IList.IsFixedSize => false;
    int IList.Add(object? value) => throw new NotSupportedException();
    void IList.Clear() => throw new NotSupportedException();
    void IList.Insert(int index, object? value) => throw new NotSupportedException();
    void IList.Remove(object? value) => throw new NotSupportedException();
    void IList.RemoveAt(int index) => throw new NotSupportedException();
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;

    void ICollection.CopyTo(Array array, int index)
    {
        for (int i = 0; i < Count; i++) array.SetValue(Row(i, read: false), index + i);
    }

    /// <summary>Every row, without reading any page: what enumerates the whole list (automation, tests) does not read the whole file.</summary>
    public IEnumerator<AppLogRowViewModel> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return Row(i, read: false);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
