using System.IO;
using WpfStudio.Api.GraphQL;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.App.Features.Api;

/// <summary>A schema in use: the endpoint it belongs to (empty when not known), when it was fetched or loaded, and from where.</summary>
public sealed record GraphQLSchemaEntry(
    string Endpoint,
    GraphQLSchema Schema,
    DateTimeOffset FetchedAt,
    string Source);

public sealed partial class ApiClientViewModel
{
    // Parsed schemas by endpoint, shared by every tab that talks to it. Read and written on the UI thread only.
    private readonly Dictionary<string, GraphQLSchemaEntry> _graphQLSchemas = new(StringComparer.Ordinal);

    private GraphQLSchemaCache GraphQLCache => field ??= new GraphQLSchemaCache(Path.Combine(_store.Directory, "graphql-schemas"));

    /// <summary>The endpoint a tab's request goes to with the active environment, or null when its address cannot be resolved yet.</summary>
    internal string? GraphQLEndpointOf(ApiRequestTabViewModel tab)
    {
        if (tab.UrlText.Trim().Length == 0)
        {
            return null;
        }

        try
        {
            var collection = FindCollection(tab.CollectionId);
            var address = ApiRequestBuilder.ResolveAddress(
                tab.ToModel(),
                collection,
                new VariableResolver(collection?.Variables, CurrentEnvironment?.Variables));
            return GraphQLSchemaCache.EndpointOf(address);
        }
        catch (ApiRequestException)
        {
            return null;
        }
    }

    /// <summary>The schema known for an endpoint: from memory, or read from the cache on disk off the UI thread. Null when there is none.</summary>
    internal async Task<GraphQLSchemaEntry?> CachedGraphQLSchemaAsync(string endpoint, CancellationToken cancellationToken)
    {
        if (_graphQLSchemas.TryGetValue(endpoint, out var known))
        {
            return known;
        }

        var cached = await GraphQLCache.LoadAsync(endpoint, cancellationToken);
        if (cached is null)
        {
            return null;
        }

        try
        {
            var schema = await Task.Run(() => GraphQLSchema.Read(cached.Text), cancellationToken);
            return _graphQLSchemas[endpoint] = new GraphQLSchemaEntry(endpoint, schema, cached.FetchedAt, cached.Source);
        }
        catch (GraphQLSchemaException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sends the introspection query to the tab's address with its headers, sign-in, proxy, and the active environment,
    /// and keeps the schema for that endpoint. Throws <see cref="ApiRequestException"/> or
    /// <see cref="GraphQLSchemaException"/> with a message for the person.
    /// </summary>
    internal async Task<GraphQLSchemaEntry> FetchGraphQLSchemaAsync(ApiRequestTabViewModel tab, CancellationToken cancellationToken)
    {
        var endpoint = GraphQLEndpointOf(tab)
            ?? throw new ApiRequestException("Enter the GraphQL endpoint's address, such as https://example.com/graphql, then fetch the schema.");
        var request = tab.ToModel();
        // Always a POST of the standard query: a GET would put a long query in the address, and some servers refuse that.
        request.Method = "POST";
        request.BodyMode = BodyMode.GraphQL;
        request.Body = GraphQLIntrospection.Query;
        request.GraphQLVariables = "";
        request.GraphQLOperation = GraphQLIntrospection.OperationName;
        request.Tests = [];
        request.Captures = [];
        var collection = FindCollection(tab.CollectionId);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        Report("Fetching the schema from " + endpoint + "…");
        var response = await Sender.SendAsync(
            request,
            collection is null ? null : ApiJson.Clone(collection),
            CurrentEnvironment,
            linked.Token);
        var text = response.Text;
        var schema = await Task.Run(() => GraphQLIntrospection.ReadResponse(response.StatusCode, text), linked.Token);
        var entry = new GraphQLSchemaEntry(endpoint, schema, _time.GetLocalNow(), "introspection");
        await KeepGraphQLSchemaAsync(entry, text);
        return entry;
    }

    /// <summary>Reads a schema file (SDL or an introspection result) the person chooses; null when they cancel.</summary>
    internal async Task<GraphQLSchemaEntry?> LoadGraphQLSchemaFileAsync(ApiRequestTabViewModel tab, CancellationToken cancellationToken)
    {
        var path = await _files.OpenFileAsync(
            "Choose the GraphQL schema",
            "GraphQL schema (*.graphql;*.graphqls;*.gql;*.json)|*.graphql;*.graphqls;*.gql;*.json|All files (*.*)|*.*");
        if (path is null)
        {
            return null;
        }

        string text;
        try
        {
            text = await File.ReadAllTextAsync(path, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new GraphQLSchemaException("The file could not be read: " + exception.Message, exception);
        }

        var schema = await Task.Run(() => GraphQLSchema.Read(text), cancellationToken);
        var entry = new GraphQLSchemaEntry(
            GraphQLEndpointOf(tab) ?? "",
            schema,
            _time.GetLocalNow(),
            Path.GetFileName(path));
        await KeepGraphQLSchemaAsync(entry, text);
        return entry;
    }

    // In memory for the other tabs, and on disk for next time; a schema that cannot be written still works now.
    private async Task KeepGraphQLSchemaAsync(GraphQLSchemaEntry entry, string text)
    {
        if (entry.Endpoint.Length == 0)
        {
            return;
        }

        _graphQLSchemas[entry.Endpoint] = entry;
        try
        {
            await GraphQLCache.SaveAsync(
                new GraphQLCachedSchema
                {
                    Endpoint = entry.Endpoint,
                    FetchedAt = entry.FetchedAt,
                    Source = entry.Source,
                    Text = text,
                },
                _lifetime.Token);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Report("The schema works now but could not be kept for next time: " + exception.Message);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
