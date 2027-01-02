using System.Collections.Concurrent;
using Microsoft.Internal.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Explorer;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Host.Explorer.Search;

/// <summary>
/// Has extensions search for entries, and finds out where in the tree each one belongs.
/// </summary>
/// <param name="rows">Finds the rows of the tree.</param>
/// <param name="workshop">Makes entries.</param>
internal sealed class EntrySearch(IRowItems rows, EntryWorkshop workshop)
{
    // Deep enough for any folder. An extension whose items contain each other must not hold up the window.
    private const int Deepest = 64;

    /// <summary>
    /// Searches. Has to be called on the UI thread.
    /// </summary>
    /// <param name="text">What to look for.</param>
    /// <param name="cancellationToken">Ends the search.</param>
    public async Task<IReadOnlyList<FoundEntry>> FindAsync(string text, CancellationToken cancellationToken = default)
    {
        var results = new ConcurrentQueue<ISearchResult>();
        var request = new SearchRequest(text, cancellationToken);
        await Task.WhenAll(workshop.Providers.Searches.Select(search => Task.Run(() => workshop.Try(search, () => Search(search, request, results), otherwise: false), cancellationToken)));
        cancellationToken.ThrowIfCancellationRequested();

        return results
            .Take(SearchRequest.Most)
            .Select(result => workshop.Try(result, () => Place(result.GetDisplayItem()), null))
            .OfType<FoundEntry>()
            .ToList();
    }

    private static bool Search(ISearchProvider search, SearchRequest request, ConcurrentQueue<ISearchResult> results)
    {
        search.Search(request, results.Enqueue);

        return true;
    }

    // What was found knows what it is in, and that again, up to an item of the solution.
    private FoundEntry? Place(object? found)
    {
        var steps = new List<ExplorerEntry>();
        var item = found;
        while (item is not null and not IVsHierarchyItem && steps.Count < Deepest)
        {
            steps.Insert(0, workshop.EntryOf(item));
            item = ParentOf(item);
        }

        return steps.Count > 0 && item is IVsHierarchyItem top && rows.RowOf(top) is { } row ? new FoundEntry(row, steps) : null;
    }

    private object? ParentOf(object item)
    {
        foreach (var provider in workshop.Providers.Active)
        {
            var source = workshop.Try(provider.Part, () => provider.Part.CreateCollectionSource(item, KnownRelationships.ContainedBy), null);
            if (source?.Items?.OfType<object>().FirstOrDefault() is { } parent)
            {
                return parent;
            }
        }

        return null;
    }
}
