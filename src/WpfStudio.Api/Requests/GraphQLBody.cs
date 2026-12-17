using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WpfStudio.Api.Requests;

/// <summary>A GraphQL query and its variables as the JSON object servers expect: <c>{ "query": "…", "variables": { … } }</c>.</summary>
public static class GraphQLBody
{
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <param name="resolve">Fills in <c>{{variables}}</c> in the query and in the variables' JSON.</param>
    public static string Compose(string query, string variables, Func<string, string> resolve)
    {
        var payload = new JsonObject { ["query"] = resolve(query) };
        var text = resolve(variables).Trim();
        if (text.Length > 0)
        {
            JsonNode? node;
            try { node = JsonNode.Parse(text, documentOptions: Lenient); }
            catch (JsonException exception) { throw new ApiRequestException("The GraphQL variables are not valid JSON: " + exception.Message, exception); }
            if (node is not JsonObject) throw new ApiRequestException("The GraphQL variables must be a JSON object, such as { \"id\": 1 }.");
            payload["variables"] = node;
        }
        return payload.ToJsonString(Compact);
    }

    /// <summary>Splits a JSON envelope back into the query and its variables, indented; null when the text is not one.</summary>
    public static (string Query, string Variables)? Split(string body)
    {
        try
        {
            if (JsonNode.Parse(body, documentOptions: Lenient) is not JsonObject payload || payload["query"] is not JsonValue query || !query.TryGetValue<string>(out var text)) return null;
            return (text, payload["variables"] is JsonObject variables ? variables.ToJsonString(Models.ApiJson.Readable) : "");
        }
        catch (JsonException) { return null; }
    }
}
