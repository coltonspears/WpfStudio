using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Requests;

/// <summary>A GraphQL query and its variables as the JSON object servers expect: <c>{ "query": "…", "variables": { … }, "operationName": "…" }</c>.</summary>
public static class GraphQLBody
{
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <param name="resolve">Fills in <c>{{variables}}</c> in the query and in the variables' JSON.</param>
    /// <param name="operationName">Which operation of a document with several to run; sent as <c>operationName</c> when given.</param>
    public static string Compose(string query, string variables, Func<string, string> resolve, string? operationName = null)
    {
        var payload = new JsonObject { ["query"] = resolve(query) };
        if (!string.IsNullOrWhiteSpace(operationName)) payload["operationName"] = operationName.Trim();
        var text = resolve(variables).Trim();
        if (text.Length > 0)
        {
            JsonNode? node;
            try
            {
                node = JsonNode.Parse(text, documentOptions: Lenient);
            }
            catch (JsonException exception)
            {
                throw new ApiRequestException("The GraphQL variables are not valid JSON: " + exception.Message, exception);
            }
            if (node is not JsonObject) throw new ApiRequestException("The GraphQL variables must be a JSON object, such as { \"id\": 1 }.");
            payload["variables"] = node;
        }
        return payload.ToJsonString(Compact);
    }

    /// <summary>
    /// True for a GraphQL request whose method is GET: the query, variables and operation name then go in the address,
    /// as the GraphQL over HTTP specification describes, and there is no body.
    /// </summary>
    public static bool SendsInAddress(ApiRequest request) => request.BodyMode == BodyMode.GraphQL && request.Method.Trim().Equals("GET", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A copy of a GET GraphQL request with no body and its query, variables and operation name as enabled query rows,
    /// so the address is built and encoded the usual way. The rows hold resolved text; resolving it again when the
    /// address is built changes nothing, since values are already resolved through and what has no value stays as typed.
    /// Percent signs in the rows are written as <c>%25</c>, so a <c>%20</c> in the query reaches the server as typed.
    /// </summary>
    public static ApiRequest ForAddress(ApiRequest request, Func<string, string> resolve)
    {
        var payload = (JsonObject)JsonNode.Parse(Compose(request.Body, request.GraphQLVariables, resolve, request.GraphQLOperation))!;
        var copy = ApiJson.Clone(request);
        copy.BodyMode = BodyMode.None;
        copy.Query = [.. request.Query];
        // The address encoder keeps %XX escapes someone typed in a row; these values are data, so their percent signs are escaped first.
        foreach (var name in new[] { "query", "variables", "operationName" })
            if (payload[name] is { } value)
                copy.Query.Add(new KeyValue(name, (value is JsonValue text && text.TryGetValue<string>(out var plain) ? plain : value.ToJsonString(Compact)).Replace("%", "%25", StringComparison.Ordinal)));
        return copy;
    }

    /// <summary>Splits a JSON envelope back into the query and its variables, indented; null when the text is not one.</summary>
    public static (string Query, string Variables)? Split(string body)
    {
        try
        {
            if (JsonNode.Parse(body, documentOptions: Lenient) is not JsonObject payload || payload["query"] is not JsonValue query || !query.TryGetValue<string>(out var text)) return null;
            return (text, payload["variables"] is JsonObject variables ? variables.ToJsonString(Models.ApiJson.Readable) : "");
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
