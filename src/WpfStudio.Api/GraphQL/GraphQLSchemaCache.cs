using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Core.IO;

namespace WpfStudio.Api.GraphQL;

/// <summary>A schema as it was saved: where it came from, when, and its text (introspection JSON or SDL).</summary>
public sealed class GraphQLCachedSchema
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public string Endpoint { get; set; } = "";
    public DateTimeOffset FetchedAt { get; set; }
    /// <summary>"introspection" when fetched from the server, otherwise the file it was loaded from.</summary>
    public string Source { get; set; } = "introspection";
    public string Text { get; set; } = "";
}

/// <summary>
/// Schemas kept beside the API client's collections, one file per endpoint, so completion works as soon as a GraphQL
/// request is opened again, without asking the server. An endpoint is the address without its query or user name,
/// so a key in the query string never reaches the disk; a schema itself holds no credentials.
/// </summary>
public sealed class GraphQLSchemaCache(string directory)
{
    public string Directory { get; } = directory;

    /// <summary>The address a schema belongs to: scheme, host, port and path.</summary>
    public static string EndpointOf(Uri address) => address.Scheme + "://" + address.Authority + address.AbsolutePath;

    private string PathFor(string endpoint) =>
        Path.Combine(Directory, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)))[..32] + ".json");

    public Task SaveAsync(GraphQLCachedSchema schema, CancellationToken cancellationToken = default) =>
        AtomicFile.WriteAsync(PathFor(schema.Endpoint), JsonSerializer.SerializeToUtf8Bytes(schema, ApiJson.Options), cancellationToken);

    /// <summary>The saved schema of an endpoint, or null when there is none or it cannot be read (it is then fetched again).</summary>
    public async Task<GraphQLCachedSchema?> LoadAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        var path = PathFor(endpoint);
        if (!File.Exists(path)) return null;
        try
        {
            await using var stream = File.OpenRead(path);
            var cached = await JsonSerializer.DeserializeAsync<GraphQLCachedSchema>(stream, ApiJson.Options, cancellationToken).ConfigureAwait(false);
            return cached is not null && cached.Endpoint == endpoint && cached.Text.Length > 0 ? cached : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
