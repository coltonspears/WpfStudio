using System.Collections.ObjectModel;
using System.ComponentModel;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Explorer;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// The rows for one list of entries. They are made when the row above them is opened, and until then one row stands for them all.
/// </summary>
public sealed class EntryRows
{
    private readonly RowWorkshop _workshop;
    private bool _isOpen;

    /// <summary>
    /// Creates the rows.
    /// </summary>
    /// <param name="list">The entries.</param>
    /// <param name="workshop">Makes the rows.</param>
    public EntryRows(IEntryList list, RowWorkshop workshop)
    {
        List = list;
        _workshop = workshop;

        // The list can outlive this tree, which must not be kept with it.
        PropertyChangedEventManager.AddHandler(list, OnListChanged, string.Empty);
        Refresh();
    }

    /// <summary>
    /// The entries.
    /// </summary>
    public IEntryList List { get; }

    /// <summary>
    /// The rows.
    /// </summary>
    public ObservableCollection<object> Rows { get; } = [];

    /// <summary>
    /// Makes the rows, because they come into sight.
    /// </summary>
    public void Open()
    {
        if (!_isOpen)
        {
            _isOpen = true;
            Refresh();
        }
    }

    private void OnListChanged(object? sender, PropertyChangedEventArgs args) => Refresh();

    private void Refresh()
    {
        if (_isOpen)
        {
            var rows = _workshop
                .Try(List, () => List.Entries, [])
                .Distinct()
                .Select(_workshop.RowOf);
            Show([.. rows]);
        }
        else if (!_workshop.Try(List, () => List.HasEntries, otherwise: false))
        {
            Rows.Clear();
        }
        else if (Rows.Count == 0)
        {
            Rows.Add(new ExplorerNode("Loading…", "", isFolder: false));
        }
    }

    // Rows that stay are left alone, so that the tree keeps its place.
    private void Show(IReadOnlyList<EntryRow> wanted)
    {
        var known = Rows.ToHashSet();
        for (var index = 0; index < wanted.Count; index++)
        {
            if (index < Rows.Count && ReferenceEquals(Rows[index], wanted[index]))
            {
                continue;
            }

            if (known.Contains(wanted[index]))
            {
                Rows.Move(Rows.IndexOf(wanted[index]), index);
            }
            else
            {
                Rows.Insert(index, wanted[index]);
            }
        }

        while (Rows.Count > wanted.Count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }
    }
}
