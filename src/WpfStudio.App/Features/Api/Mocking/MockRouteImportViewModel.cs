using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Api.Import;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Makes mock routes from a collection's saved requests, or from the OpenAPI description it was imported from.
/// </summary>
public sealed partial class MockRouteImportViewModel : ObservableObject
{
    private readonly IMockServerHost _host;
    private readonly MockRoutesViewModel _routes;
    private readonly ApiStore _store;
    private readonly CancellationToken _lifetime;

    internal MockRouteImportViewModel(
        IMockServerHost host,
        MockRoutesViewModel routes,
        ApiStore store,
        CancellationToken lifetime)
    {
        _host = host;
        _routes = routes;
        _store = store;
        _lifetime = lifetime;
    }

    /// <summary>
    /// The collections to mock, as they were when the mock server was opened.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<ApiCollection> Collections { get; private set; } = [];

    /// <summary>
    /// The collection to make routes from.
    /// </summary>
    [ObservableProperty]
    public partial ApiCollection? Collection { get; set; }

    /// <summary>
    /// One route per saved request, with the response last received for it when its tab is open.
    /// </summary>
    [RelayCommand]
    private async Task MockCollectionAsync()
    {
        await _host.LoadAsync();
        if (Collection is not { } collection)
        {
            _host.Report("Choose a collection to mock.");
            return;
        }

        var routes = MockRouteBuilder.FromCollection(collection, request => _host.LastResponseTo(collection, request));
        if (routes.Count == 0)
        {
            _host.Report($"{collection.Name} has no saved requests to mock.");
            return;
        }

        if (!await ReplaceAsync(collection.Name, routes))
        {
            return;
        }

        _host.Report($"Added {Count(routes.Count)} from {collection.Name}. Requests with an open tab answer with their last response; the others with an empty 200 to fill in.");
    }

    /// <summary>
    /// One route per operation of the OpenAPI description kept with the collection.
    /// </summary>
    [RelayCommand]
    private async Task MockFromOpenApiAsync()
    {
        await _host.LoadAsync();
        if (Collection is not { } collection)
        {
            _host.Report("Choose a collection imported from an OpenAPI description.");
            return;
        }

        if (!collection.HasSpecification)
        {
            _host.Report($"{collection.Name} was not imported from an OpenAPI description. Import the description with the import button in the sidebar, then choose its collection here.");
            return;
        }

        try
        {
            var specification = await _store.LoadSpecificationAsync(collection.Id, _lifetime);
            if (specification is null)
            {
                _host.Report($"The OpenAPI description of {collection.Name} is no longer on disk. Import it again.");
                return;
            }

            var warnings = new List<string>();
            var routes = await Task.Run(
                () => MockRouteBuilder.FromOpenApi(StructuredText.Parse(specification), warnings),
                _lifetime);
            if (routes.Count == 0)
            {
                _host.Report(string.Join(" ", warnings.DefaultIfEmpty("The description has no operations.")));
                return;
            }

            if (!await ReplaceAsync(routes.First().Source, routes))
            {
                return;
            }

            var added = $"Added {Count(routes.Count)} from the OpenAPI description. Routes with several responses answer with the first success; send x-mock-response: 404 (or a response's name) for another.";
            _host.Report(string.Join(" ", warnings.Prepend(added)));
        }
        catch (OperationCanceledException)
        {
            // WpfStudio is closing, so nobody is left to show the routes to.
        }
        catch (Exception error)
        {
            _host.Report("The OpenAPI description could not be read: " + error.Message);
        }
    }

    /// <summary>
    /// Offers the collections there are now, with <paramref name="preferred"/> chosen, or else the one chosen before.
    /// </summary>
    internal void Offer(IReadOnlyList<ApiCollection> collections, ApiCollection? preferred)
    {
        var earlier = collections.FirstOrDefault(collection => collection == Collection);
        Collections = collections;
        Collection = preferred ?? earlier ?? collections.FirstOrDefault();
    }

    // Routes made from the same source earlier are replaced, after asking; routes added by hand stay.
    private async Task<bool> ReplaceAsync(string source, IReadOnlyList<MockRoute> routes)
    {
        var earlier = _routes.CountFrom(source);
        if (earlier > 0 && !await _host.ConfirmAsync(
            "Replace mock routes",
            $"Replace the {Count(earlier)} made from {source} earlier, and any edits to them? Other routes stay."))
        {
            return false;
        }

        _routes.RemoveFrom(source);
        _routes.Add(routes);

        return true;
    }

    private static string Count(int routes) => routes == 1 ? "1 route" : routes + " routes";
}
