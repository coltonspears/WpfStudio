using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Grpc;

/// <summary>One call as it goes on the wire: where, which method path, the message bytes, metadata and limits.</summary>
public sealed record GrpcTransportRequest(Uri Address, string MethodPath, byte[] Message)
{
    public IReadOnlyList<KeyValuePair<string, string>> Metadata { get; init; } = [];
    /// <summary>The time the server is given, sent as <c>grpc-timeout</c>; when it passes the call ends with DEADLINE_EXCEEDED.</summary>
    public TimeSpan? Deadline { get; init; }
    /// <summary>The largest reply message accepted, after decompression.</summary>
    public int MaxMessageBytes { get; init; } = GrpcTransport.DefaultMaxMessageBytes;
    public string UserAgent { get; init; } = GrpcTransport.UserAgent;
}

/// <summary>How a call ended on the wire.</summary>
public sealed class GrpcTransportResult
{
    public required GrpcStatus Status { get; init; }
    public IReadOnlyList<KeyValue> Headers { get; init; } = [];
    public IReadOnlyList<KeyValue> Trailers { get; init; } = [];
    public int HttpStatus { get; init; }
    public string HttpVersion { get; init; } = "";
    public long HeadersMilliseconds { get; init; }
    public long ElapsedMilliseconds { get; init; }
    public int MessageCount { get; init; }
    public long ReceivedBytes { get; init; }
}

/// <summary>
/// gRPC over HTTP/2 with <see cref="HttpClient"/>: each message framed with a compressed flag and a four-byte length,
/// <c>application/grpc</c>, <c>te: trailers</c>, metadata as headers, <c>grpc-timeout</c>, and the status read from the
/// trailers or from a trailers-only response. Replies compressed with gzip or deflate are expanded. The request
/// message is sent whole and the request side then closes, which is all a unary or server-streaming call needs.
/// </summary>
public static class GrpcTransport
{
    public const int DefaultMaxMessageBytes = 16 * 1024 * 1024;
    public const string UserAgent = "grpc-wpfstudio/1.0";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "content-type", "te", "host", "connection", "content-length", "transfer-encoding", "grpc-timeout", "grpc-encoding", "grpc-accept-encoding", "grpc-status", "grpc-message",
    };

    /// <summary>
    /// Makes the call. Each reply message is handed to <paramref name="onMessage"/> as it arrives. A status other than
    /// OK is a normal result, not an exception; a connection that cannot be made throws <see cref="HttpRequestException"/>,
    /// and cancellation throws <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async Task<GrpcTransportResult> CallAsync(
        HttpClient client,
        GrpcTransportRequest request,
        Func<byte[], Task>? onMessage,
        CancellationToken cancellationToken,
        TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        var startedAt = time.GetTimestamp();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (request.Deadline is { } limit) deadline.CancelAfter(limit);
        using var message = Build(request);
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && request.Deadline is { } passed)
        {
            return DeadlineExceeded(passed, time, startedAt, 0, 0);
        }
        using (response)
        {
            var headersAt = ElapsedMillisecondsSince(time, startedAt);
            var headers = Pairs(response.Headers.Concat(response.Content.Headers));
            var version = "HTTP/" + response.Version;
            GrpcTransportResult Result(GrpcStatus status, IReadOnlyList<KeyValue> trailers, int count, long bytes) => new()
            {
                Status = status,
                Headers = headers,
                Trailers = trailers,
                HttpStatus = (int)response.StatusCode,
                HttpVersion = version,
                HeadersMilliseconds = headersAt,
                ElapsedMilliseconds = ElapsedMillisecondsSince(time, startedAt),
                MessageCount = count,
                ReceivedBytes = bytes,
            };
            // A trailers-only response carries the status in its headers and has no body.
            if (StatusIn(response.Headers) is { } early) return Result(early, [], 0, 0);
            if (response.StatusCode != HttpStatusCode.OK)
                return Result(new GrpcStatus(GrpcStatus.FromHttp((int)response.StatusCode), $"The server answered HTTP {(int)response.StatusCode} {response.ReasonPhrase} without a gRPC status. Check that the address is the gRPC server's, such as https://localhost:5001."), [], 0, 0);
            var mediaType = response.Content.Headers.ContentType?.MediaType ?? "";
            if (!mediaType.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase))
                return Result(new GrpcStatus(GrpcStatusCode.Unknown, $"The server answered with {(mediaType.Length == 0 ? "no content type" : mediaType)}, not gRPC. Check the address and that the server speaks gRPC over HTTP/2."), [], 0, 0);
            var encoding = response.Headers.TryGetValues("grpc-encoding", out var encodings) ? encodings.FirstOrDefault()?.Trim() ?? "identity" : "identity";
            var count = 0;
            long received = 0;
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                var header = new byte[5];
                while (true)
                {
                    var read = await ReadFullyAsync(stream, header, deadline.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    if (read < header.Length) return Result(new GrpcStatus(GrpcStatusCode.Internal, "The reply ended in the middle of a message's header."), [], count, received);
                    var compressed = header[0] == 1;
                    var length = (long)(((uint)header[1] << 24) | ((uint)header[2] << 16) | ((uint)header[3] << 8) | header[4]);
                    if (length > request.MaxMessageBytes) return Result(TooLarge(length, request.MaxMessageBytes), [], count, received);
                    var payload = new byte[length];
                    if (await ReadFullyAsync(stream, payload, deadline.Token).ConfigureAwait(false) < length)
                        return Result(new GrpcStatus(GrpcStatusCode.Internal, "The reply ended in the middle of a message."), [], count, received);
                    received += length;
                    if (compressed)
                    {
                        if (encoding is not ("gzip" or "deflate"))
                            return Result(new GrpcStatus(GrpcStatusCode.Internal, $"A reply message is compressed with \"{encoding}\", which this client cannot read."), [], count, received);
                        byte[]? expanded;
                        try
                        {
                            expanded = Decompress(payload, encoding, request.MaxMessageBytes);
                        }
                        catch (InvalidDataException exception)
                        {
                            return Result(new GrpcStatus(GrpcStatusCode.Internal, "A compressed reply message could not be expanded: " + exception.Message), [], count, received);
                        }
                        if (expanded is null)
                            return Result(new GrpcStatus(GrpcStatusCode.ResourceExhausted, $"A reply message expands to more than the limit of {Size(request.MaxMessageBytes)}, so the call was stopped."), [], count, received);
                        payload = expanded;
                    }
                    count++;
                    if (onMessage is not null) await onMessage(payload).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && request.Deadline is { } passed)
            {
                return DeadlineExceeded(passed, time, startedAt, count, received);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException && !cancellationToken.IsCancellationRequested)
            {
                if (deadline.IsCancellationRequested && request.Deadline is { } passed) return DeadlineExceeded(passed, time, startedAt, count, received);
                return Result(new GrpcStatus(GrpcStatusCode.Unavailable, "The connection broke during the reply: " + exception.Message), [], count, received);
            }
            var trailers = Pairs(response.TrailingHeaders);
            var status = StatusIn(response.TrailingHeaders) ?? new GrpcStatus(GrpcStatusCode.Unknown, "The server ended the call without sending a status.");
            return Result(status, trailers, count, received);
        }
    }

    private static long ElapsedMillisecondsSince(TimeProvider time, long startedAt) =>
        (long)time.GetElapsedTime(startedAt).TotalMilliseconds;

    private static GrpcTransportResult DeadlineExceeded(TimeSpan deadline, TimeProvider time, long startedAt, int count, long received) => new()
    {
        Status = new GrpcStatus(GrpcStatusCode.DeadlineExceeded, $"No reply within the deadline of {Seconds(deadline)}."),
        ElapsedMilliseconds = ElapsedMillisecondsSince(time, startedAt),
        MessageCount = count,
        ReceivedBytes = received,
    };

    private static GrpcStatus TooLarge(long length, int limit) =>
        new(GrpcStatusCode.ResourceExhausted, $"A reply message is {Size(length)}, more than the limit of {Size(limit)}, so the call was stopped.");

    internal static string Size(long bytes) => bytes >= 1024 * 1024
        ? (bytes / (1024d * 1024)).ToString("0.#", CultureInfo.InvariantCulture) + " MB"
        : (bytes / 1024d).ToString("0.#", CultureInfo.InvariantCulture) + " KB";

    private static string Seconds(TimeSpan span) => span.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + (span.TotalSeconds == 1 ? " second" : " seconds");

    private static HttpRequestMessage Build(GrpcTransportRequest request)
    {
        var path = request.Address.AbsolutePath.TrimEnd('/') + request.MethodPath;
        var target = new UriBuilder(request.Address) { Path = path, Query = "", Fragment = "" }.Uri;
        var framed = new byte[request.Message.Length + 5];
        var length = (uint)request.Message.Length;
        framed[1] = (byte)(length >> 24);
        framed[2] = (byte)(length >> 16);
        framed[3] = (byte)(length >> 8);
        framed[4] = (byte)length;
        request.Message.CopyTo(framed, 5);
        var content = new ByteArrayContent(framed);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
        var message = new HttpRequestMessage(HttpMethod.Post, target)
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = content,
        };
        message.Headers.TE.Add(new TransferCodingWithQualityHeaderValue("trailers"));
        message.Headers.TryAddWithoutValidation("grpc-accept-encoding", "identity,gzip,deflate");
        if (request.Deadline is { } deadline) message.Headers.TryAddWithoutValidation("grpc-timeout", Timeout(deadline));
        var typedAgent = false;
        foreach (var (key, value) in request.Metadata)
        {
            var name = key.Trim().ToLowerInvariant();
            if (name.Length == 0 || Reserved.Contains(name) || name.StartsWith(':')) continue;
            typedAgent |= name == "user-agent";
            if (!message.Headers.TryAddWithoutValidation(name, name.EndsWith("-bin", StringComparison.Ordinal) ? BinaryValue(value) : value))
                throw new ArgumentException($"The metadata name \"{key}\" is not valid: use letters, digits, '-', '_' and '.'.", nameof(request));
        }
        if (!typedAgent) message.Headers.TryAddWithoutValidation("user-agent", request.UserAgent);
        return message;
    }

    /// <summary>
    /// A <c>-bin</c> metadata value travels as base64. A value typed as base64 is sent as it is; any other text is
    /// encoded as its UTF-8 bytes.
    /// </summary>
    internal static string BinaryValue(string value)
    {
        var trimmed = value.Trim();
        var padded = trimmed.PadRight(trimmed.Length + (4 - trimmed.Length % 4) % 4, '=');
        return padded.Length > 0 && Convert.TryFromBase64String(padded, new byte[padded.Length], out _) ? trimmed.TrimEnd('=') : Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=');
    }

    /// <summary><c>grpc-timeout</c>: at most eight digits and a unit.</summary>
    internal static string Timeout(TimeSpan deadline)
    {
        var ticks = Math.Max(0, deadline.Ticks);
        var milliseconds = ticks / TimeSpan.TicksPerMillisecond;
        if (ticks % TimeSpan.TicksPerMillisecond != 0 && ticks / 10 < 100_000_000) return (ticks / 10).ToString(CultureInfo.InvariantCulture) + "u";
        if (milliseconds < 100_000_000) return milliseconds.ToString(CultureInfo.InvariantCulture) + "m";
        var seconds = (long)Math.Ceiling(deadline.TotalSeconds);
        if (seconds < 100_000_000) return seconds.ToString(CultureInfo.InvariantCulture) + "S";
        return Math.Min(99_999_999, (long)Math.Ceiling(deadline.TotalHours)).ToString(CultureInfo.InvariantCulture) + "H";
    }

    private static GrpcStatus? StatusIn(HttpHeaders headers)
    {
        if (!headers.TryGetValues("grpc-status", out var values)) return null;
        var text = values.FirstOrDefault()?.Trim() ?? "";
        var message = headers.TryGetValues("grpc-message", out var messages) ? GrpcStatus.DecodeMessage(messages.FirstOrDefault()) : "";
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var code)
            ? new GrpcStatus(code, message)
            : new GrpcStatus(GrpcStatusCode.Unknown, $"The server sent the status \"{text}\", which is not a number. {message}".Trim());
    }

    private static List<KeyValue> Pairs(IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers) =>
        headers.SelectMany(header => header.Value.Select(value => new KeyValue(header.Key, header.Key.Equals("grpc-message", StringComparison.OrdinalIgnoreCase) ? GrpcStatus.DecodeMessage(value) : value))).ToList();

    private static async Task<int> ReadFullyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    /// <summary>The expanded bytes; null when they would pass the limit or the encoding is not one this client reads.</summary>
    private static byte[]? Decompress(byte[] payload, string encoding, int limit)
    {
        using var input = new MemoryStream(payload, writable: false);
        using Stream? expander = encoding switch
        {
            "gzip" => new GZipStream(input, CompressionMode.Decompress),
            "deflate" => new ZLibStream(input, CompressionMode.Decompress),
            _ => null,
        };
        if (expander is null) return null;
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = expander.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > limit) return null;
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
}
