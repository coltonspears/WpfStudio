using System.Text.Json;
using System.Text.Json.Nodes;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Import;

/// <summary>What a file or address turned out to hold.</summary>
public sealed record ImportResult(ApiCollection? Collection, ApiEnvironment? Environment, string? Specification, IReadOnlyList<string> Warnings, string Format);

/// <summary>
/// Recognizes what is being imported, OpenAPI or Swagger in JSON or YAML, a Postman collection or environment, a
/// collection exported from WpfStudio, a <c>.http</c> file or a curl command, and reads it.
/// </summary>
public static class ApiImporter
{
    public const string ExportFormat = "wpfstudio-api-collection";

    public static ImportResult Import(string text, string location)
    {
        // Neither is JSON or YAML, so they are recognized before the text is parsed as either.
        if (HttpFile.LooksLikeHttpFile(location))
        {
            var (requests, warnings) = HttpFile.Import(text, location);
            return new ImportResult(requests, null, null, warnings, requests.Source!.Format);
        }
        if (CurlImporter.LooksLikeCurl(text))
        {
            var (request, warnings) = CurlImporter.Parse(text);
            var collection = new ApiCollection { Name = request.Name, Requests = [request], Source = new ApiSource { Format = "curl command", Location = location } };
            return new ImportResult(collection, null, null, warnings, "curl command");
        }
        if (ApiWsdlImporter.IsWsdl(text, location)) return ApiWsdlImporter.Import(text, location);
        var document = StructuredText.Parse(text);
        if (document.Text("format") == ExportFormat)
        {
            var exported = document.Object("collection")?.Deserialize<ApiCollection>(ApiJson.Options) ?? throw new FormatException("The exported file holds no collection.");
            // The original may still be open beside it: folders and requests get new ids too, so nothing keyed by them is shared.
            exported.Id = ApiRequest.NewId();
            foreach (var (request, _) in exported.AllRequests()) request.Id = ApiRequest.NewId();
            Reidentify(exported.Folders);
            var specification = document.Text("specification");
            exported.HasSpecification = specification is not null;
            return new ImportResult(exported, null, specification, [], "WpfStudio collection");
        }
        if (OpenApiImporter.IsOpenApi(document))
        {
            var result = OpenApiImporter.Import(document, location);
            return new ImportResult(result.Collection, null, result.Specification, result.Warnings, result.Collection.Source!.Format);
        }
        if (PostmanImporter.IsCollection(document))
        {
            var (collection, warnings) = PostmanImporter.ImportCollection(document, location);
            return new ImportResult(collection, null, null, warnings, collection.Source!.Format);
        }
        if (PostmanImporter.IsEnvironment(document)) return new ImportResult(null, PostmanImporter.ImportEnvironment(document), null, [], "Postman environment");
        if (HarImporter.IsHar(document))
        {
            var (capture, warnings) = HarImporter.Import(document, location);
            return new ImportResult(capture, null, null, warnings, capture.Source!.Format);
        }
        if (InsomniaImporter.IsExport(document))
        {
            var (workspace, environment, warnings) = InsomniaImporter.Import(document, location);
            return new ImportResult(workspace, environment, null, warnings, environment is null ? "Insomnia v4" : "Insomnia environment");
        }
        throw new FormatException("This is not an OpenAPI or Swagger document, a Postman collection or environment, an Insomnia export, a HAR file, an exported WpfStudio collection, a .http file or a curl command.");
    }

    /// <summary>
    /// As <see cref="Import"/>, except that a WSDL is read off the calling thread, and the schemas it imports from the
    /// address it came from are fetched through <paramref name="fetch"/>.
    /// </summary>
    public static async Task<ImportResult> ImportAsync(string text, string location, ApiWsdlFetch? fetch, CancellationToken cancellationToken) =>
        ApiWsdlImporter.IsWsdl(text, location)
            ? await Task.Run(() => ApiWsdlImporter.ImportAsync(text, location, fetch, cancellationToken), cancellationToken).ConfigureAwait(false)
            : Import(text, location);

    private static void Reidentify(List<ApiFolder> folders)
    {
        foreach (var folder in folders)
        {
            folder.Id = ApiRequest.NewId();
            Reidentify(folder.Folders);
        }
    }

    /// <summary>
    /// A collection as a file to share or keep in source control. Secret variables, and credentials typed straight into a
    /// collection or request rather than through a variable, are left out: the file says where they go, not what they are.
    /// </summary>
    public static string Export(ApiCollection collection, string? specification)
    {
        var document = new JsonObject
        {
            ["format"] = ExportFormat,
            ["version"] = 1,
            ["collection"] = JsonSerializer.SerializeToNode(WithoutSecrets(collection), ApiJson.Options),
        };
        if (specification is not null) document["specification"] = specification;
        return document.ToJsonString(ApiJson.Options);
    }

    /// <summary>
    /// A copy of the collection as it may leave this computer: secret variables emptied, and the credentials and tokens
    /// of every sign-in and proxy removed. Every export starts from this.
    /// </summary>
    public static ApiCollection WithoutSecrets(ApiCollection collection)
    {
        var copy = ApiJson.Clone(collection);
        foreach (var variable in copy.Variables.Where(variable => variable.Secret)) variable.Value = "";
        Scrub(copy.Auth);
        ScrubProxy(copy.Proxy);
        foreach (var (request, _) in copy.AllRequests())
        {
            Scrub(request.Auth);
            ScrubProxy(request.Proxy);
        }
        return copy;

        static void ScrubProxy(ProxyOverride proxy)
        {
            if (!IsReference(proxy.Password)) proxy.Password = "";
        }
    }

    /// <summary>Removes what a sign-in holds in clear: tokens, passwords, keys and client secrets typed in, and any OAuth 2.0 token obtained. References to variables stay.</summary>
    internal static void Scrub(ApiAuth auth)
    {
        if (!IsReference(auth.Token)) auth.Token = "";
        if (!IsReference(auth.Password)) auth.Password = "";
        if (!IsReference(auth.KeyValue)) auth.KeyValue = "";
        if (auth.OAuth is not { } oauth) return;
        if (!IsReference(oauth.ClientSecret)) oauth.ClientSecret = "";
        if (!IsReference(oauth.Password)) oauth.Password = "";
        oauth.Token = null;
    }

    /// <summary>True for an empty value or one that is exactly one <c>{{variable}}</c>: neither is a secret.</summary>
    internal static bool IsReference(string value) => value.Trim() is var trimmed
        && (trimmed.Length == 0 || trimmed.StartsWith("{{", StringComparison.Ordinal) && trimmed.EndsWith("}}", StringComparison.Ordinal) && trimmed.IndexOf("}}", StringComparison.Ordinal) == trimmed.Length - 2);
}
