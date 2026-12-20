using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Streams;

public enum SignalREventKind
{
    /// <summary>A step of connecting, or a change of the connection, in words.</summary>
    Status,
    /// <summary>A message the client sent: an invocation, a stream's start or its cancelling.</summary>
    Sent,
    /// <summary>The hub called a method on the client.</summary>
    Invocation,
    StreamItem,
    /// <summary>An invocation completed, with or without a result.</summary>
    Result,
    /// <summary>An invocation failed: the hub's error.</summary>
    Error,
    /// <summary>A ping from the hub.</summary>
    Ping,
    /// <summary>A ping the client sent to keep the connection alive.</summary>
    PingSent,
    /// <summary>The hub's Close message.</summary>
    Close,
    /// <summary>A message that could not be read; the ones after it still are.</summary>
    Unreadable,
}

/// <summary>
/// Something that happened on a hub connection, as the log shows it. <see cref="Text"/> is a sentence for a status, the
/// JSON sent, an invocation's arguments, a stream item or a result (indented), or an error.
/// </summary>
public sealed record SignalREvent(SignalREventKind Kind, string Text, DateTimeOffset At, string? InvocationId = null, string? Target = null);

/// <summary>How a hub connection is made and kept alive.</summary>
public sealed record SignalRConnectOptions
{
    /// <summary>Connect the WebSocket straight away, without <c>POST /negotiate</c>; the hub must allow that (ASP.NET Core does for WebSockets).</summary>
    public bool SkipNegotiation { get; init; }
    /// <summary>How often a ping is sent, so the hub knows the client is there.</summary>
    public TimeSpan KeepAliveInterval { get; init; } = TimeSpan.FromSeconds(15);
    /// <summary>How long the hub may stay silent, pings included, before the connection counts as lost.</summary>
    public TimeSpan ServerTimeout { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Redirects from the negotiation followed, as Azure SignalR Service sends one.</summary>
    public int MaxRedirects { get; init; } = 3;
    public int MaxMessageBytes { get; init; } = SignalRFramer.DefaultMaxMessageBytes;
}

/// <summary>How an invocation ended: its result, the hub's error, or cancelled or cut off by the client.</summary>
public sealed record SignalRCompletion(bool Succeeded, JsonElement? Result, string? Error, bool Cancelled = false);

/// <summary>
/// A hub method called by the client. Its completion comes when the hub answers; a stream keeps its newest
/// <see cref="MaxKeptItems"/> items until then and counts them all, so an endless stream stays within its memory.
/// </summary>
public sealed class SignalRInvocation
{
    /// <summary>The stream items kept; older ones are let go, as the log lets go of its oldest entries.</summary>
    public const int MaxKeptItems = 1000;
    private readonly TaskCompletionSource<SignalRCompletion> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Queue<JsonElement> _items = new();
    private long _itemCount;

    internal SignalRInvocation(string? id, string target, SignalRInvokeMode mode)
    {
        Id = id;
        Target = target;
        Mode = mode;
    }

    /// <summary>The invocation id, the short number the log ties the answer to it by; null when the client did not wait.</summary>
    public string? Id { get; }
    public string Target { get; }
    public SignalRInvokeMode Mode { get; }
    public Task<SignalRCompletion> Completion => _completion.Task;
    public bool IsRunning => !_completion.Task.IsCompleted;

    /// <summary>The newest stream items, oldest first, at most <see cref="MaxKeptItems"/>.</summary>
    public IReadOnlyList<JsonElement> Items
    {
        get
        {
            lock (_items) return [.. _items];
        }
    }

    /// <summary>Stream items received in all, those let go included.</summary>
    public long ItemCount
    {
        get
        {
            lock (_items) return _itemCount;
        }
    }

    internal void Add(JsonElement item)
    {
        lock (_items)
        {
            _itemCount++;
            if (_items.Count == MaxKeptItems) _items.Dequeue();
            _items.Enqueue(item);
        }
    }

    internal bool Complete(SignalRCompletion completion) => _completion.TrySetResult(completion);
}

/// <summary>
/// A connection to a SignalR hub with the JSON hub protocol over WebSockets, made from a request: negotiation with its
/// headers and sign-in (following up to three redirects), the WebSocket with the proxy, certificate and cookie settings
/// of an HTTP request, and the handshake. Then it pings the hub, notices a silent one, and reports every message,
/// on a background thread.
/// </summary>
public sealed class SignalRSession : IAsyncDisposable
{
    private static readonly HashSet<string> HandshakeHeaders = new(StringComparer.OrdinalIgnoreCase)
    { "Host", "Connection", "Upgrade", "Sec-WebSocket-Key", "Sec-WebSocket-Version", "Sec-WebSocket-Extensions", "Sec-WebSocket-Protocol", "Content-Length", "Transfer-Encoding", "Content-Type" };

    private readonly ClientWebSocket _socket;
    private readonly HttpMessageInvoker _invoker;
    private readonly Action<SignalREvent> _report;
    private readonly TimeProvider _time;
    private readonly SignalRConnectOptions _options;
    private readonly SignalRFramer _framer;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly ConcurrentDictionary<string, SignalRInvocation> _pending = new(StringComparer.Ordinal);
    private readonly List<byte[]> _early;
    private Task _loops = Task.CompletedTask;
    private long _lastReceived;
    private int _nextId;
    private string? _ending;
    private volatile bool _closing;
    private int _disposed;

    private SignalRSession(
        ClientWebSocket socket,
        HttpMessageInvoker invoker,
        string address,
        SignalRConnectOptions options,
        SignalRFramer framer,
        List<byte[]> early,
        Action<SignalREvent> report,
        TimeProvider time)
    {
        _socket = socket;
        _invoker = invoker;
        Address = address;
        _options = options;
        _framer = framer;
        _early = early;
        _report = report;
        _time = time;
        _lastReceived = time.GetTimestamp();
    }

    /// <summary>The WebSocket address, the access token left out.</summary>
    public string Address { get; }
    public bool IsOpen => _socket.State == WebSocketState.Open && _ending is null;
    /// <summary>Finishes when the connection is over, however it ended.</summary>
    public Task Completion { get; private set; } = Task.CompletedTask;
    /// <summary>How the connection ended, once <see cref="Completion"/> has finished.</summary>
    public string Ending => _ending ?? "Disconnected";
    /// <summary>Whether an access token went in the address as <c>access_token</c>.</summary>
    public bool SentAccessToken { get; private init; }

    /// <summary>
    /// Negotiates (unless told not to), connects and shakes hands, reporting each step. Throws <see cref="ApiRequestException"/>
    /// with a sentence that says what went wrong: the hub refused, offers no WebSockets, or could not be reached.
    /// </summary>
    public static async Task<SignalRSession> ConnectAsync(
        ApiSender sender,
        ApiRequest request,
        ApiCollection? collection,
        ApiEnvironment? environment,
        SignalRConnectOptions options,
        Action<SignalREvent> report,
        CancellationToken cancellationToken,
        TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        void Say(string text) => Report(report, time, SignalREventKind.Status, text);
        var proxy = sender.ProxyFor(request, collection);
        if (proxy.Configuration.Validate() is { } proxyError) throw new ApiRequestException(proxyError + " (" + proxy.Source + ")");
        // A token renewed here stays in the request's or collection's sign-in for the caller to keep, as for a send.
        await OAuthClient.EnsureTokenAsync(sender, request, collection, environment, time, cancellationToken).ConfigureAwait(false);
        var variables = new VariableResolver(collection?.Variables, environment?.Variables, time);
        var hubText = HttpForm(variables.Resolve(request.Url).Trim());
        var plain = ApiJson.Clone(request);
        plain.Url = hubText;
        plain.Method = "GET";
        plain.BodyMode = BodyMode.None;
        plain.Body = "";
        Uri hub;
        List<KeyValuePair<string, string>> headers;
        using (var prepared = ApiRequestBuilder.Build(plain, collection, variables))
        {
            hub = prepared.Address;
            headers = HeadersOf(prepared.Message);
        }
        var accessToken = BearerOf(headers);
        string? id = null;
        if (options.SkipNegotiation) Say("Skipping negotiation: connecting the WebSocket directly.");
        else
        {
            var negotiate = ApiJson.Clone(request);
            negotiate.Url = SignalRNegotiation.NegotiateAddress(hubText);
            for (var redirects = 0; ; redirects++)
            {
                negotiate.Method = "POST";
                negotiate.BodyMode = BodyMode.None;
                negotiate.Body = "";
                negotiate.Query = [.. negotiate.Query, new KeyValue("negotiateVersion", "1")];
                Say("Negotiating with " + SignalRNegotiation.Masked(ApiRequestBuilder.ResolveAddress(negotiate, collection, variables)) + "…");
                var response = await sender.SendAsync(negotiate, collection, environment, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccess)
                {
                    var body = response.Text.Trim().ReplaceLineEndings(" ");
                    throw new ApiRequestException(response.StatusCode == 404
                        ? $"No hub answers at {Plain(hubText)}: its negotiate request returned 404 Not Found. Check the hub's path."
                        : $"The hub refused the negotiation: {response.StatusCode} {response.ReasonPhrase}{(body.Length > 0 ? ". " + (body.Length > 300 ? body[..300] + "…" : body) : "")}");
                }
                var negotiation = SignalRNegotiation.Parse(response.Text);
                if (negotiation.Error is { Length: > 0 } error) throw new ApiRequestException("The hub refused the negotiation: " + error);
                if (negotiation.IsRedirect)
                {
                    if (redirects >= options.MaxRedirects) throw new ApiRequestException($"The negotiation was redirected more than {options.MaxRedirects} times. Check the hub's address.");
                    if (!Uri.TryCreate(negotiation.RedirectUrl, UriKind.Absolute, out var target) || target.Scheme is not ("http" or "https"))
                        throw new ApiRequestException($"The hub redirected the negotiation to '{negotiation.RedirectUrl}', which is not an http or https address.");
                    Say("Redirected to " + Plain(target.GetLeftPart(UriPartial.Path)) + (negotiation.AccessToken is { Length: > 0 } ? " with an access token" : "") + ".");
                    // The new endpoint is asked with its own address and the token it came with, as SignalR clients do.
                    hub = target;
                    hubText = target.ToString();
                    if (negotiation.AccessToken is { Length: > 0 } redirectToken)
                    {
                        accessToken = redirectToken;
                        headers.RemoveAll(header => header.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase));
                        headers.Add(new("Authorization", "Bearer " + redirectToken));
                    }
                    negotiate = ApiJson.Clone(request);
                    negotiate.Url = SignalRNegotiation.NegotiateAddress(hubText);
                    negotiate.Query = [];
                    negotiate.PathParameters = [];
                    negotiate.Headers = [.. request.Headers.Where(row => !row.Key.Trim().Equals("Authorization", StringComparison.OrdinalIgnoreCase))];
                    negotiate.Auth = accessToken is null ? new ApiAuth { Kind = AuthKind.None } : new ApiAuth { Kind = AuthKind.Bearer, Token = accessToken };
                    continue;
                }
                if (!negotiation.OffersWebSockets)
                    throw new ApiRequestException($"The hub does not offer WebSockets, which this client connects with. It offers {negotiation.DescribeTransports()}.");
                id = negotiation.Id;
                Say("Negotiated" + (id is { Length: > 0 } ? " a connection" : "") + "; the hub offers " + negotiation.DescribeTransports() + ".");
                break;
            }
        }
        var address = SignalRNegotiation.WebSocketAddress(hub, id, accessToken);
        var shown = SignalRNegotiation.Masked(address);
        Say("Connecting to " + shown + (accessToken is null ? "…" : "… The access token goes in the address as access_token, which is how SignalR sends it over WebSockets."));
        var settings = request.Settings;
        var (socket, invoker) = await OpenAsync(address, shown, headers, settings, proxy.Configuration, sender.Cookies, cancellationToken).ConfigureAwait(false);
        var framer = new SignalRFramer(options.MaxMessageBytes);
        List<byte[]> early;
        try
        {
            early = await HandshakeAsync(socket, framer, settings, report, time, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            socket.Abort();
            socket.Dispose();
            invoker.Dispose();
            throw;
        }
        var session = new SignalRSession(socket, invoker, shown, options, framer, early, report, time) { SentAccessToken = accessToken is not null };
        session.Start();
        return session;
    }

    private void Start()
    {
        Interlocked.Exchange(ref _lastReceived, _time.GetTimestamp());
        Completion = ReceiveAsync();
        _loops = Task.WhenAll(PingAsync(_lifetime.Token), WatchAsync(_lifetime.Token));
    }

    private static string HttpForm(string address) =>
        address.StartsWith("wss://", StringComparison.OrdinalIgnoreCase) ? "https://" + address[6..]
        : address.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) ? "http://" + address[5..] : address;

    // The address for the log: a token in it is left out.
    private static string Plain(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) ? SignalRNegotiation.Masked(uri) : address;

    private static List<KeyValuePair<string, string>> HeadersOf(HttpRequestMessage message)
    {
        var headers = new List<KeyValuePair<string, string>>();
        foreach (var header in message.Headers)
        {
            if (HandshakeHeaders.Contains(header.Key)) continue;
            foreach (var value in header.Value) headers.Add(new(header.Key, value));
        }
        return headers;
    }

    private static string? BearerOf(List<KeyValuePair<string, string>> headers) =>
        headers.FirstOrDefault(header => header.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)).Value is { } value
        && value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && value[7..].Trim() is { Length: > 0 } token ? token : null;

    private static async Task<(ClientWebSocket Socket, HttpMessageInvoker Invoker)> OpenAsync(Uri address, string shown, List<KeyValuePair<string, string>> headers, RequestSettings settings,
        ProxyConfiguration proxy, CookieContainer cookies, CancellationToken cancellationToken)
    {
        var handler = ApiHttpHandler.Create(proxy, settings.VerifyCertificates, settings.UseCookies, cookies);
        var invoker = new HttpMessageInvoker(handler, disposeHandler: true);
        var socket = new ClientWebSocket();
        try
        {
            foreach (var (name, value) in headers) socket.Options.SetRequestHeader(name, value);
            // The hub protocol's pings keep the connection alive; the WebSocket's own are not needed.
            socket.Options.KeepAliveInterval = TimeSpan.Zero;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (settings.TimeoutSeconds > 0) timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
            try
            {
                await socket.ConnectAsync(address, invoker, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ApiRequestException($"The hub did not accept the connection within {settings.TimeoutSeconds} seconds. Raise the timeout under Settings, or check the address and proxy ({proxy.Describe()}).");
            }
            catch (WebSocketException exception)
            {
                throw new ApiRequestException($"Could not connect to {shown}: {exception.Message}{(exception.InnerException is { } inner ? " " + inner.Message : "")} ({proxy.Describe()})", exception);
            }
            catch (HttpRequestException exception)
            {
                throw new ApiRequestException($"Could not connect to {shown}: {exception.Message} ({proxy.Describe()})", exception);
            }
            return (socket, invoker);
        }
        catch
        {
            socket.Dispose();
            invoker.Dispose();
            throw;
        }
    }

    // Sends the handshake and reads the hub's reply; messages that came in the same frames after it are returned, to be handled first.
    private static async Task<List<byte[]>> HandshakeAsync(ClientWebSocket socket, SignalRFramer framer, RequestSettings settings, Action<SignalREvent> report, TimeProvider time, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (settings.TimeoutSeconds > 0) timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        try
        {
            await socket.SendAsync(SignalRProtocol.Handshake(), WebSocketMessageType.Text, endOfMessage: true, timeout.Token).ConfigureAwait(false);
            Report(report, time, SignalREventKind.Status, $"Connected. Handshake sent: the JSON protocol, version {SignalRProtocol.ProtocolVersion}.");
            var buffer = new byte[16 * 1024];
            while (true)
            {
                var result = await socket.ReceiveAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                    throw new ApiRequestException("The hub closed the connection during the handshake" + (socket.CloseStatusDescription is { Length: > 0 } reason ? ": " + reason : ".") + " Check that the address is a SignalR hub.");
                var messages = framer.Push(buffer.AsSpan(0, result.Count));
                if (messages.Count == 0) continue;
                if (SignalRProtocol.ReadHandshakeReply(messages[0]) is { } error) throw new ApiRequestException("The hub refused the handshake: " + error);
                Report(report, time, SignalREventKind.Status, "Handshake accepted. Listening to the hub.");
                return messages.Skip(1).ToList();
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ApiRequestException($"The hub did not answer the handshake within {settings.TimeoutSeconds} seconds. Check that the address is a SignalR hub.");
        }
        catch (WebSocketException exception)
        {
            throw new ApiRequestException("The connection was lost during the handshake: " + exception.Message, exception);
        }
    }

    // ------------------------------------------------------------------ calling the hub

    /// <summary>
    /// Calls a hub method with arguments (a JSON array). Waiting for the result and streaming give the invocation an id the
    /// hub's answer comes back with; sending without waiting does not, and its invocation is complete once sent.
    /// </summary>
    public async Task<SignalRInvocation> InvokeAsync(string target, JsonElement arguments, SignalRInvokeMode mode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(target)) throw new ApiRequestException("Name the hub method to invoke.");
        if (arguments.ValueKind != JsonValueKind.Array) throw new ApiRequestException("Arguments are a JSON array, such as [\"hello\", 3].");
        target = target.Trim();
        var id = mode == SignalRInvokeMode.SendWithoutWaiting ? null : Interlocked.Increment(ref _nextId).ToString(CultureInfo.InvariantCulture);
        var invocation = new SignalRInvocation(id, target, mode);
        var bytes = SignalRProtocol.Invocation(id, target, arguments, stream: mode == SignalRInvokeMode.Stream);
        if (id is not null) _pending[id] = invocation;
        try
        {
            await SendAsync(bytes, SignalREventKind.Sent, id, target, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (id is not null) _pending.TryRemove(id, out _);
            throw;
        }
        if (id is null) invocation.Complete(new SignalRCompletion(true, null, null));
        return invocation;
    }

    /// <summary>Asks the hub to stop a stream the client started. The stream ends here at once; the hub may still send what was on its way.</summary>
    public async Task<bool> CancelStreamAsync(string invocationId, CancellationToken cancellationToken)
    {
        if (!_pending.TryGetValue(invocationId, out var invocation) || invocation.Mode != SignalRInvokeMode.Stream) return false;
        await SendAsync(SignalRProtocol.CancelInvocation(invocationId), SignalREventKind.Sent, invocationId, invocation.Target, cancellationToken).ConfigureAwait(false);
        if (_pending.TryRemove(invocationId, out _) && invocation.Complete(new SignalRCompletion(false, null, null, Cancelled: true)))
            Report(SignalREventKind.Status, $"Cancelled the stream of {invocation.Target}.", invocationId, invocation.Target);
        return true;
    }

    // The message is logged before it goes, so the hub's answer can never show above it.
    private async Task SendAsync(byte[] framed, SignalREventKind kind, string? id, string? target, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) != 0 || _ending is not null) throw new ApiRequestException("The connection is closed. Connect again to invoke the hub.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _sending.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            if (!IsOpen) throw new ApiRequestException("The connection is closed. Connect again to invoke the hub.");
            Report(kind, kind == SignalREventKind.PingSent ? "" : SignalRProtocol.TextOf(framed), id, target);
            try
            {
                await _socket.SendAsync(framed, WebSocketMessageType.Text, endOfMessage: true, linked.Token).ConfigureAwait(false);
            }
            catch (WebSocketException exception)
            {
                throw new ApiRequestException("The message could not be sent: " + exception.Message, exception);
            }
        }
        finally
        {
            _sending.Release();
        }
    }

    // ------------------------------------------------------------------ receiving

    private async Task ReceiveAsync()
    {
        var token = _lifetime.Token;
        var buffer = new byte[64 * 1024];
        try
        {
            foreach (var message in _early)
                if (Handle(message))
                {
                    await CloseTransportAsync().ConfigureAwait(false);
                    return;
                }
            _early.Clear();
            while (_socket.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                var result = await _socket.ReceiveAsync(buffer.AsMemory(), token).ConfigureAwait(false);
                Interlocked.Exchange(ref _lastReceived, _time.GetTimestamp());
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    var reason = _socket.CloseStatusDescription is { Length: > 0 } description ? ": " + description : ".";
                    if (End(_closing ? "Disconnected" : $"The hub closed the connection ({(int?)_socket.CloseStatus ?? 1005}){reason}") is { } ending && !_closing)
                        Report(SignalREventKind.Status, ending);
                    if (_socket.State == WebSocketState.CloseReceived)
                        await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", token).ConfigureAwait(false);
                    return;
                }
                var dropped = _framer.Dropped;
                var closed = false;
                foreach (var message in _framer.Push(buffer.AsSpan(0, result.Count)))
                    if (Handle(message))
                    {
                        closed = true;
                        break;
                    }
                if (_framer.Dropped != dropped)
                    Report(SignalREventKind.Unreadable, $"A message longer than {_options.MaxMessageBytes / (1024 * 1024)} MB was let go.");
                // The hub's Close message ends the connection here and now, whether or not the hub then closes the socket.
                if (closed)
                {
                    await CloseTransportAsync().ConfigureAwait(false);
                    return;
                }
            }
        }
        // Cancelled or cut by Disconnect, or by the watch for a silent hub, which said so first.
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (WebSocketException exception)
        {
            if (!token.IsCancellationRequested && End("The connection was lost: " + exception.Message) is { } ending) Report(SignalREventKind.Status, ending);
        }
        finally
        {
            End("Disconnected");
            foreach (var id in _pending.Keys)
                if (_pending.TryRemove(id, out var invocation)) invocation.Complete(new SignalRCompletion(false, null, "The connection ended before the hub answered."));
            _lifetime.Cancel();
        }
    }

    // After the hub's Close message: the WebSocket is closed too, waiting briefly for the hub to agree. The caller's finally fails what still waits.
    private async Task CloseTransportAsync()
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    /// <summary>Handles one message; true when it was the hub's Close, after which nothing more is read.</summary>
    private bool Handle(byte[] bytes)
    {
        SignalRMessage message;
        try
        {
            message = SignalRProtocol.Parse(bytes);
        }
        catch (JsonException exception)
        {
            var text = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 4096)) + (bytes.Length > 4096 ? "…" : "");
            Report(SignalREventKind.Unreadable, "This message could not be read (" + exception.Message + "): " + text);
            return false;
        }
        switch (message.Type)
        {
            case SignalRMessageType.Invocation:
                Report(SignalREventKind.Invocation, SignalRProtocol.Format(message.Arguments), message.InvocationId, message.Target);
                // The hub waits for a result this client has no handler to give: it is told so instead of waiting for ever.
                if (message.InvocationId is { } waiting)
                    _ = SendAsync(SignalRProtocol.CompletionError(waiting, $"The API client has no handler for '{message.Target}'."), SignalREventKind.Sent, waiting, message.Target, CancellationToken.None)
                        .ContinueWith(static task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                break;
            case SignalRMessageType.StreamItem:
                var streaming = message.InvocationId is { } itemId && _pending.TryGetValue(itemId, out var found) ? found : null;
                if (streaming is not null && message.Item is { } item) streaming.Add(item);
                Report(SignalREventKind.StreamItem, SignalRProtocol.Format(message.Item), message.InvocationId, streaming?.Target);
                break;
            case SignalRMessageType.Completion:
                var invocation = message.InvocationId is { } id && _pending.TryRemove(id, out var pending) ? pending : null;
                if (message.Error is { } error)
                {
                    // Logged first, so whoever awaits the completion finds the answer already in the log.
                    Report(SignalREventKind.Error, error, message.InvocationId, invocation?.Target);
                    invocation?.Complete(new SignalRCompletion(false, null, error));
                }
                else
                {
                    Report(SignalREventKind.Result, message.HasResult ? SignalRProtocol.Format(message.Item)
                        : invocation?.Mode == SignalRInvokeMode.Stream ? "The stream completed." : "Completed without a result.", message.InvocationId, invocation?.Target);
                    invocation?.Complete(new SignalRCompletion(true, message.Item, null));
                }
                break;
            case SignalRMessageType.Ping:
                Report(SignalREventKind.Ping, "");
                break;
            case SignalRMessageType.Close:
                var reason = "The hub closed the connection" + (message.Error is { Length: > 0 } closeError ? ": " + closeError : ".") + (message.AllowReconnect ? " It allows reconnecting." : "");
                End(reason);
                Report(SignalREventKind.Close, reason);
                return true;
            default:
                Report(SignalREventKind.Unreadable, $"The hub sent a {message.Type} message, which only a client sends.", message.InvocationId, message.Target);
                break;
        }
        return false;
    }

    private async Task PingAsync(CancellationToken cancellationToken)
    {
        if (_options.KeepAliveInterval <= TimeSpan.Zero) return;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(_options.KeepAliveInterval, _time, cancellationToken).ConfigureAwait(false);
                await SendAsync(SignalRProtocol.Ping(), SignalREventKind.PingSent, null, null, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ApiRequestException or ObjectDisposedException or WebSocketException) { }
    }

    // A hub pings every 15 seconds by default: one that says nothing for the server timeout is gone, though the socket may not know yet.
    private async Task WatchAsync(CancellationToken cancellationToken)
    {
        if (_options.ServerTimeout <= TimeSpan.Zero) return;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var silent = _time.GetElapsedTime(Interlocked.Read(ref _lastReceived));
                var left = _options.ServerTimeout - silent;
                if (left <= TimeSpan.Zero)
                {
                    if (End($"The connection was lost: nothing came from the hub for {_options.ServerTimeout.TotalSeconds.ToString("0.#", CultureInfo.CurrentCulture)} seconds.") is { } ending)
                        Report(SignalREventKind.Status, ending);
                    _socket.Abort();
                    return;
                }
                await Task.Delay(left, _time, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    // The first ending sticks; later ones (the socket's own, after a Close message) do not replace it.
    private string? End(string ending) => Interlocked.CompareExchange(ref _ending, ending, null) is null ? ending : null;

    private void Report(SignalREventKind kind, string text, string? id = null, string? target = null) => Report(_report, _time, kind, text, id, target);

    private static void Report(Action<SignalREvent> report, TimeProvider time, SignalREventKind kind, string text, string? id = null, string? target = null)
    {
        try
        {
            report(new SignalREvent(kind, text, time.GetLocalNow(), id, target));
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException) { }
    }

    // ------------------------------------------------------------------ ending

    /// <summary>Closes the connection, waiting a few seconds for the hub to agree before cutting it.</summary>
    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        _closing = true;
        if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token).ConfigureAwait(false);
                await Completion.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        }
        await DisposeAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _closing = true;
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _socket.Abort();
        try
        {
            await Completion.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        try
        {
            await _loops.ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        _socket.Dispose();
        _invoker.Dispose();
        _lifetime.Dispose();
        _sending.Dispose();
    }
}
