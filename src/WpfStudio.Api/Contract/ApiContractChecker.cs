using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfStudio.Api.Import;

namespace WpfStudio.Api.Contract;

/// <summary>
/// Holds one response against the operation its request calls: the status is documented (or <c>default</c> is), the content type
/// is documented for that status, the JSON body fits the schema, the headers the description marks required are there, and a
/// deprecated operation gets a warning.
/// </summary>
internal sealed class ApiContractChecker(ApiContractDocument document)
{
    /// <summary>How many findings one response keeps; the rest are counted.</summary>
    public const int MaxFindings = 100;
    /// <summary>The longest body held against a schema, in characters.</summary>
    public const int MaxBodyCharacters = 8 * 1024 * 1024;
    private static readonly JsonDocumentOptions BodyOptions = new() { MaxDepth = 256 };
    private readonly ApiContractSchemaValidator _validator = new(document);

    public ApiContractFindingSink Check(ApiContractOperation operation, string method, ApiContractResponse response, int maxFindings = MaxFindings)
    {
        var sink = new ApiContractFindingSink(Math.Max(1, maxFindings));
        if (operation.Info.Deprecated) sink.Add("operation", "deprecated", "an operation that is not deprecated", operation.Info.Label + " is deprecated", ApiContractSeverity.Warning);
        var (responsesNode, responsesProblem) = document.Resolve(new ApiContractNode(operation.Node.Object?["responses"], operation.Node.File));
        if (responsesProblem is not null)
        {
            sink.Add("operation", "$ref", "the operation's responses", responsesProblem, ApiContractSeverity.Warning);
            return sink;
        }
        if (responsesNode.Object is not { Count: > 0 } responses)
        {
            sink.Add("status", "status", "a documented status", "the operation documents no responses", ApiContractSeverity.Warning);
            return sink;
        }

        var status = response.StatusCode.ToString(CultureInfo.InvariantCulture);
        var key = responses.ContainsKey(status) ? status
            : responses.Select(entry => entry.Key).FirstOrDefault(name => name.Length == 3 && name[0] == status[0] && name.EndsWith("XX", StringComparison.OrdinalIgnoreCase))
            ?? (responses.ContainsKey("default") ? "default" : null);
        if (key is null)
        {
            sink.Add("status", "status", "one of " + string.Join(", ", responses.Select(entry => entry.Key)), status);
            return sink;
        }
        var (documented, problem) = document.Resolve(new ApiContractNode(responses[key], responsesNode.File));
        if (problem is not null)
        {
            sink.Add("status", "$ref", $"the {key} response", problem, ApiContractSeverity.Warning);
            return sink;
        }
        if (documented.Object is not { } described) return sink;

        CheckHeaders(described, documented.File, response, sink);
        CheckContent(described, documented.File, key, method, response, sink);
        return sink;
    }

    private void CheckHeaders(JsonObject described, ApiContractFile file, ApiContractResponse response, ApiContractFindingSink sink)
    {
        foreach (var (name, node) in described.Object("headers") ?? [])
        {
            // The description of Content-Type as a header is ignored: the content map says what it may be.
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) continue;
            var (header, problem) = document.Resolve(new ApiContractNode(node, file));
            if (problem is not null)
            {
                sink.Add("headers/" + name, "$ref", "the header's description", problem, ApiContractSeverity.Warning);
                continue;
            }
            if (header.Object.Flag("required") && !response.Headers.Any(row => row.Key.Equals(name, StringComparison.OrdinalIgnoreCase)))
                sink.Add("headers/" + name, "header", $"the {name} header", "missing");
        }
    }

    private void CheckContent(JsonObject described, ApiContractFile file, string key, string method, ApiContractResponse response, ApiContractFindingSink sink)
    {
        var content = described.Object("content");
        var mediaType = BaseType(response.MediaType ?? response.Headers.FirstOrDefault(row => row.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value);
        var noBody = response.Body.Length == 0 && response.BodyNote is null;
        if (content is not { Count: > 0 })
        {
            if (!noBody && mediaType is not null) sink.Add("content-type", "content-type", $"no body: the {key} response documents none", mediaType);
            return;
        }
        var documentedTypes = string.Join(", ", content.Select(entry => entry.Key));
        if (mediaType is null)
        {
            if (noBody)
            {
                if (method != "HEAD") sink.Add("body", "body", "a body: " + documentedTypes, "none", ApiContractSeverity.Warning);
            }
            else sink.Add("content-type", "content-type", documentedTypes, "none");
            return;
        }
        var match = content.Select(entry => entry.Key).FirstOrDefault(name => BaseType(name) == mediaType)
            ?? content.Select(entry => entry.Key).FirstOrDefault(name => BaseType(name) is { } type && type.EndsWith("/*", StringComparison.Ordinal) && mediaType.StartsWith(type[..^1], StringComparison.Ordinal))
            ?? content.Select(entry => entry.Key).FirstOrDefault(name => BaseType(name) == "*/*");
        if (match is null)
        {
            sink.Add("content-type", "content-type", documentedTypes, mediaType);
            return;
        }
        if (method == "HEAD") return;
        var (media, problem) = document.Resolve(new ApiContractNode(content[match], file));
        if (problem is not null)
        {
            sink.Add("content-type", "$ref", match, problem, ApiContractSeverity.Warning);
            return;
        }
        if (media.Object?["schema"] is not { } schema || !IsJson(mediaType)) return;
        if (response.BodyNote is { } note)
        {
            sink.Add("body", "body", "the whole body, to hold against the schema", note + " It was not held against the schema.", ApiContractSeverity.Warning);
            return;
        }
        if (response.Body.Length > MaxBodyCharacters)
        {
            sink.Add("body", "body", $"a body of at most {MaxBodyCharacters / (1024 * 1024)} MB to hold against the schema", $"{response.Body.Length:N0} characters; not checked", ApiContractSeverity.Warning);
            return;
        }
        if (noBody)
        {
            sink.Add("", "json", "a JSON body", "an empty body");
            return;
        }
        JsonDocument body;
        try
        {
            body = JsonDocument.Parse(response.Body, BodyOptions);
        }
        catch (JsonException exception)
        {
            sink.Add("", "json", "a JSON body", "not JSON: " + exception.Message);
            return;
        }
        using (body) _validator.Validate(body.RootElement, new ApiContractNode(schema, media.File), "", sink);
    }

    /// <summary>The type and subtype, lower case, without parameters: <c>application/json</c> for <c>application/json; charset=utf-8</c>.</summary>
    internal static string? BaseType(string? mediaType)
    {
        if (string.IsNullOrWhiteSpace(mediaType)) return null;
        var semicolon = mediaType.IndexOf(';', StringComparison.Ordinal);
        return (semicolon >= 0 ? mediaType[..semicolon] : mediaType).Trim().ToLowerInvariant();
    }

    private static bool IsJson(string mediaType) => mediaType == "application/json" || mediaType.EndsWith("+json", StringComparison.Ordinal) || mediaType.EndsWith("/json", StringComparison.Ordinal);
}
