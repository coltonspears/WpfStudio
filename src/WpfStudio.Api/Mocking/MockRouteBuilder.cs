using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Mocking;

/// <summary>Routes made from a collection's saved requests or from an OpenAPI description, ready to edit.</summary>
public static partial class MockRouteBuilder
{
    private static readonly string[] OperationMethods = ["get", "put", "post", "delete", "options", "head", "patch", "trace"];

    /// <summary>An empty 200 for the user to fill in.</summary>
    public static MockResponse EmptyResponse() => new() { Name = "OK", StatusCode = 200, ContentType = "application/json", Body = "" };

    /// <summary>
    /// One route per saved request, by method and path. Its response is the one <paramref name="lastResponse"/> gives for
    /// the request (such as the last response received for it), or an empty 200.
    /// </summary>
    public static List<MockRoute> FromCollection(ApiCollection collection, Func<ApiRequest, MockResponse?>? lastResponse = null)
    {
        var routes = new List<MockRoute>();
        foreach (var (request, folders) in collection.AllRequests())
        {
            routes.Add(new MockRoute
            {
                Method = request.Method.Trim() is { Length: > 0 } method ? method.ToUpperInvariant() : "GET",
                Path = PathOf(request.Url),
                Source = collection.Name,
                Name = string.Join(" / ", folders.Select(folder => folder.Name).Append(request.Name)),
                Responses = [lastResponse?.Invoke(request) ?? EmptyResponse()],
            });
        }
        return routes;
    }

    /// <summary>
    /// The path part of a request's address as a route template: <c>{{baseUrl}}/orders/{id}</c> and
    /// <c>https://api.example.com/orders/:id</c> both give <c>/orders/{id}</c>-style templates, and a <c>{{name}}</c>
    /// segment becomes the <c>{name}</c> parameter.
    /// </summary>
    public static string PathOf(string? url)
    {
        var text = (url ?? "").Trim();
        var mark = text.IndexOfAny(['?', '#']);
        if (mark >= 0) text = text[..mark];
        // The server part: a leading {{variable}} such as {{baseUrl}}, or a scheme and host.
        if (LeadingVariable().Match(text) is { Success: true } variable) text = text[variable.Length..];
        else if (text.IndexOf("://", StringComparison.Ordinal) is var scheme and >= 0)
        {
            var slash = text.IndexOf('/', scheme + 3);
            text = slash < 0 ? "/" : text[slash..];
        }
        text = WholeSegmentVariable().Replace(text, match => "{" + match.Groups["name"].Value.Trim() + "}");
        return MockRouter.NormalizePath(text);
    }

    /// <summary>
    /// One route per operation of an OpenAPI 3 or Swagger 2 document, with a response for each status it describes: the
    /// description's example, or a body generated from its schema. The first success response is the default; the
    /// others are picked with the <c>x-mock-response</c> header, by status code or name.
    /// </summary>
    public static List<MockRoute> FromOpenApi(JsonNode document, List<string>? warnings = null)
    {
        if (document is not JsonObject root || !OpenApiImporter.IsOpenApi(root))
            throw new FormatException("This is not an OpenAPI or Swagger document: it has neither an 'openapi' nor a 'swagger' field.");
        var isSwagger2 = root.Text("swagger") is not null;
        var source = root.Object("info").Text("title") is { Length: > 0 } title ? title : "OpenAPI";
        var routes = new List<MockRoute>();
        foreach (var (path, pathNode) in root.Object("paths") ?? [])
        {
            if (pathNode is not JsonObject pathItem) continue;
            if (pathItem.Text("$ref") is not null)
            {
                warnings?.Add($"{path} refers to a path item in another file, which is not followed.");
                continue;
            }
            foreach (var method in OperationMethods)
            {
                if (pathItem.Object(method) is not { } operation) continue;
                var responses = Responses(root, isSwagger2, operation);
                if (responses.Count == 0) responses.Add(EmptyResponse());
                routes.Add(new MockRoute
                {
                    Method = method.ToUpperInvariant(),
                    Path = MockRouter.NormalizePath(path),
                    Source = source,
                    Name = operation.Text("summary") is { Length: > 0 } summary ? summary : operation.Text("operationId") ?? "",
                    Rule = responses.Count > 1 ? MockResponseRule.ByHeader : MockResponseRule.First,
                    Responses = responses,
                });
            }
        }
        if (routes.Count == 0) warnings?.Add("The document describes no operations.");
        return routes;
    }

    private static List<MockResponse> Responses(JsonObject root, bool isSwagger2, JsonObject operation)
    {
        var entries = (operation.Object("responses") ?? []).Select(entry => (Code: StatusOf(entry.Key), entry.Key, Response: Resolve(root, entry.Value))).Where(entry => entry.Response is not null).Select(entry => (entry.Code, entry.Key, Response: entry.Response!)).ToList();
        // "default" stands for every other status: a success when nothing else is one, an error otherwise.
        var hasSuccess = entries.Any(entry => entry.Code is >= 200 and < 300);
        var ordered = entries.Select(entry => (Code: entry.Code ?? (hasSuccess ? 500 : 200), entry.Key, entry.Response))
            .OrderBy(entry => entry.Code is >= 200 and < 300 ? 0 : 1).ThenBy(entry => entry.Code).ToList();
        var produces = (operation.Array("produces") ?? root.Array("produces") ?? []).Select(entry => entry?.ToString() ?? "").Where(entry => entry.Length > 0).ToList();
        var result = new List<MockResponse>();
        foreach (var (code, key, response) in ordered)
        {
            var description = response.Text("description")?.Trim() ?? "";
            var mock = new MockResponse
            {
                Name = description.Length is > 0 and <= 60 && !description.Contains('\n', StringComparison.Ordinal) ? description : MockStatusCodes.Reason(code),
                StatusCode = code,
                ContentType = "",
            };
            if (key == "default") mock.Name = "default";
            JsonNode? example;
            string mediaType;
            if (isSwagger2)
            {
                mediaType = produces.OrderBy(MediaRank).FirstOrDefault() ?? "application/json";
                example = response.Object("examples")?.FirstOrDefault(entry => entry.Key == mediaType).Value?.DeepClone()
                    ?? (response["schema"] is { } schema ? SchemaExamples.Generate(schema, root, forRequest: false) : null);
                if (response["schema"] is null && example is null) mediaType = "";
            }
            else
            {
                var (type, media) = (response.Object("content") ?? []).Select(entry => (entry.Key, Media: entry.Value as JsonObject)).OrderBy(entry => MediaRank(entry.Key)).FirstOrDefault();
                mediaType = type ?? "";
                example = media?["example"]?.DeepClone()
                    ?? media.Object("examples")?.Select(entry => Resolve(root, entry.Value)?["value"]).FirstOrDefault(value => value is not null)?.DeepClone()
                    ?? (media?["schema"] is { } schema ? SchemaExamples.Generate(schema, root, forRequest: false) : null);
            }
            mock.ContentType = mediaType;
            mock.Body = example is null ? "" : mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) || mediaType.Length == 0 ? example.ToJsonString(ApiJson.Readable) : example.AsParameterText();
            if (mock.Body.Length > 0 && mock.ContentType.Length == 0) mock.ContentType = "application/json";
            result.Add(mock);
        }
        return result;
    }

    // "404" → 404; "4XX" → 400; "default" → null.
    private static int? StatusOf(string key)
    {
        if (int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var code) && code is >= 100 and <= 599) return code;
        if (key.Length == 3 && key[0] is >= '1' and <= '5' && key[1..].Equals("XX", StringComparison.OrdinalIgnoreCase)) return (key[0] - '0') * 100;
        return null;
    }

    private static int MediaRank(string mediaType) =>
        mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) ? 0
        : mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) ? 1
        : mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ? 2
        : mediaType.Contains("xml", StringComparison.OrdinalIgnoreCase) ? 3 : 4;

    private static JsonObject? Resolve(JsonObject root, JsonNode? node)
    {
        for (var hops = 0; hops < 16 && node is JsonObject obj && obj.Text("$ref") is { } reference; hops++) node = JsonPointer.Resolve(root, reference);
        return node as JsonObject;
    }

    [GeneratedRegex(@"^\{\{[^{}]+\}\}")]
    private static partial Regex LeadingVariable();

    [GeneratedRegex(@"(?<=/)\{\{(?<name>[^{}]+)\}\}(?=/|$)")]
    private static partial Regex WholeSegmentVariable();
}
