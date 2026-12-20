using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WpfStudio.Api.Load;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Tests;

/// <summary>
/// A clock that moves only when a test moves it. Timers fire in the order they are due (in the order they were made
/// when due together), on the thread that calls <see cref="Advance"/>, outside the clock's lock.
/// </summary>
internal sealed class ManualTime : TimeProvider
{
    private static readonly DateTimeOffset Origin = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private long _ticks;
    private long _sequence;

    public TimeSpan Now => TimeSpan.FromTicks(Volatile.Read(ref _ticks));
    public override DateTimeOffset GetUtcNow() => Origin + Now;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Volatile.Read(ref _ticks);
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    /// <summary>Timers that will fire if the clock moves far enough.</summary>
    public int Waiting
    {
        get
        {
            lock (_gate) return _timers.Count(timer => timer.Due >= 0);
        }
    }

    /// <summary>Timers due exactly <paramref name="span"/> from now: the users waiting on a pause or a response of that length.</summary>
    public int CountDueIn(TimeSpan span)
    {
        lock (_gate) return _timers.Count(timer => timer.Due == _ticks + span.Ticks);
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    public void Advance(TimeSpan by)
    {
        var target = Volatile.Read(ref _ticks) + by.Ticks;
        while (true)
        {
            ManualTimer? next;
            lock (_gate)
            {
                next = _timers.Where(timer => timer.Due >= 0 && timer.Due <= target).OrderBy(timer => timer.Due).ThenBy(timer => timer.Sequence).FirstOrDefault();
                if (next is null)
                {
                    Volatile.Write(ref _ticks, target);
                    return;
                }
                Volatile.Write(ref _ticks, Math.Max(Volatile.Read(ref _ticks), next.Due));
                next.Due = next.Period > 0 ? next.Due + next.Period : -1;
            }
            next.Callback(next.State);
        }
    }

    private sealed class ManualTimer(ManualTime owner, TimerCallback callback, object? state) : ITimer
    {
        public TimerCallback Callback { get; } = callback;
        public object? State { get; } = state;
        public long Due { get; set; } = -1;
        public long Period { get; set; }
        public long Sequence { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._gate)
            {
                if (!owner._timers.Contains(this)) owner._timers.Add(this);
                Sequence = ++owner._sequence;
                Due = dueTime == Timeout.InfiniteTimeSpan ? -1 : Volatile.Read(ref owner._ticks) + Math.Max(0, dueTime.Ticks);
                Period = period == Timeout.InfiniteTimeSpan || period <= TimeSpan.Zero ? 0 : period.Ticks;
            }
            return true;
        }

        public void Dispose()
        {
            lock (owner._gate) owner._timers.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A handler that answers without a network, after a delay on the test's clock, and notes when each request arrived.</summary>
internal sealed class FakeLoadHandler(TimeProvider time, Func<HttpRequestMessage, int, HttpResponseMessage> respond, TimeSpan latency) : HttpMessageHandler
{
    private int _count;

    public ConcurrentQueue<(TimeSpan At, string Target)> Arrivals { get; } = new();
    public int Count => Volatile.Read(ref _count);
    /// <summary>When set, a request never gets an answer: it waits until it is cancelled.</summary>
    public bool Hang { get; init; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var number = Interlocked.Increment(ref _count);
        Arrivals.Enqueue((time.GetElapsedTime(0), request.RequestUri!.PathAndQuery));
        if (Hang) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        else if (latency > TimeSpan.Zero) await Task.Delay(latency, time, cancellationToken);
        else await Task.Yield();
        return respond(request, number);
    }

    public static HttpResponseMessage Ok(string body = "ok", HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

/// <summary>
/// A keep-alive HTTP/1.1 server on the loopback interface that counts connections and requests on its own side, so a
/// test sees what really arrived (a client can resend a request without saying so).
/// </summary>
internal sealed class KeepAliveServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<string, int, (int Status, string Body)> _respond;
    private readonly ConcurrentBag<Task> _connections = [];
    private readonly Task _loop;
    private int _requests;
    private int _connectionCount;

    public KeepAliveServer(Func<string, int, (int Status, string Body)> respond)
    {
        _respond = respond;
        _listener.Start(512);
        _loop = AcceptAsync();
    }

    public string Address => "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;
    public int Requests => Volatile.Read(ref _requests);
    public int Connections => Volatile.Read(ref _connectionCount);
    public ConcurrentQueue<string> Lines { get; } = new();
    public ConcurrentQueue<string> Authorizations { get; } = new();

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }
            Interlocked.Increment(ref _connectionCount);
            _connections.Add(Task.Run(() => ServeAsync(client)));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var reader = new StreamReader(client.GetStream(), Encoding.ASCII, false, 4096, leaveOpen: true);
                var stream = client.GetStream();
                while (!_stop.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(_stop.Token);
                    if (string.IsNullOrEmpty(line)) return;
                    var length = 0;
                    string? header;
                    while (!string.IsNullOrEmpty(header = await reader.ReadLineAsync(_stop.Token)))
                    {
                        if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(header[15..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                        if (header.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase)) Authorizations.Enqueue(header[14..].Trim());
                    }
                    if (length > 0)
                    {
                        var body = new char[length];
                        await reader.ReadBlockAsync(body, _stop.Token);
                    }
                    Lines.Enqueue(line);
                    var (status, text) = _respond(line, Interlocked.Increment(ref _requests));
                    var bytes = Encoding.UTF8.GetBytes(text);
                    var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Status\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\n\r\n");
                    await stream.WriteAsync(head, _stop.Token);
                    await stream.WriteAsync(bytes, _stop.Token);
                }
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException or SocketException) { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        await _loop;
        await Task.WhenAll(_connections);
        _stop.Dispose();
    }
}

/// <summary>A loopback server that does one fixed thing with each connection, for the failure kinds: hang, reset, or answer a TLS hello with plain text.</summary>
internal sealed class MisbehavingServer : IAsyncDisposable
{
    public enum Behaviour { Hang, ResetAfterRequest, PlainTextReply }

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Behaviour _behaviour;
    private readonly ConcurrentBag<Task> _connections = [];
    private readonly Task _loop;
    private int _accepted;

    public MisbehavingServer(Behaviour behaviour)
    {
        _behaviour = behaviour;
        _listener.Start();
        _loop = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public int Accepted => Volatile.Read(ref _accepted);

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            Socket socket;
            try
            {
                socket = await _listener.AcceptSocketAsync(_stop.Token);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }
            Interlocked.Increment(ref _accepted);
            _connections.Add(Task.Run(() => ServeAsync(socket)));
        }
    }

    private async Task ServeAsync(Socket socket)
    {
        try
        {
            var buffer = new byte[4096];
            switch (_behaviour)
            {
                case Behaviour.Hang:
                    while (await socket.ReceiveAsync(buffer, _stop.Token) > 0) { }
                    break;
                case Behaviour.ResetAfterRequest:
                    await socket.ReceiveAsync(buffer, _stop.Token);
                    // A zero linger makes the close a reset rather than an orderly end.
                    socket.LingerState = new LingerOption(true, 0);
                    break;
                case Behaviour.PlainTextReply:
                    await socket.ReceiveAsync(buffer, _stop.Token);
                    await socket.SendAsync("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), _stop.Token);
                    break;
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException) { }
        finally
        {
            socket.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        await _loop;
        await Task.WhenAll(_connections);
        _stop.Dispose();
    }
}

internal static class LoadTesting
{
    /// <summary>Waits for a condition, failing after ten seconds rather than hanging the run.</summary>
    public static async Task Eventually(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Waited ten seconds for " + what + ".");
            await Task.Delay(2);
        }
    }

    /// <summary>
    /// Moves the clock by <paramref name="step"/> each time <paramref name="settled"/> holds (every user is waiting on a
    /// timer), until the run ends.
    /// </summary>
    public static async Task<ApiLoadSnapshot> DriveAsync(ManualTime time, Task<ApiLoadSnapshot> run, TimeSpan step, Func<bool> settled)
    {
        for (var steps = 0; steps < 100_000; steps++)
        {
            await Eventually(() => run.IsCompleted || settled(), "the users to wait on the clock");
            if (run.IsCompleted) return await run;
            time.Advance(step);
        }
        throw new InvalidOperationException("The run did not end.");
    }

    public static ApiCollection Collection(string address, params ApiRequest[] requests) => new()
    {
        Name = "Shop",
        Variables = [new("baseUrl", address)],
        Requests = [.. requests],
    };

    public static ApiRequest Get(string name, string path) => new() { Name = name, Url = "{{baseUrl}}" + path };

    public static ApiLoadRunner Runner(ApiCollection collection, ApiLoadPlan plan, TimeProvider? time = null, HttpMessageHandler? handler = null, string? requestId = null, ApiEnvironment? environment = null) =>
        new(collection, requestId, environment, plan, new ApiLoadRunnerOptions
        {
            Time = time ?? TimeProvider.System,
            CreateHandler = handler is null ? null : _ => new NonDisposingHandler(handler),
            ResolveProxy = (request, owner) => WpfStudio.Api.Requests.ProxyResolution.Resolve(WpfStudio.Core.Net.ProxyConfiguration.Direct, owner.Proxy, request.Proxy),
        });

    /// <summary>Lets a test keep reading its fake handler after the run disposes what it was given.</summary>
    private sealed class NonDisposingHandler(HttpMessageHandler inner) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _inner = new(inner, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => _inner.SendAsync(request, cancellationToken);
    }
}
