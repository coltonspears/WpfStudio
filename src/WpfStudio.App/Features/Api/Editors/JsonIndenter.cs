using System.Text.Json;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// Indents JSON, so that a pasted one-liner can be read and edited.
/// </summary>
internal static class JsonIndenter
{
    private static readonly JsonDocumentOptions Lenient = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>
    /// The JSON with one value per line. A blank text stays as it is, and so does one that is not JSON.
    /// </summary>
    public static JsonIndentResult Indent(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new JsonIndentResult(json);
        }

        try
        {
            using var document = JsonDocument.Parse(json, Lenient);

            return new JsonIndentResult(JsonSerializer.Serialize(document.RootElement, ApiJson.Readable));
        }
        catch (JsonException exception)
        {
            return new JsonIndentResult(json, exception.Message);
        }
    }
}
