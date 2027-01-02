using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// A row of Solution Explorer that an extension added.
/// </summary>
public sealed partial class EntryRow : ObservableObject
{
    private readonly RowWorkshop _workshop;
    private readonly EntryRows? _below;

    /// <summary>
    /// Creates a row with everything that is below the entry.
    /// </summary>
    /// <param name="entry">What the extension added.</param>
    /// <param name="workshop">Makes the rows below it.</param>
    public EntryRow(ExplorerEntry entry, RowWorkshop workshop)
    {
        Entry = entry;
        _workshop = workshop;
        _below = workshop.Try(entry, () => entry.Below, null) is { } list ? new EntryRows(list, workshop) : null;
        Children = _below?.Rows ?? [];
    }

    /// <summary>
    /// Creates a row that is open and shows only some of what is below the entry.
    /// </summary>
    /// <param name="entry">What the extension added.</param>
    /// <param name="workshop">Is told what goes wrong.</param>
    /// <param name="children">What to show below it.</param>
    public EntryRow(ExplorerEntry entry, RowWorkshop workshop, IEnumerable<EntryRow> children)
    {
        Entry = entry;
        _workshop = workshop;
        Children = [.. children];
        IsExpanded = true;
    }

    /// <summary>
    /// What the extension added.
    /// </summary>
    public ExplorerEntry Entry { get; }

    /// <summary>
    /// The rows below it.
    /// </summary>
    public ObservableCollection<object> Children { get; }

    /// <summary>
    /// Whether it is one of several that are selected. It never is, because the commands for several are for files of projects.
    /// </summary>
    public bool IsMarked => false;

    /// <summary>
    /// Whether the rows below it are shown.
    /// </summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>
    /// Whether it is the selected row of the tree.
    /// </summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>
    /// Does what the row is for, or else opens or closes it.
    /// </summary>
    /// <param name="opening">How the user asks for it.</param>
    public void Activate(EntryOpening opening)
    {
        // An extension that opens a folder itself has nothing for one that is open already.
        var isOpenFolder = IsExpanded && Children.Count > 0 && !_workshop.Try(Entry, () => Entry.CanOpenOnClick, otherwise: false);
        if (isOpenFolder || !_workshop.Try(Entry, () => Entry.Open(opening), otherwise: false))
        {
            IsExpanded = !IsExpanded && Children.Count > 0;
        }
    }

    /// <summary>
    /// Shows it like a file that is clicked once. Does nothing for a row that isn't like one.
    /// </summary>
    public void Preview() => _workshop.Try(Entry, () => Entry.CanOpenOnClick && Entry.Open(EntryOpening.Click), otherwise: false);

    /// <summary>
    /// Opens the extension's menu for it.
    /// </summary>
    /// <param name="point">Where the menu goes.</param>
    public void ShowMenu(ScreenPoint point) => _workshop.Try(Entry, () => Entry.ShowMenu(point), otherwise: false);

    /// <summary>
    /// Whether it can be dragged.
    /// </summary>
    public bool CanBeDragged() => _workshop.Try(Entry, () => Entry.CanBeDragged, otherwise: false);

    /// <summary>
    /// Drags it until it is dropped.
    /// </summary>
    public void StartDrag() => _workshop.Try(Entry, Entry.StartDrag, otherwise: false);

    /// <summary>
    /// Whether something can be dropped on it.
    /// </summary>
    public bool CanTakeDrops() => _workshop.Try(Entry, () => Entry.CanTakeDrops, otherwise: false);

    /// <summary>
    /// Hands on what happens to something that is dragged over it.
    /// </summary>
    /// <param name="step">What happens.</param>
    /// <param name="arguments">The arguments of the event.</param>
    public void Drag(EntryDragStep step, object arguments) => _workshop.Try(
        Entry,
        () =>
        {
            Entry.Drag(step, arguments);

            return true;
        },
        otherwise: false);

    /// <summary>
    /// The text, which is what a screen reader says for the row.
    /// </summary>
    public override string ToString() => _workshop.Try(Entry, () => Entry.Text, "");

    partial void OnIsExpandedChanged(bool value)
    {
        if (value)
        {
            _below?.Open();
        }
    }
}
