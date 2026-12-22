using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfStudio.Api.Models;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Requests;

/// <summary>What came back.</summary>
public sealed class ApiResponse
{
    public int StatusCode { get; init; }
    public string ReasonPhrase { get; init; } = "";
    public string HttpVersion { get; init; } = "";
    public IReadOnlyList<KeyValue> Headers { get; init; } = [];
    public IReadOnlyList<KeyValue> Cookies { get; init; } = [];
    public byte[] Body { get; init; } = [];
    /// <summary>The body was longer than <see cref="ApiSender.MaxBodyBytes"/>; <see cref="Body"/> holds its start.</summary>
    public bool Truncated { get; init; }
    public long ElapsedMilliseconds { get; init; }
    public long HeadersMilliseconds { get; init; }
    public string? MediaType { get; init; }
    public string Text { get; init; } = "";
    /// <summary>The body indented when it is JSON or XML, otherwise the text as received.</summary>
    public string Pretty { get; init; } = "";
    public bool IsJson { get; init; }
    public Uri? Address { get; init; }
    public string Proxy { get; init; } = "";
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public bool IsSuccess => StatusCode is >= 200 and < 300;
}

/// <summary>Connection profile that determines which pooled handler an outbound request uses.</summary>
public sealed record ApiHandlerKey(ProxyConfiguration Proxy, bool VerifyCertificates, bool FollowRedirects, bool UseCookies);

/// <summary>Limits and connection pool defaults for <see cref="ApiSender"/>.</summary>
public sealed class ApiSenderOptions
{
    public int MaxBodyBytes { get; set; } = ApiSender.MaxBodyBytes;
    public int MaxPrettyBytes { get; set; } = 8 * 1024 * 1024;
    public int MaxHandlers { get; set; } = 12;
    public TimeSpan ConnectTimeout { get; set; } = ApiHttpHandler.DefaultConnectTimeout;
    public TimeSpan PooledConnectionLifetime { get; set; } = ApiHttpHandler.DefaultPooledConnectionLifetime;
}

/// <summary>
/// Sends requests. One handler per distinct proxy and connection setting is kept, so connections are reused between
/// sends, and all share one cookie jar.
/// </summary>
public sealed partial class ApiSender : IDisposable
{
    public const int MaxBodyBytes = 64 * 1024 * 1024;
    private const int DefaultMaxPrettyBytes = 8 * 1024 * 1024;
    private const int MaxInitialBodyCapacity = 256 * 1024;
    private const int ReadChunkBytes = 81920;
    private static readonly JsonWriterOptions IndentedJson = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions LenientJson = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
    private readonly Func<ProxyConfiguration> _applicationProxy;
    private readonly TimeProvider _time;
    private readonly ApiSenderOptions _options;
    private readonly ILogger<ApiSender> _logger;
    private readonly Func<ApiHandlerKey, CookieContainer, HttpMessageHandler> _handlerFactory;
    private readonly Dictionary<ApiHandlerKey, PooledClient> _clients = [];
    private readonly Lock _gate = new();
    private bool _disposed;

    /// <param name="applicationProxy">The proxy in Settings, read at each send so a change there applies to the next request.</param>
    /// <param name="time">The clock OAuth 2.0 tokens expire and request timings are measured by.</param>
    /// <param name="options">Optional limits and handler pool settings.</param>
    /// <param name="logger">Optional logger for recoverable decode and pretty-print diagnostics.</param>
    /// <param name="handlerFactory">Optional factory creating the underlying handler for each distinct connection profile.</param>
    public ApiSender(
        Func<ProxyConfiguration> applicationProxy,
        TimeProvider? time = null,
        IOptions<ApiSenderOptions>? options = null,
        ILogger<ApiSender>? logger = null,
        Func<ApiHandlerKey, CookieContainer, HttpMessageHandler>? handlerFactory = null)
    {
        _applicationProxy = applicationProxy;
        _time = time ?? TimeProvider.System;
        _options = options?.Value ?? new ApiSenderOptions();
        _logger = logger ?? NullLogger<ApiSender>.Instance;
        _handlerFactory = handlerFactory ?? CreateDefaultHandler;
    }

    public CookieContainer Cookies { get; private set; } = new();

    public void ClearCookies()
    {
        List<HttpClient>? toDispose;
        lock (_gate)
        {
            // Handlers hold the container they were given, so they go too; any in-flight send disposes its client on completion.
            toDispose = EvictAllLocked();
            Cookies = new();
        }
        DisposeClients(toDispose);
    }

    public EffectiveProxy ProxyFor(ApiRequest request, ApiCollection? collection) => ProxyResolution.Resolve(_applicationProxy(), collection?.Proxy, request.Proxy);

    public Task<ApiResponse> SendAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, CancellationToken cancellationToken) =>
        SendAsync(request, collection, environment, null, cancellationToken);

    /// <summary>
    /// As <see cref="SendAsync(ApiRequest, ApiCollection?, ApiEnvironment?, CancellationToken)"/>, except that a
    /// <c>text/event-stream</c> response is handed to <paramref name="onEventStream"/> as soon as its headers arrive, to be
    /// read as it comes, instead of being read to its end. The request's timeout then covers only the wait for the headers.
    /// The response returned has the headers and an empty body.
    /// </summary>
    public async Task<ApiResponse> SendAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, Func<ApiResponse, Stream, CancellationToken, Task>? onEventStream, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (request.BodyMode == BodyMode.Grpc) return await SendGrpcAsResponseAsync(request, collection, environment, cancellationToken).ConfigureAwait(false);
        var variables = new VariableResolver(collection?.Variables, environment?.Variables);
        var proxy = ProxyFor(request, collection);
        if (proxy.Configuration.Validate() is { } proxyError) throw new ApiRequestException(proxyError + " (" + proxy.Source + ")");
        // A request that signs in with OAuth 2.0 gets its token first; the new token stays in the request's or collection's sign-in for the caller to save.
        await OAuthClient.EnsureTokenAsync(this, request, collection, environment, _time, cancellationToken).ConfigureAwait(false);
        using var prepared = ApiRequestBuilder.Build(request, collection, variables);
        var lease = AcquireClient(new ApiHandlerKey(proxy.Configuration, request.Settings.VerifyCertificates, request.Settings.FollowRedirects, request.Settings.UseCookies));
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (request.Settings.TimeoutSeconds > 0) timeout.CancelAfter(TimeSpan.FromSeconds(request.Settings.TimeoutSeconds));
            var startedAt = _time.GetTimestamp();
            HttpResponseMessage response;
            try
            {
                response = await lease.Client.SendAsync(prepared.Message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ApiRequestException($"No response within {request.Settings.TimeoutSeconds} seconds. Raise the timeout under Settings, or check the address and proxy ({proxy.Describe()}).");
            }
            catch (HttpRequestException exception)
            {
                throw new ApiRequestException(Explain(exception, prepared.Address, proxy), exception);
            }
            using (response)
            {
                var headersAt = ElapsedMillisecondsSince(startedAt);
                var contentType = response.Content.Headers.ContentType;
                var mediaType = contentType?.MediaType;
                var finalAddress = response.RequestMessage?.RequestUri ?? prepared.Address;
                if (onEventStream is not null && Streams.SseReader.IsEventStream(mediaType))
                {
                    // A stream lasts as long as the server keeps it open: the timeout was for the headers, and Stop ends it.
                    timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                    await using (var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                        await onEventStream(Describe([], false, "", "", false, prepared.Warnings.ToList(), ElapsedMillisecondsSince(startedAt)), stream, cancellationToken).ConfigureAwait(false);
                    var streamElapsed = ElapsedMillisecondsSince(startedAt);
                    return Describe([], false, "", "", false, prepared.Warnings.ToList(), streamElapsed);
                }
                var (body, truncated) = await ReadBodyAsync(response.Content, timeout.Token).ConfigureAwait(false);
                var elapsed = ElapsedMillisecondsSince(startedAt);
                var text = Decode(body, contentType, _logger);
                var (pretty, isJson) = IsUtf8(contentType)
                    ? PrettifyUtf8(StripUtf8Preamble(body), text, mediaType, _options.MaxPrettyBytes, _logger)
                    : Prettify(text, mediaType, body.Length, _options.MaxPrettyBytes, _logger);
                var warnings = prepared.Warnings.ToList();
                if (truncated) warnings.Add($"Only the first {_options.MaxBodyBytes / (1024 * 1024)} MB of the body were kept.");
                return Describe(body, truncated, text, pretty, isJson, warnings, elapsed);

                ApiResponse Describe(byte[] body, bool truncated, string text, string pretty, bool isJson, List<string> warnings, long elapsedMilliseconds) => new()
                {
                    StatusCode = (int)response.StatusCode,
                    ReasonPhrase = response.ReasonPhrase ?? response.StatusCode.ToString(),
                    HttpVersion = "HTTP/" + response.Version,
                    Headers = ReadHeaders(response),
                    Cookies = request.Settings.UseCookies ? ReadCookies(lease.Cookies, finalAddress) : [],
                    Body = body,
                    Truncated = truncated,
                    ElapsedMilliseconds = elapsedMilliseconds,
                    HeadersMilliseconds = headersAt,
                    MediaType = mediaType,
                    Text = text,
                    Pretty = pretty,
                    IsJson = isJson,
                    Address = finalAddress,
                    Proxy = proxy.Describe(),
                    Warnings = warnings,
                };
            }
        }
        finally
        {
            ReleaseClient(lease);
        }
    }

    /// <summary>
    /// Opens a WebSocket connection for a request whose address starts with ws:// or wss://: its headers, sign-in
    /// (an OAuth 2.0 token is fetched first, as for a send), proxy, certificate setting and this sender's cookies apply.
    /// </summary>
    public async Task<Streams.WebSocketSession> ConnectWebSocketAsync(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, Action<Streams.WebSocketMessage> report, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var proxy = ProxyFor(request, collection);
        if (proxy.Configuration.Validate() is { } proxyError) throw new ApiRequestException(proxyError + " (" + proxy.Source + ")");
        await OAuthClient.EnsureTokenAsync(this, request, collection, environment, _time, cancellationToken).ConfigureAwait(false);
        var target = Streams.WebSocketSession.Prepare(request, collection, new VariableResolver(collection?.Variables, environment?.Variables));
        return await Streams.WebSocketSession.ConnectAsync(target, request.Settings, proxy.Configuration, Cookies, report, cancellationToken, _time).ConfigureAwait(false);
    }

    private long ElapsedMillisecondsSince(long startTimestamp) =>
        (long)_time.GetElapsedTime(startTimestamp).TotalMilliseconds;

    private static List<KeyValue> ReadHeaders(HttpResponseMessage response)
    {
        var headers = new List<KeyValue>();
        foreach (var header in response.Headers)
        {
            foreach (var value in header.Value)
            {
                headers.Add(new KeyValue(header.Key, value));
            }
        }
        foreach (var header in response.Content.Headers)
        {
            foreach (var value in header.Value)
            {
                headers.Add(new KeyValue(header.Key, value));
            }
        }
        return headers;
    }

    private static List<KeyValue> ReadCookies(CookieContainer container, Uri address)
    {
        var cookies = container.GetCookies(address);
        var list = new List<KeyValue>(cookies.Count);
        foreach (Cookie cookie in cookies)
        {
            var expires = cookie.Expires == DateTime.MinValue
                ? ""
                : " · expires " + cookie.Expires.ToString("g", CultureInfo.CurrentCulture);
            list.Add(new KeyValue(cookie.Name, cookie.Value)
            {
                Description = $"{cookie.Domain}{cookie.Path}{expires}",
            });
        }
        return list;
    }

    private PooledClient AcquireClient(HandlerKey key) =>
        AcquireClient(new ApiHandlerKey(key.Proxy, key.VerifyCertificates, key.FollowRedirects, key.UseCookies));

    private PooledClient AcquireClient(ApiHandlerKey key)
    {
        HttpClient? toDispose = null;
        PooledClient entry;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var now = _time.GetTimestamp();
            if (_clients.TryGetValue(key, out var existing))
            {
                existing.Active++;
                existing.LastUsedTicks = now;
                return existing;
            }
            if (_clients.Count >= Math.Max(1, _options.MaxHandlers))
            {
                toDispose = EvictLeastRecentlyUsedLocked();
            }
            var cookies = Cookies;
            var handler = _handlerFactory(key, cookies);
            var created = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
            entry = new PooledClient(created, cookies) { Active = 1, LastUsedTicks = now };
            _clients[key] = entry;
        }
        toDispose?.Dispose();
        return entry;
    }

    private HttpMessageHandler CreateDefaultHandler(ApiHandlerKey key, CookieContainer cookies) =>
        ApiHttpHandler.Create(
            key.Proxy,
            key.VerifyCertificates,
            key.UseCookies,
            cookies,
            allowAutoRedirect: key.FollowRedirects,
            maxAutomaticRedirections: ApiHttpHandler.DefaultMaxAutomaticRedirections,
            automaticDecompression: DecompressionMethods.All,
            connectTimeout: _options.ConnectTimeout,
            pooledConnectionLifetime: _options.PooledConnectionLifetime);

    private void ReleaseClient(PooledClient entry)
    {
        HttpClient? toDispose = null;
        lock (_gate)
        {
            entry.Active--;
            entry.LastUsedTicks = _time.GetTimestamp();
            if (entry.Evicted && entry.Active == 0) toDispose = entry.Client;
        }
        toDispose?.Dispose();
    }

    private HttpClient? EvictLeastRecentlyUsedLocked()
    {
        ApiHandlerKey? idleKey = null;
        PooledClient? idleEntry = null;
        ApiHandlerKey? oldestKey = null;
        PooledClient? oldestEntry = null;
        foreach (var (candidateKey, candidate) in _clients)
        {
            if (oldestEntry is null || candidate.LastUsedTicks < oldestEntry.LastUsedTicks)
            {
                oldestKey = candidateKey;
                oldestEntry = candidate;
            }
            if (candidate.Active == 0 && (idleEntry is null || candidate.LastUsedTicks < idleEntry.LastUsedTicks))
            {
                idleKey = candidateKey;
                idleEntry = candidate;
            }
        }
        var victimKey = idleKey ?? oldestKey;
        var victim = idleEntry ?? oldestEntry;
        if (victimKey is null || victim is null) return null;
        victim.Evicted = true;
        _clients.Remove(victimKey);
        return victim.Active == 0 ? victim.Client : null;
    }

    private List<HttpClient>? EvictAllLocked()
    {
        if (_clients.Count == 0) return null;
        List<HttpClient>? toDispose = null;
        foreach (var entry in _clients.Values)
        {
            entry.Evicted = true;
            if (entry.Active == 0) (toDispose ??= []).Add(entry.Client);
        }
        _clients.Clear();
        return toDispose;
    }

    private static void DisposeClients(List<HttpClient>? clients)
    {
        if (clients is null) return;
        foreach (var client in clients) client.Dispose();
    }

    private async Task<(byte[] Body, bool Truncated)> ReadBodyAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        // Cap the initial capacity hint because Content-Length may be untrusted or differ after decompression.
        var maxBodyBytes = _options.MaxBodyBytes;
        var capacity = content.Headers.ContentLength is { } len && len > 0
            ? (int)Math.Min(Math.Min(len, maxBodyBytes), MaxInitialBodyCapacity)
            : 0;
        using var buffer = capacity > 0 ? new MemoryStream(capacity) : new MemoryStream();
        var chunk = ArrayPool<byte>.Shared.Rent(ReadChunkBytes);
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
                if (read == 0) return (ExtractBytes(buffer), false);
                var room = maxBodyBytes - (int)buffer.Length;
                buffer.Write(chunk, 0, Math.Min(read, room));
                if (read > room) return (ExtractBytes(buffer), true);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    // Skips the final copy only when the exact byte length equals the backing array length.
    private static byte[] ExtractBytes(MemoryStream buffer) =>
        buffer.Length == 0
            ? []
            : buffer.TryGetBuffer(out var seg) && seg.Offset == 0 && seg.Count == seg.Array!.Length
                ? seg.Array
                : buffer.ToArray();

    internal static string Decode(byte[] body, MediaTypeHeaderValue? contentType, ILogger? logger = null)
    {
        if (body.Length == 0) return "";
        var encoding = Encoding.UTF8;
        if (contentType?.CharSet is { Length: > 0 } charset)
        {
            try
            {
                encoding = Encoding.GetEncoding(charset.Trim('"'));
            }
            catch (ArgumentException exception)
            {
                if (logger?.IsEnabled(LogLevel.Debug) == true)
                {
                    logger.LogDebug(exception, "Unknown response charset '{Charset}'; falling back to UTF-8.", charset);
                }
            }
        }
        var span = body.AsSpan();
        var preamble = encoding.Preamble;
        if (preamble.Length > 0 && span.StartsWith(preamble))
        {
            span = span[preamble.Length..];
        }
        return encoding.GetString(span);
    }

    private static bool IsUtf8(MediaTypeHeaderValue? contentType)
    {
        if (contentType?.CharSet is not { Length: > 0 } charset) return true;
        var trimmed = charset.Trim('"');
        return trimmed.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("utf8", StringComparison.OrdinalIgnoreCase);
    }

    private static ReadOnlyMemory<byte> StripUtf8Preamble(byte[] body)
    {
        var preamble = Encoding.UTF8.Preamble;
        return body.AsSpan().StartsWith(preamble) ? body.AsMemory(preamble.Length) : body;
    }

    private static ReadOnlySpan<byte> TrimStartAsciiWhitespace(ReadOnlySpan<byte> bytes)
    {
        var index = 0;
        while (index < bytes.Length && bytes[index] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            index++;
        }
        return bytes[index..];
    }

    private static (string Pretty, bool IsJson) PrettifyUtf8(ReadOnlyMemory<byte> utf8, string text, string? mediaType, int maxPrettyBytes, ILogger logger)
    {
        var trimmed = TrimStartAsciiWhitespace(utf8.Span);
        var looksJson = mediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true
            || (trimmed.Length > 0 && trimmed[0] is (byte)'{' or (byte)'[');
        if (utf8.Length > maxPrettyBytes) return (text, looksJson);
        if (looksJson)
        {
            try
            {
                using var document = JsonDocument.Parse(utf8, LenientJson);
                var output = new ArrayBufferWriter<byte>(Math.Max(256, utf8.Length + (utf8.Length / 4)));
                using (var writer = new Utf8JsonWriter(output, IndentedJson))
                {
                    document.WriteTo(writer);
                }
                return (Encoding.UTF8.GetString(output.WrittenSpan), true);
            }
            catch (JsonException)
            {
                return (text, false);
            }
        }
        if (mediaType?.Contains("xml", StringComparison.OrdinalIgnoreCase) == true
            || text.TrimStart().StartsWith("<?xml", StringComparison.Ordinal))
        {
            return PrettifyXml(text, logger);
        }
        return (text, false);
    }

    internal static (string Pretty, bool IsJson) Prettify(string text, string? mediaType, int length) =>
        Prettify(text, mediaType, length, DefaultMaxPrettyBytes, NullLogger.Instance);

    private static (string Pretty, bool IsJson) Prettify(string text, string? mediaType, int length, int maxPrettyBytes, ILogger logger)
    {
        var trimmed = text.TrimStart();
        var looksJson = mediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true
            || trimmed.StartsWith('{')
            || trimmed.StartsWith('[');
        if (length > maxPrettyBytes) return (text, looksJson);
        if (looksJson)
        {
            try
            {
                using var document = JsonDocument.Parse(text, LenientJson);
                var output = new ArrayBufferWriter<byte>(Math.Max(256, text.Length));
                using (var writer = new Utf8JsonWriter(output, IndentedJson))
                {
                    document.WriteTo(writer);
                }
                return (Encoding.UTF8.GetString(output.WrittenSpan), true);
            }
            catch (JsonException)
            {
                return (text, false);
            }
        }
        if (mediaType?.Contains("xml", StringComparison.OrdinalIgnoreCase) == true
            || trimmed.StartsWith("<?xml", StringComparison.Ordinal))
        {
            return PrettifyXml(text, logger);
        }
        return (text, false);
    }

    private static (string Pretty, bool IsJson) PrettifyXml(string text, ILogger logger)
    {
        try
        {
            return (XDocument.Parse(text).ToString(), false);
        }
        catch (XmlException exception)
        {
            logger.LogDebug(exception, "Response body looked like XML but could not be parsed for pretty-printing.");
            return (text, false);
        }
    }

    private static string Explain(HttpRequestException exception, Uri address, EffectiveProxy proxy)
    {
        var inner = exception.InnerException;
        if (inner is AuthenticationException || exception.HttpRequestError == HttpRequestError.SecureConnectionError)
            return $"The secure connection to {address.Host} failed: {inner?.Message ?? exception.Message} If this is a development server whose certificate you trust, turn off certificate verification under Settings.";
        if (exception.HttpRequestError == HttpRequestError.ProxyTunnelError)
            return $"The proxy refused to connect to {address.Host}: {exception.Message} ({proxy.Describe()})";
        if (exception.HttpRequestError == HttpRequestError.NameResolutionError)
            return $"{address.Host} could not be found. Check the address{(proxy.Configuration.Mode == ProxyMode.None ? "" : " and the proxy (" + proxy.Describe() + ")")}.";
        if (exception.HttpRequestError == HttpRequestError.ConnectionError)
            return $"Could not connect to {(proxy.Configuration.Mode == ProxyMode.Manual ? "the proxy or " : "")}{address.Authority}: {inner?.Message ?? exception.Message} ({proxy.Describe()})";
        return exception.Message + (inner is null ? "" : " " + inner.Message) + " (" + proxy.Describe() + ")";
    }

    public void Dispose()
    {
        List<HttpClient>? toDispose;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            toDispose = EvictAllLocked();
        }
        DisposeClients(toDispose);
    }

    private sealed record HandlerKey(ProxyConfiguration Proxy, bool VerifyCertificates, bool FollowRedirects, bool UseCookies);

    private sealed class PooledClient(HttpClient client, CookieContainer cookies)
    {
        public HttpClient Client { get; } = client;
        public CookieContainer Cookies { get; } = cookies;
        public int Active { get; set; }
        public long LastUsedTicks { get; set; }
        public bool Evicted { get; set; }
    }
}
