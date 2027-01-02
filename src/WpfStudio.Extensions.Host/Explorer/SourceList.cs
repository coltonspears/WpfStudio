using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Explorer;

namespace WpfStudio.Extensions.Host.Explorer;

/// <summary>
/// The entries of all extensions below one row, one extension after the other.
/// </summary>
/// <param name="item">The object that stands for the row: an item of the solution, or an entry of an extension.</param>
/// <param name="place">Where the entries stand. Null takes those of every extension.</param>
/// <param name="workshop">Makes entries.</param>
internal sealed class SourceList(object item, EntryPlace? place, IEntryWorkshop workshop) : ObservableObject, IEntryList, IDisposable
{
    private List<EntrySource> _sources = [];
    private bool _isFilled;
    private int _isStale;

    /// <inheritdoc/>
    public EntryPlace Place => place ?? EntryPlace.Last;

    /// <inheritdoc/>
    public bool HasEntries
    {
        get
        {
            Fill();

            return _sources.Any(source => workshop.Try(item, () => source.HasItems, otherwise: false));
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<ExplorerEntry> Entries
    {
        get
        {
            Fill();

            return _sources
                .SelectMany(source => workshop.Try(item, source.Read, []))
                .Distinct(ReferenceEqualityComparer.Instance)
                .OfType<object>()
                .Select(workshop.EntryOf)
                .ToList();
        }
    }

    /// <summary>
    /// Asks the extensions again, because others take part now. What is known stays.
    /// </summary>
    public void Renew()
    {
        if (_isFilled)
        {
            _isFilled = false;
            Announce();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var source in _sources)
        {
            source.Dispose();
        }

        _sources = [];
        _isFilled = true;
    }

    private void Fill()
    {
        if (_isFilled)
        {
            return;
        }

        _isFilled = true;
        var before = _sources;
        _sources = workshop.Providers.Active
            .Where(provider => place is null || provider.Place == place)
            .Select(provider => SourceOf(provider, before))
            .OfType<EntrySource>()
            .ToList();
        if (_sources.Count == 0 && item is IAttachedCollectionSource own)
        {
            _sources.Add(before.Find(source => source.Provider is null) ?? new EntrySource(null, own, item, OnChanged));
        }

        foreach (var gone in before.Except(_sources))
        {
            gone.Dispose();
        }
    }

    private EntrySource? SourceOf(TreeProvider provider, List<EntrySource> before)
    {
        if (before.Find(source => source.Provider == provider) is { } known)
        {
            return known;
        }

        var made = workshop.Try(provider.Part, () => provider.Part.CreateCollectionSource(item, KnownRelationships.Contains), null);

        return made is null ? null : new EntrySource(provider, made, item, OnChanged);
    }

    // Extensions fill their lists one item at a time, and often from another thread.
    private void OnChanged()
    {
        if (Interlocked.Exchange(ref _isStale, 1) == 0)
        {
            workshop.Later(Announce);
        }
    }

    private void Announce()
    {
        _isStale = 0;
        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(Entries));
    }
}
