using System.Text;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.History;

/// <summary>Two responses as the diff shows them, and whether they are the same.</summary>
public sealed record ResponseDiff(bool Same, string Before, string After, IReadOnlyList<string> Differences);

/// <summary>
/// Compares two responses as text: the body indented when it is JSON or XML, then the status, then the headers by name.
/// Headers that differ on every response, such as Date or a request id, are left out, so the same answer twice is "same".
/// </summary>
public static class ResponseComparison
{
    /// <summary>Headers that change from one response to the next without the answer changing.</summary>
    public static IReadOnlySet<string> VolatileHeaders { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Date", "Age", "Expires", "Last-Modified", "ETag", "Set-Cookie", "Content-Length", "Transfer-Encoding", "Connection", "Keep-Alive",
        "X-Request-Id", "Request-Id", "X-Correlation-Id", "X-Trace-Id", "traceparent", "tracestate", "X-Amzn-Trace-Id", "X-Amz-Cf-Id", "CF-Ray",
        "Server-Timing", "X-Runtime", "X-Response-Time", "Report-To", "NEL", "X-RateLimit-Remaining", "X-RateLimit-Reset", "RateLimit-Remaining", "RateLimit-Reset",
    };

    public static ResponseDiff Compare(ResponseRecord before, ResponseRecord after)
    {
        var differences = new List<string>();
        if (before.StatusCode != after.StatusCode) differences.Add($"Status {before.StatusCode} → {after.StatusCode}");
        var beforeBody = Body(before);
        var afterBody = Body(after);
        if (!string.Equals(beforeBody, afterBody, StringComparison.Ordinal)) differences.Add("Body");
        var beforeHeaders = Headers(before);
        var afterHeaders = Headers(after);
        if (!string.Equals(beforeHeaders, afterHeaders, StringComparison.Ordinal)) differences.Add("Headers");
        return new ResponseDiff(differences.Count == 0, Compose(before, beforeBody, beforeHeaders), Compose(after, afterBody, afterHeaders), differences);
    }

    /// <summary>One response as the comparison reads it.</summary>
    public static string Text(ResponseRecord record) => Compose(record, Body(record), Headers(record));

    private static string Compose(ResponseRecord record, string body, string headers)
    {
        var text = new StringBuilder(body.Length + headers.Length + 64);
        text.Append(body);
        if (body.Length > 0 && !body.EndsWith('\n')) text.Append('\n');
        text.Append("\n--- Status ---\n").Append(record.StatusCode).Append(' ').Append(record.ReasonPhrase).Append('\n');
        text.Append("\n--- Headers ---\n").Append(headers);
        return text.ToString();
    }

    private static string Body(ResponseRecord record)
    {
        if (record.Body.Length == 0) return record.BodyNote ?? "";
        var (pretty, _) = ApiSender.Prettify(record.Body, record.MediaType, record.Body.Length);
        return pretty.ReplaceLineEndings("\n");
    }

    private static string Headers(ResponseRecord record) => string.Concat(record.Headers
        .Where(header => !VolatileHeaders.Contains(header.Key))
        .OrderBy(header => header.Key, StringComparer.OrdinalIgnoreCase).ThenBy(header => header.Value, StringComparer.Ordinal)
        .Select(header => header.Key + ": " + header.Value + "\n"));
}
