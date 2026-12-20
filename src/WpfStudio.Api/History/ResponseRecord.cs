using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.History;

/// <summary>
/// One response a request received, as its history keeps it: status, timing, size, headers, the body up to
/// <see cref="ResponseHistory.MaxBodyCharacters"/>, and the request that produced it with its secrets left out.
/// </summary>
public sealed class ResponseRecord
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public string Id { get; set; } = ApiRequest.NewId();
    public DateTimeOffset ReceivedAt { get; set; } = DateTimeOffset.Now;
    public int StatusCode { get; set; }
    public string ReasonPhrase { get; set; } = "";
    public string HttpVersion { get; set; } = "";
    public long ElapsedMilliseconds { get; set; }
    /// <summary>The size of the body as received, which can be more than <see cref="Body"/> keeps.</summary>
    public long SizeBytes { get; set; }
    public string? MediaType { get; set; }
    public List<KeyValue> Headers { get; set; } = [];
    /// <summary>The body as text; empty for a picture or other binary body, which <see cref="BodyNote"/> then describes.</summary>
    public string Body { get; set; } = "";
    /// <summary>Why the body is not all here: it was cut at the size limit, or it was binary.</summary>
    public string? BodyNote { get; set; }
    /// <summary>Saved as an example: never trimmed, and what a new response is compared with.</summary>
    public bool IsExample { get; set; }
    public ResolvedRequest Request { get; set; } = new();
}

/// <summary>The request as it went out, with variables filled in and credentials and secret variables left as placeholders.</summary>
public sealed class ResolvedRequest
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public string Method { get; set; } = "GET";
    public string Url { get; set; } = "";
    public List<KeyValue> Headers { get; set; } = [];
    public string Body { get; set; } = "";
}

/// <summary>The responses one request received, newest first.</summary>
public sealed class ResponseHistoryFile
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public string RequestId { get; set; } = "";
    public List<ResponseRecord> Entries { get; set; } = [];
}
