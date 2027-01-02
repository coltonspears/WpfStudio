using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.VisualStudio.Shell;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// Follows the items that one extension has below one row.
/// </summary>
internal sealed class EntrySource : IDisposable
{
    private readonly IAttachedCollectionSource _source;
    private readonly Action _changed;
    private readonly bool _isOwn;
    private INotifyCollectionChanged? _followed;

    /// <summary>
    /// Begins to follow.
    /// </summary>
    /// <param name="provider">The extension's part.</param>
    /// <param name="source">Its items.</param>
    /// <param name="item">The row that they are below.</param>
    /// <param name="changed">Is called, on any thread, when there are others.</param>
    public EntrySource(TreeProvider? provider, IAttachedCollectionSource source, object item, Action changed)
    {
        Provider = provider;
        _source = source;
        _changed = changed;

        // An item that holds its own children lives as long as the list that it is in.
        _isOwn = !ReferenceEquals(source, item);
        if (source is INotifyPropertyChanged notifier)
        {
            notifier.PropertyChanged += OnPropertyChanged;
        }
    }

    /// <summary>
    /// Who gave it. Null when the row holds its entries itself.
    /// </summary>
    public TreeProvider? Provider { get; }

    /// <summary>
    /// Whether there are items.
    /// </summary>
    public bool HasItems => _source.HasItems;

    /// <summary>
    /// Reads the items, and follows them from now on.
    /// </summary>
    public IReadOnlyList<object> Read()
    {
        var items = _source.Items;
        Follow(items as INotifyCollectionChanged);

        return items is null ? [] : [.. items.OfType<object>()];
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Follow(null);
        if (_source is INotifyPropertyChanged notifier)
        {
            notifier.PropertyChanged -= OnPropertyChanged;
        }

        if (_isOwn && _source is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private void Follow(INotifyCollectionChanged? items)
    {
        if (ReferenceEquals(items, _followed))
        {
            return;
        }

        if (_followed is not null)
        {
            _followed.CollectionChanged -= OnItemsChanged;
        }

        _followed = items;
        if (_followed is not null)
        {
            _followed.CollectionChanged += OnItemsChanged;
        }
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs args) => _changed();

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is null or "" or nameof(IAttachedCollectionSource.HasItems) or nameof(IAttachedCollectionSource.Items))
        {
            _changed();
        }
    }
}
