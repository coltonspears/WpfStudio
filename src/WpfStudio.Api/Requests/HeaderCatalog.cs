namespace WpfStudio.Api.Requests;

/// <summary>
/// The standard request headers, offered as a header's name is typed, and the usual values of the common ones, offered
/// for its value. Anything else can still be typed.
/// </summary>
public static class HeaderCatalog
{
    public static IReadOnlyList<string> Names { get; } =
    [
        "Accept", "Accept-Charset", "Accept-Encoding", "Accept-Language", "Authorization", "Cache-Control", "Connection", "Content-Disposition",
        "Content-Encoding", "Content-Language", "Content-Length", "Content-Type", "Cookie", "Date", "DNT", "Expect", "Forwarded", "From", "Host",
        "If-Match", "If-Modified-Since", "If-None-Match", "If-Range", "If-Unmodified-Since", "Idempotency-Key", "Max-Forwards", "Origin", "Pragma",
        "Prefer", "Priority", "Proxy-Authorization", "Range", "Referer", "TE", "Traceparent", "Tracestate", "Upgrade", "User-Agent", "Via",
        "X-API-Key", "X-Correlation-ID", "X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto", "X-HTTP-Method-Override", "X-Request-ID", "X-Requested-With",
    ];

    private static readonly string[] MediaTypes =
    [
        "application/json", "application/xml", "text/plain", "text/html", "application/x-www-form-urlencoded", "multipart/form-data",
        "application/octet-stream", "application/problem+json", "application/merge-patch+json", "application/json-patch+json", "text/csv", "*/*",
    ];

    private static readonly Dictionary<string, string[]> Values = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Accept"] = ["application/json", "application/xml", "text/plain", "text/html", "application/problem+json", "text/event-stream", "*/*"],
        ["Content-Type"] = MediaTypes,
        ["Accept-Encoding"] = ["gzip, deflate, br", "gzip", "deflate", "br", "identity"],
        ["Accept-Language"] = ["en-US,en;q=0.9", "en", "de", "fr", "*"],
        ["Accept-Charset"] = ["utf-8"],
        ["Cache-Control"] = ["no-cache", "no-store", "max-age=0", "must-revalidate", "only-if-cached"],
        ["Pragma"] = ["no-cache"],
        ["Authorization"] = ["Bearer {{token}}", "Basic ", "Digest ", "ApiKey ", "Token "],
        ["Proxy-Authorization"] = ["Basic ", "Bearer "],
        ["Connection"] = ["keep-alive", "close"],
        ["Expect"] = ["100-continue"],
        ["Prefer"] = ["return=minimal", "return=representation", "respond-async", "wait=10"],
        ["X-Requested-With"] = ["XMLHttpRequest"],
        ["X-HTTP-Method-Override"] = ["PATCH", "PUT", "DELETE"],
        ["Idempotency-Key"] = ["{{$guid}}"],
        ["X-Request-ID"] = ["{{$guid}}"],
        ["X-Correlation-ID"] = ["{{$guid}}"],
        ["DNT"] = ["1"],
        ["Upgrade"] = ["websocket", "h2c"],
    };

    /// <summary>The usual values of a header, or none when it has no common ones.</summary>
    public static IReadOnlyList<string> ValuesFor(string? name) => Values.TryGetValue((name ?? "").Trim(), out var values) ? values : [];
}
