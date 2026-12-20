using System.Globalization;
using System.Text;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Mocking;

/// <summary>A request the mock server cannot serve, with the status that says why.</summary>
internal sealed class MockHttpException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

/// <summary>A request read off the wire: the request line, the headers, and the body, which may have been cut short for the log.</summary>
internal sealed record MockHttpRequest(string Method, string Target, string Version, List<KeyValue> Headers, byte[] Body);

/// <summary>
/// Reads one HTTP/1.1 request from a connection, within limits on the header and body sizes: a <c>Content-Length</c>
/// body or a chunked one. Anything it cannot read safely is refused with a 4xx status rather than guessed at.
/// </summary>
internal sealed class MockHttpReader(Stream stream, MockServerOptions options)
{
    private const int MaxHeaderCount = 100;
    private readonly byte[] _buffer = new byte[16 * 1024];
    private int _start, _end;

    /// <summary>The request, or null when the connection closed before sending anything.</summary>
    public async Task<MockHttpRequest?> ReadAsync(Func<Task> sendContinue, CancellationToken cancellationToken)
    {
        var budget = options.MaxHeaderBytes;
        string? line;
        // A client may send an empty line before the request line (RFC 9112, 2.2).
        do
        {
            line = await ReadLineAsync(budget, cancellationToken).ConfigureAwait(false);
            if (line is null) return null;
            budget -= line.Length + 2;
        }
        while (line.Length == 0);
        var parts = line.Split(' ');
        if (parts.Length != 3 || !MockRouter.IsToken(parts[0]) || parts[1].Length == 0 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
            throw new MockHttpException(400, "The request line is not 'METHOD /path HTTP/1.1'.");
        var headers = new List<KeyValue>();
        while (true)
        {
            var header = await ReadLineAsync(budget, cancellationToken).ConfigureAwait(false) ?? throw new MockHttpException(400, "The connection closed in the middle of the headers.");
            budget -= header.Length + 2;
            if (header.Length == 0) break;
            if (header[0] is ' ' or '\t') throw new MockHttpException(400, "Folded header lines are not accepted.");
            var colon = header.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0 || !MockRouter.IsToken(header[..colon])) throw new MockHttpException(400, "A header line has no valid name.");
            if (headers.Count >= MaxHeaderCount) throw new MockHttpException(431, $"More than {MaxHeaderCount} headers.");
            headers.Add(new KeyValue(header[..colon], header[(colon + 1)..].Trim(' ', '\t')));
        }
        var request = new MockHttpRequest(parts[0], parts[1], parts[2], headers, []);
        var transfer = Values(headers, "Transfer-Encoding");
        var lengths = Values(headers, "Content-Length").SelectMany(value => value.Split(',')).Select(value => value.Trim()).Distinct().ToList();
        if (transfer.Count > 0 && lengths.Count > 0) throw new MockHttpException(400, "The request has both Transfer-Encoding and Content-Length.");
        if (transfer.Count > 0)
        {
            var codings = transfer.SelectMany(value => value.Split(',')).Select(value => value.Trim()).Where(value => value.Length > 0).ToList();
            if (codings.Count == 0 || !codings[^1].Equals("chunked", StringComparison.OrdinalIgnoreCase))
                throw new MockHttpException(400, "Only a chunked Transfer-Encoding is understood.");
            await ContinueIfAskedAsync(headers, sendContinue).ConfigureAwait(false);
            return request with { Body = await ReadChunkedAsync(cancellationToken).ConfigureAwait(false) };
        }
        if (lengths.Count == 0) return request;
        if (lengths.Count > 1 || !long.TryParse(lengths[0], NumberStyles.None, CultureInfo.InvariantCulture, out var length))
            throw new MockHttpException(400, "The Content-Length is not one whole number.");
        if (length > options.MaxRequestBodyBytes) throw new MockHttpException(413, $"The body is {length:N0} bytes; the mock server accepts at most {options.MaxRequestBodyBytes:N0}.");
        if (length == 0) return request;
        await ContinueIfAskedAsync(headers, sendContinue).ConfigureAwait(false);
        var body = new byte[length];
        await ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        return request with { Body = body };
    }

    private static async Task ContinueIfAskedAsync(List<KeyValue> headers, Func<Task> sendContinue)
    {
        if (Values(headers, "Expect").Any(value => value.Equals("100-continue", StringComparison.OrdinalIgnoreCase))) await sendContinue().ConfigureAwait(false);
    }

    private static List<string> Values(List<KeyValue> headers, string name) =>
        headers.Where(header => header.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(header => header.Value).ToList();

    private async Task<byte[]> ReadChunkedAsync(CancellationToken cancellationToken)
    {
        using var body = new MemoryStream();
        while (true)
        {
            var line = await ReadLineAsync(1024, cancellationToken, 400).ConfigureAwait(false) ?? throw new MockHttpException(400, "The connection closed in the middle of a chunked body.");
            var semicolon = line.IndexOf(';', StringComparison.Ordinal);
            var sizeText = (semicolon < 0 ? line : line[..semicolon]).Trim();
            if (sizeText.Length is 0 or > 15 || !long.TryParse(sizeText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size))
                throw new MockHttpException(400, "A chunk size is not a hexadecimal number.");
            if (size == 0) break;
            if (body.Length + size > options.MaxRequestBodyBytes) throw new MockHttpException(413, $"The body is longer than the {options.MaxRequestBodyBytes:N0} bytes the mock server accepts.");
            var chunk = new byte[size];
            await ReadExactlyAsync(chunk, cancellationToken).ConfigureAwait(false);
            body.Write(chunk);
            if (await ReadLineAsync(2, cancellationToken, 400).ConfigureAwait(false) is not "") throw new MockHttpException(400, "A chunk is longer than its size says.");
        }
        // Trailer fields are read and dropped.
        var budget = options.MaxHeaderBytes;
        while (true)
        {
            var trailer = await ReadLineAsync(budget, cancellationToken).ConfigureAwait(false);
            if (trailer is null || trailer.Length == 0) break;
            budget -= trailer.Length + 2;
        }
        return body.ToArray();
    }

    /// <summary>One line without its CRLF (a bare LF is accepted too); null at the end of the stream before any byte.</summary>
    /// <param name="tooLong">The status for a line longer than <paramref name="maxLength"/>: 431 for headers, 400 for chunk lines.</param>
    private async Task<string?> ReadLineAsync(int maxLength, CancellationToken cancellationToken, int tooLong = 431)
    {
        if (maxLength <= 0) throw new MockHttpException(tooLong, "The request headers are too large.");
        var line = new StringBuilder();
        while (true)
        {
            if (_start == _end && !await FillAsync(cancellationToken).ConfigureAwait(false))
                return line.Length == 0 ? null : throw new MockHttpException(400, "The connection closed in the middle of a line.");
            var newline = Array.IndexOf(_buffer, (byte)'\n', _start, _end - _start);
            var stop = newline < 0 ? _end : newline;
            if (line.Length + stop - _start > maxLength + 1) throw new MockHttpException(tooLong, "A line of the request is too long.");
            line.Append(Encoding.Latin1.GetString(_buffer, _start, stop - _start));
            if (newline < 0)
            {
                _start = _end;
                continue;
            }
            _start = newline + 1;
            if (line.Length > 0 && line[^1] == '\r') line.Length--;
            return line.ToString();
        }
    }

    private async Task ReadExactlyAsync(byte[] target, CancellationToken cancellationToken)
    {
        var filled = 0;
        while (filled < target.Length)
        {
            if (_start == _end && !await FillAsync(cancellationToken).ConfigureAwait(false)) throw new MockHttpException(400, "The connection closed before the whole body arrived.");
            var count = Math.Min(_end - _start, target.Length - filled);
            Buffer.BlockCopy(_buffer, _start, target, filled, count);
            _start += count;
            filled += count;
        }
    }

    private async Task<bool> FillAsync(CancellationToken cancellationToken)
    {
        _start = 0;
        _end = await stream.ReadAsync(_buffer, cancellationToken).ConfigureAwait(false);
        return _end > 0;
    }
}

/// <summary>Writes responses: a status line, headers with <c>Connection: close</c>, and the body.</summary>
internal static class MockHttpWriter
{
    public static async Task WriteAsync(Stream stream, int statusCode, IEnumerable<KeyValue> headers, byte[] body, bool includeBody, CancellationToken cancellationToken)
    {
        var head = new StringBuilder();
        head.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {statusCode} {MockStatusCodes.Reason(statusCode)}\r\n");
        foreach (var header in headers) head.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
        // 1xx, 204 and 304 responses carry no body and no length (RFC 9110, 8.6).
        var bodyless = statusCode is < 200 or 204 or 304;
        if (!bodyless) head.Append(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n");
        head.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.Latin1.GetBytes(head.ToString()), cancellationToken).ConfigureAwait(false);
        if (includeBody && !bodyless && body.Length > 0) await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Status codes with their names, for the status dropdown and the status line.</summary>
public static class MockStatusCodes
{
    public static IReadOnlyList<(int Code, string Reason)> Common { get; } =
    [
        (200, "OK"), (201, "Created"), (202, "Accepted"), (204, "No Content"),
        (301, "Moved Permanently"), (302, "Found"), (304, "Not Modified"), (307, "Temporary Redirect"), (308, "Permanent Redirect"),
        (400, "Bad Request"), (401, "Unauthorized"), (403, "Forbidden"), (404, "Not Found"), (405, "Method Not Allowed"), (406, "Not Acceptable"),
        (408, "Request Timeout"), (409, "Conflict"), (410, "Gone"), (412, "Precondition Failed"), (413, "Content Too Large"), (415, "Unsupported Media Type"),
        (421, "Misdirected Request"), (422, "Unprocessable Content"), (429, "Too Many Requests"), (431, "Request Header Fields Too Large"),
        (500, "Internal Server Error"), (501, "Not Implemented"), (502, "Bad Gateway"), (503, "Service Unavailable"), (504, "Gateway Timeout"),
    ];

    public static string Reason(int code) => Common.FirstOrDefault(entry => entry.Code == code).Reason ?? (code switch
    {
        100 => "Continue",
        >= 200 and < 300 => "Success",
        >= 300 and < 400 => "Redirection",
        >= 400 and < 500 => "Client Error",
        _ => "Server Error",
    });

    /// <summary>"404 Not Found".</summary>
    public static string Label(int code) => code.ToString(CultureInfo.InvariantCulture) + " " + Reason(code);
}
