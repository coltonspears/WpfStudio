using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Mocking;

/// <summary>The limits the mock server keeps to, so a stuck or hostile client cannot exhaust the IDE.</summary>
public sealed class MockServerOptions
{
    /// <summary>The most characters of a request body kept in the log.</summary>
    public const int LogBodyLimit = 64 * 1024;

    public int MaxRequestBodyBytes { get; set; } = 10 * 1024 * 1024;
    public int MaxHeaderBytes { get; set; } = 64 * 1024;
    /// <summary>Longer response bodies, after their variables are filled in, are answered with a 500 instead.</summary>
    public int MaxResponseBodyBytes { get; set; } = 16 * 1024 * 1024;
    /// <summary>Connections served at once; more are answered with a 503.</summary>
    public int MaxConnections { get; set; } = 64;
    /// <summary>How long a client has to send its whole request, and to take the response.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);
    /// <summary>The longest delay a response may ask for.</summary>
    public int MaxDelayMilliseconds { get; set; } = 120_000;
    /// <summary>How a response's delay is waited. Tests replace it to see the delay asked for without waiting for it.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;
}

/// <summary>
/// A small HTTP/1.1 server for mock routes, on the loopback address only (never on other interfaces) and without TLS.
/// Every connection carries one request and is closed after the response. It reads nothing from disk and runs
/// nothing: it only answers with the routes it is given. Requests whose Host is not a loopback name are refused, so
/// a web page cannot reach it through a DNS name that points at this computer.
/// </summary>
/// <param name="options">Optional limits for requests, delays, and concurrency.</param>
/// <param name="time">Optional clock used for request timestamps and durations.</param>
/// <param name="logger">Optional logger for recoverable connection and handler diagnostics.</param>
public sealed class MockServer(
    MockServerOptions? options = null,
    TimeProvider? time = null,
    ILogger<MockServer>? logger = null) : IAsyncDisposable
{
    private readonly MockServerOptions _options = options ?? new MockServerOptions();
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ILogger<MockServer> _logger = logger ?? NullLogger<MockServer>.Instance;
    private readonly ConcurrentDictionary<string, int> _turns = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private Run? _run;
    private volatile Settings _settings = new(new MockRouter([]), false);
    private int _nextConnection;
    private int _active;

    /// <summary>Raised on a pool thread for each request answered, including refused and malformed ones.</summary>
    public event Action<MockLogEntry>? RequestHandled;

    public bool IsRunning => _run is not null;
    public int Port { get; private set; }
    /// <summary>The address to send requests to, such as http://127.0.0.1:5123, while running.</summary>
    public string? BaseAddress => IsRunning ? "http://127.0.0.1:" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>Uses these routes, settings and environment variables from the next request on; safe while running.</summary>
    public void Configure(MockDefinition definition, IEnumerable<KeyValue>? environment = null)
    {
        // Copies, so later edits of the definition on another thread cannot change a route in the middle of a request.
        var copy = ApiJson.Clone(definition);
        _settings = new Settings(new MockRouter(copy.Routes, environment?.Select(ApiJson.Clone).ToList(), _turns), copy.Cors);
    }

    /// <summary>Starts listening on 127.0.0.1. Port 0 lets the system choose a free port; <see cref="Port"/> says which.</summary>
    /// <exception cref="SocketException">The port is in use or not allowed.</exception>
    public void Start(int port = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        lock (_gate)
        {
            if (_run is not null) throw new InvalidOperationException("The mock server is already running.");
            var listener = new TcpListener(IPAddress.Loopback, port);
            // On Windows no other program may then bind the same port and take requests meant for the mock.
            if (OperatingSystem.IsWindows()) listener.ExclusiveAddressUse = true;
            listener.Start(128);
            _turns.Clear();
            var run = _run = new Run(listener, new CancellationTokenSource());
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            run.Accepting = AcceptAsync(run);
        }
    }

    /// <summary>Stops listening, ends every open connection and waits for them; the port is free when it returns.</summary>
    public async Task StopAsync()
    {
        Run? run;
        lock (_gate)
        {
            run = _run;
            _run = null;
        }
        if (run is null) return;
        // Synchronously, so a stop requested as the IDE exits releases the port before anything else runs.
        run.Stop.Cancel();
        run.Listener.Stop();
        try
        {
            await run.Accepting.ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        foreach (var (_, connection) in run.Connections) connection.Client.Dispose();
        foreach (var (_, connection) in run.Connections)
        {
            try
            {
                await connection.Task.ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        }
        run.Stop.Dispose();
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task AcceptAsync(Run run)
    {
        var (listener, stop) = (run.Listener, run.Stop.Token);
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException)
            {
                // A listener that was stopped or disposed accepts nothing more; a connection reset while it waited only loses that one.
                if (stop.IsCancellationRequested || exception is ObjectDisposedException or InvalidOperationException) return;
                continue;
            }
            var id = Interlocked.Increment(ref _nextConnection);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var task = Task.Run(async () =>
            {
                await started.Task.ConfigureAwait(false);
                try
                {
                    await ServeAsync(client, stop).ConfigureAwait(false);
                }
                finally
                {
                    client.Dispose();
                    run.Connections.TryRemove(id, out _);
                }
            }, CancellationToken.None);
            run.Connections[id] = (client, task);
            started.SetResult();
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken stop)
    {
        var busy = Interlocked.Increment(ref _active) > _options.MaxConnections;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(_options.RequestTimeout);
            var stream = client.GetStream();
            var startedAt = _time.GetTimestamp();
            var time = _time.GetLocalNow();
            MockHttpRequest? request = null;
            try
            {
                if (busy) throw new MockHttpException(503, $"The mock server is already serving {_options.MaxConnections} connections.");
                var reader = new MockHttpReader(stream, _options);
                request = await reader.ReadAsync(() => stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), timeout.Token).AsTask(), timeout.Token).ConfigureAwait(false);
                if (request is null) return;
                await AnswerAsync(stream, request, time, startedAt, timeout).ConfigureAwait(false);
            }
            catch (MockHttpException exception)
            {
                var body = Encoding.UTF8.GetBytes(Error(exception.Message));
                await MockHttpWriter.WriteAsync(stream, exception.StatusCode, [new KeyValue("Content-Type", "application/json; charset=utf-8")], body, true, timeout.Token).ConfigureAwait(false);
                Log(new MockLogEntry(time, request?.Method ?? "", request?.Target ?? "", null, exception.StatusCode, ElapsedMillisecondsSince(startedAt), request?.Headers ?? [], "", 0, exception.Message));
                // The rest of what the client sends is read and dropped, a bounded amount, so it receives the answer rather than a reset connection.
                await DrainAsync(client, stream, timeout.Token).ConfigureAwait(false);
                return;
            }
            client.Client.Shutdown(SocketShutdown.Send);
        }
        catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            if (exception is IOException or SocketException && _logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug(exception, "Mock server connection ended with a transport error.");
            }
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    /// <param name="deadline">The request's time limit, which also ends when the server stops.</param>
    private async Task AnswerAsync(Stream stream, MockHttpRequest request, DateTimeOffset time, long startedAt, CancellationTokenSource deadline)
    {
        var settings = _settings;
        var info = new MockRequestInfo(request.Method, request.Target, request.Headers);
        var cors = settings.Cors && info.Header("Origin") is not null;
        int status;
        string? routeLabel = null;
        var headers = new List<KeyValue>();
        byte[] body;
        var delay = 0;
        if (info.Header("Host") is { } host && !IsLoopbackHost(host))
        {
            status = 403;
            body = Encoding.UTF8.GetBytes(Error($"The mock server answers only requests addressed to 127.0.0.1 or localhost, not '{host}'."));
            headers.Add(new KeyValue("Content-Type", "application/json; charset=utf-8"));
            cors = false;
        }
        else if (settings.Cors && info.Method == "OPTIONS" && info.Header("Access-Control-Request-Method") is not null)
        {
            // A browser's CORS preflight: allow whatever it asks for.
            status = 204;
            body = [];
            routeLabel = "CORS preflight";
            headers.Add(new KeyValue("Access-Control-Allow-Methods", "GET, POST, PUT, PATCH, DELETE, HEAD, OPTIONS"));
            headers.Add(new KeyValue("Access-Control-Allow-Headers", Sanitize(info.Header("Access-Control-Request-Headers")) is { Length: > 0 } asked ? asked : "*"));
            headers.Add(new KeyValue("Access-Control-Max-Age", "600"));
        }
        else if (settings.Router.Match(info) is { } match)
        {
            var answer = settings.Router.Answer(match.Route, match.Parameters, info);
            routeLabel = answer.Route;
            delay = Math.Min(answer.DelayMilliseconds, _options.MaxDelayMilliseconds);
            if (answer.Body.Length > _options.MaxResponseBodyBytes)
            {
                status = 500;
                body = Encoding.UTF8.GetBytes(Error($"The response of {answer.Route} is {answer.Body.Length:N0} bytes; the mock server sends at most {_options.MaxResponseBodyBytes:N0}."));
                headers.Add(new KeyValue("Content-Type", "application/json; charset=utf-8"));
            }
            else
            {
                status = answer.StatusCode;
                body = answer.Body;
                if (answer.ContentType.Length > 0) headers.Add(new KeyValue("Content-Type", answer.ContentType));
                // The content type chosen for the response wins over a Content-Type typed among its headers; framing is the server's.
                headers.AddRange(answer.Headers.Where(header => !IsFramingHeader(header.Key) && !(answer.ContentType.Length > 0 && header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))));
            }
        }
        else
        {
            status = 404;
            var routes = settings.Router.Describe();
            var listing = new JsonObject
            {
                ["error"] = $"No mock route matches {info.Method} {info.Path}.",
                ["routes"] = new JsonArray(routes.Take(500).Select(route => (JsonNode?)JsonValue.Create(route)).ToArray()),
            };
            body = Encoding.UTF8.GetBytes(listing.ToJsonString(ApiJson.Readable));
            headers.Add(new KeyValue("Content-Type", "application/json; charset=utf-8"));
        }
        if (cors)
        {
            headers.RemoveAll(header => header.Key.StartsWith("Access-Control-Allow-Origin", StringComparison.OrdinalIgnoreCase));
            headers.Add(new KeyValue("Access-Control-Allow-Origin", "*"));
            headers.Add(new KeyValue("Access-Control-Expose-Headers", "*"));
        }
        if (delay > 0)
        {
            // The delay is the route's own wait, not a slow client: the time limit stops for it and starts again for the write, so a
            // delay longer than the limit still gets its response. Stopping the server still ends the wait.
            deadline.CancelAfter(Timeout.InfiniteTimeSpan);
            await _options.Delay(TimeSpan.FromMilliseconds(delay), deadline.Token).ConfigureAwait(false);
            deadline.CancelAfter(_options.RequestTimeout);
        }
        await MockHttpWriter.WriteAsync(stream, status, headers, body, info.Method != "HEAD", deadline.Token).ConfigureAwait(false);
        var logged = request.Body.Length > MockServerOptions.LogBodyLimit ? request.Body.AsSpan(0, MockServerOptions.LogBodyLimit) : request.Body;
        Log(new MockLogEntry(time, info.Method, request.Target, routeLabel, status, ElapsedMillisecondsSince(startedAt), request.Headers, Encoding.UTF8.GetString(logged), request.Body.Length));
    }

    private static async Task DrainAsync(TcpClient client, Stream stream, CancellationToken cancellationToken)
    {
        const int DrainLimit = 4 * 1024 * 1024;
        client.Client.Shutdown(SocketShutdown.Send);
        var buffer = new byte[16 * 1024];
        for (var total = 0; total < DrainLimit;)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) return;
            total += read;
        }
    }

    private long ElapsedMillisecondsSince(long startedAt) =>
        (long)_time.GetElapsedTime(startedAt).TotalMilliseconds;

    private void Log(MockLogEntry entry)
    {
        try
        {
            RequestHandled?.Invoke(entry);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug(exception, "Mock server RequestHandled subscriber threw during shutdown.");
            }
        }
    }

    private static bool IsFramingHeader(string name) =>
        name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) || name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) || name.Equals("Connection", StringComparison.OrdinalIgnoreCase);

    internal static bool IsLoopbackHost(string host)
    {
        host = host.Trim();
        var name = host.StartsWith('[') ? host[..(host.IndexOf(']', StringComparison.Ordinal) + 1)] : host.Split(':')[0];
        return name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || name is "127.0.0.1" or "[::1]";
    }

    private static string Sanitize(string? value) => new((value ?? "").Where(c => c is not ('\r' or '\n') && c >= ' ').Take(1024).ToArray());

    private static string Error(string message) => new JsonObject { ["error"] = message }.ToJsonString(ApiJson.Readable);

    private sealed record Settings(MockRouter Router, bool Cors);

    /// <summary>One start to stop: its listener, its stop signal and the connections it accepted.</summary>
    private sealed class Run(TcpListener listener, CancellationTokenSource stop)
    {
        public TcpListener Listener { get; } = listener;
        public CancellationTokenSource Stop { get; } = stop;
        public Task Accepting { get; set; } = Task.CompletedTask;
        public ConcurrentDictionary<int, (TcpClient Client, Task Task)> Connections { get; } = new();
    }
}
