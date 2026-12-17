using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Text;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Streams;

public enum WebSocketDirection { Sent, Received, Status }

/// <summary>A message sent or received, or a change of the connection, such as the server closing it.</summary>
public sealed record WebSocketMessage(WebSocketDirection Direction, string Text, bool IsBinary, long Size, DateTimeOffset At, bool Truncated = false);

/// <summary>What a WebSocket request connects to and with, worked out from the request's sections.</summary>
public sealed record WebSocketTarget(Uri Address, IReadOnlyList<KeyValuePair<string, string>> Headers, IReadOnlyList<string> SubProtocols, IReadOnlyList<string> Warnings);

/// <summary>
/// One WebSocket connection made from a request: its address with variables filled in, its headers and sign-in, the
/// subprotocols its Sec-WebSocket-Protocol header names, and the proxy and certificate settings of an HTTP request.
/// Messages and changes of state are reported as they happen, on a background thread.
/// </summary>
public sealed class WebSocketSession : IAsyncDisposable
{
    /// <summary>The largest message kept whole; a longer one is kept up to here and marked.</summary>
    public const int MaxMessageBytes = 4 * 1024 * 1024;
    private static readonly HashSet<string> HandshakeHeaders = new(StringComparer.OrdinalIgnoreCase)
    { "Host", "Connection", "Upgrade", "Sec-WebSocket-Key", "Sec-WebSocket-Version", "Sec-WebSocket-Extensions", "Sec-WebSocket-Protocol", "Content-Length", "Transfer-Encoding" };
    private readonly ClientWebSocket _socket;
    private readonly HttpMessageInvoker _invoker;
    private readonly Action<WebSocketMessage> _report;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private int _disposed;

    private WebSocketSession(ClientWebSocket socket, HttpMessageInvoker invoker, Uri address, Action<WebSocketMessage> report, TimeProvider time)
    {
        _socket = socket; _invoker = invoker; Address = address; _report = report; _time = time;
    }

    public Uri Address { get; }
    public string? SubProtocol => _socket.SubProtocol;
    public WebSocketState State => _socket.State;
    public bool IsOpen => _socket.State == WebSocketState.Open;
    /// <summary>Finishes when the connection is over, however it ended.</summary>
    public Task Completion { get; private set; } = Task.CompletedTask;
    /// <summary>How the connection ended, once <see cref="Completion"/> has finished: "Disconnected", closed by the server, or lost.</summary>
    public string Ending { get; private set; } = "Disconnected";

    /// <summary>Whether an address, as typed or with its variables filled in, is a WebSocket one.</summary>
    public static bool IsWebSocketAddress(string? text)
    {
        var trimmed = text?.TrimStart() ?? "";
        return trimmed.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("wss://", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The address, headers and subprotocols a request connects with. Throws <see cref="ApiRequestException"/> when it cannot.</summary>
    public static WebSocketTarget Prepare(ApiRequest request, ApiCollection? collection, VariableResolver variables)
    {
        var typed = variables.Resolve(request.Url).Trim();
        bool secure;
        if (typed.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)) secure = true;
        else if (typed.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)) secure = false;
        else throw new ApiRequestException("A WebSocket address starts with ws:// or wss://.");
        // The address, query, path parameters and sign-in are worked out as for the HTTP request the handshake is.
        var handshake = ApiJson.Clone(request);
        handshake.Url = (secure ? "https://" : "http://") + typed[(secure ? 6 : 5)..];
        handshake.BodyMode = BodyMode.None;
        using var prepared = ApiRequestBuilder.Build(handshake, collection, variables);
        var builder = new UriBuilder(prepared.Address) { Scheme = secure ? "wss" : "ws" };
        if (prepared.Address.IsDefaultPort) builder.Port = -1;
        var headers = new List<KeyValuePair<string, string>>();
        var subProtocols = new List<string>();
        foreach (var header in prepared.Message.Headers)
        {
            if (header.Key.Equals("Sec-WebSocket-Protocol", StringComparison.OrdinalIgnoreCase))
            {
                subProtocols.AddRange(header.Value.SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Where(value => !subProtocols.Contains(value)));
                continue;
            }
            if (HandshakeHeaders.Contains(header.Key)) continue;
            foreach (var value in header.Value) headers.Add(new(header.Key, value));
        }
        var warnings = prepared.Warnings.ToList();
        if (request.BodyMode != BodyMode.None) warnings.Add("A WebSocket request sends no body: write messages below once connected.");
        return new WebSocketTarget(builder.Uri, headers, subProtocols, warnings);
    }

    /// <summary>Connects, then reports every message until the connection ends. The request's timeout covers the handshake.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5359", Justification = "Only for a request whose sender turned certificate verification off, which is on by default, to reach a development server with a self-signed certificate.")]
    public static async Task<WebSocketSession> ConnectAsync(WebSocketTarget target, RequestSettings settings, ProxyConfiguration proxy, CookieContainer? cookies, Action<WebSocketMessage> report,
        CancellationToken cancellationToken, TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        var handler = new SocketsHttpHandler { Proxy = proxy.CreateProxy(), UseProxy = true, UseCookies = cookies is not null && settings.UseCookies, ConnectTimeout = TimeSpan.FromSeconds(30) };
        if (cookies is not null && settings.UseCookies) handler.CookieContainer = cookies;
        if (!settings.VerifyCertificates) handler.SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = static (_, _, _, _) => true };
        var invoker = new HttpMessageInvoker(handler, disposeHandler: true);
        var socket = new ClientWebSocket();
        try
        {
            foreach (var (name, value) in target.Headers) socket.Options.SetRequestHeader(name, value);
            foreach (var protocol in target.SubProtocols) socket.Options.AddSubProtocol(protocol);
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (settings.TimeoutSeconds > 0) timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
            try { await socket.ConnectAsync(target.Address, invoker, timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            { throw new ApiRequestException($"The server did not accept the connection within {settings.TimeoutSeconds} seconds. Raise the timeout under Settings, or check the address and proxy ({proxy.Describe()})."); }
            catch (WebSocketException exception)
            { throw new ApiRequestException($"Could not connect to {target.Address}: {exception.Message}{(exception.InnerException is { } inner ? " " + inner.Message : "")} ({proxy.Describe()})", exception); }
            catch (HttpRequestException exception)
            { throw new ApiRequestException($"Could not connect to {target.Address}: {exception.Message} ({proxy.Describe()})", exception); }
        }
        catch
        {
            socket.Dispose();
            invoker.Dispose();
            throw;
        }
        var session = new WebSocketSession(socket, invoker, target.Address, report, time);
        session.Report(WebSocketDirection.Status, "Connected to " + target.Address + (socket.SubProtocol is { Length: > 0 } chosen ? " using " + chosen : ""));
        session.Completion = session.ReceiveAsync();
        return session;
    }

    public async Task SendTextAsync(string text, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _sending.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            if (_socket.State != WebSocketState.Open) throw new ApiRequestException("The connection is closed. Connect again to send.");
            try { await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, linked.Token).ConfigureAwait(false); }
            catch (WebSocketException exception) { throw new ApiRequestException("The message could not be sent: " + exception.Message, exception); }
        }
        finally { _sending.Release(); }
        Report(WebSocketDirection.Sent, text, size: bytes.Length);
    }

    /// <summary>Asks the server to close, and waits a few seconds for it to agree before cutting the connection.</summary>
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

    private async Task ReceiveAsync()
    {
        var token = _lifetime.Token;
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        long size = 0;
        try
        {
            while (_socket.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                var result = await _socket.ReceiveAsync(buffer.AsMemory(), token).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    var reason = _socket.CloseStatusDescription is { Length: > 0 } description ? ": " + description : "";
                    Ending = _closing ? "Disconnected" : $"Closed by the server ({(int?)_socket.CloseStatus ?? 1005} {_socket.CloseStatus}){reason}";
                    Report(WebSocketDirection.Status, Ending);
                    if (_socket.State == WebSocketState.CloseReceived)
                        await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", token).ConfigureAwait(false);
                    return;
                }
                // A message longer than the limit is read to its end and kept up to the limit.
                size += result.Count;
                message.Write(buffer, 0, (int)Math.Min(result.Count, Math.Max(0, MaxMessageBytes - message.Length)));
                if (!result.EndOfMessage) continue;
                var bytes = message.ToArray();
                message.SetLength(0);
                var binary = result.MessageType == WebSocketMessageType.Binary;
                Report(WebSocketDirection.Received, binary ? Convert.ToHexString(bytes, 0, Math.Min(bytes.Length, 256)) + (bytes.Length > 256 ? "…" : "") : Encoding.UTF8.GetString(bytes),
                    binary, size, size > MaxMessageBytes);
                size = 0;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
        catch (WebSocketException exception) when (!token.IsCancellationRequested)
        {
            Ending = "The connection was lost: " + exception.Message;
            Report(WebSocketDirection.Status, Ending);
        }
        catch (WebSocketException) { }
    }

    private volatile bool _closing;

    private void Report(WebSocketDirection direction, string text, bool binary = false, long? size = null, bool truncated = false)
    {
        try { _report(new WebSocketMessage(direction, text, binary, size ?? Encoding.UTF8.GetByteCount(text), _time.GetLocalNow(), truncated)); }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _socket.Abort();
        try { await Completion.ConfigureAwait(false); }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        _socket.Dispose();
        _invoker.Dispose();
    }
}
