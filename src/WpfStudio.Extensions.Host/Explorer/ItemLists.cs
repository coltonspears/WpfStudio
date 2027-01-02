using System.ComponentModel;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Explorer;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// The entries above and below what an item of the solution holds itself.
/// </summary>
internal sealed class ItemLists
{
    private readonly SourceList _first;
    private readonly SourceList _last;

    /// <summary>
    /// Creates the lists.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="workshop">Makes entries.</param>
    public ItemLists(IVsHierarchyItem item, IEntryWorkshop workshop)
    {
        _first = new SourceList(item, EntryPlace.First, workshop);
        _last = new SourceList(item, EntryPlace.Last, workshop);
        All = [_first, _last];
        item.PropertyChanged += OnItemChanged;
    }

    /// <summary>
    /// Both lists.
    /// </summary>
    public IReadOnlyList<IEntryList> All { get; }

    /// <summary>
    /// Asks the extensions again, because others take part now.
    /// </summary>
    public void Renew()
    {
        _first.Renew();
        _last.Renew();
    }

    // The item is gone, so its entries are too, and extensions can stop watching what they show.
    private void OnItemChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is IVsHierarchyItem { IsDisposed: true } item)
        {
            item.PropertyChanged -= OnItemChanged;
            _first.Dispose();
            _last.Dispose();
        }
    }
}
