using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace WpfStudio.Api.Tests.SignalR;

/// <summary>What the test hub saw, for the tests to wait on.</summary>
public sealed class SignalRHubProbe
{
    public TaskCompletionSource<string> Noted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource StreamCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ConcurrentQueue<string> NegotiateQueries { get; } = new();
    /// <summary>What the raw endpoint sends after the handshake, each a WebSocket message of its own, cut wherever the test likes.</summary>
    public List<byte[]> RawFrames { get; } = [];
    /// <summary>What the raw endpoint sends once the client's first message after the handshake arrives; the socket then stays open.</summary>
    public List<byte[]> RawReplies { get; } = [];
    /// <summary>The token the redirect endpoint hands out; made at run time, see <see cref="TestSecrets"/>.</summary>
    public string RedirectToken { get; } = TestSecrets.Make("hub");
}

/// <summary>A hub with a method for each thing the client must handle.</summary>
public sealed class SignalRTestChatHub(SignalRHubProbe probe) : Hub
{
    public string Hello(string name, int times) => string.Concat(Enumerable.Repeat("Hello " + name + "!", times));

    public Task Echo(string text) => Clients.Caller.SendAsync("Receive", text, 3);

    public void Fail() => throw new HubException("Not allowed here");

    public void Note(string text) => probe.Noted.TrySetResult(text);

    public async IAsyncEnumerable<int> Count(int count, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var i = 1; i <= count; i++)
        {
            yield return i;
            await Task.Yield();
        }
    }

    public async IAsyncEnumerable<int> Endless([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var i = 0;
        try
        {
            while (true)
            {
                yield return i++;
                await Task.Delay(20, cancellationToken);
            }
        }
        finally
        {
            if (cancellationToken.IsCancellationRequested) probe.StreamCancelled.TrySetResult();
        }
    }

    public async Task<string> Hang()
    {
        await Task.Delay(Timeout.Infinite, Context.ConnectionAborted);
        return "never";
    }

    /// <summary>Asks the client for a result; this client has no handlers, so it must say so rather than leave the hub waiting.</summary>
    public async Task<string> AskClient()
    {
        try
        {
            return "answered: " + await Clients.Caller.InvokeAsync<string>("Question", "why?", Context.ConnectionAborted);
        }
        catch (Exception exception) when (exception is HubException or IOException)
        {
            return "refused: " + exception.Message;
        }
    }

    public string AccessToken() => Context.GetHttpContext()?.Request.Query["access_token"].ToString() ?? "";

    public string Header(string name) => Context.GetHttpContext()?.Request.Headers[name].ToString() ?? "";

    public string Query(string name) => Context.GetHttpContext()?.Request.Query[name].ToString() ?? "";
}

/// <summary>A hub that turns every connection away once the handshake is done.</summary>
public sealed class SignalRTestRejectingHub : Hub
{
    public override Task OnConnectedAsync() => throw new InvalidOperationException("Go away");
}

/// <summary>An ASP.NET Core SignalR server on Kestrel, on a loopback port the system picks, in this process.</summary>
internal sealed class SignalRTestHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private SignalRTestHost(WebApplication app, string address, SignalRHubProbe probe)
    {
        _app = app;
        Address = address;
        Probe = probe;
    }

    public string Address { get; }
    public SignalRHubProbe Probe { get; }

    /// <param name="keepAlive">How often the hub pings; long by default, so a test sees pings only when it asks for them.</param>
    public static async Task<SignalRTestHost> StartAsync(TimeSpan? keepAlive = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddSingleton<SignalRHubProbe>();
        builder.Services.AddSignalR(options =>
        {
            options.EnableDetailedErrors = true;
            // A hub method that waits for a client's result needs a second invocation slot.
            options.MaximumParallelInvocationsPerClient = 2;
            options.KeepAliveInterval = keepAlive ?? TimeSpan.FromMinutes(10);
            options.ClientTimeoutInterval = TimeSpan.FromMinutes(20);
        });
        var app = builder.Build();
        app.UseWebSockets();
        var probe = app.Services.GetRequiredService<SignalRHubProbe>();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.Value?.EndsWith("/negotiate", StringComparison.Ordinal) == true) probe.NegotiateQueries.Enqueue(context.Request.Path + context.Request.QueryString);
            await next(context);
        });
        app.MapHub<SignalRTestChatHub>("/chat");
        app.MapHub<SignalRTestChatHub>("/nows", options => options.Transports = HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling);
        app.MapHub<SignalRTestRejectingHub>("/reject");
        string? address = null;
        app.MapPost("/redirect/negotiate", () => Results.Text(JsonSerializer.Serialize(new Dictionary<string, string> { ["url"] = address + "/chat?tenant=blue", ["accessToken"] = probe.RedirectToken }), "application/json"));
        app.MapPost("/loop/negotiate", () => Results.Text(JsonSerializer.Serialize(new Dictionary<string, string> { ["url"] = address + "/loop" }), "application/json"));
        app.Map("/raw", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = 400;
                return;
            }
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            var buffer = new byte[4096];
            await socket.ReceiveAsync(buffer.AsMemory(), context.RequestAborted);
            List<byte[]> frames;
            lock (probe.RawFrames) frames = [.. probe.RawFrames];
            foreach (var frame in frames) await socket.SendAsync(frame, WebSocketMessageType.Text, endOfMessage: true, context.RequestAborted);
            try
            {
                while (socket.State == WebSocketState.Open)
                {
                    var result = await socket.ReceiveAsync(buffer.AsMemory(), context.RequestAborted);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
                        break;
                    }
                    List<byte[]> replies;
                    lock (probe.RawFrames)
                    {
                        replies = [.. probe.RawReplies];
                        probe.RawReplies.Clear();
                    }
                    foreach (var reply in replies) await socket.SendAsync(reply, WebSocketMessageType.Text, endOfMessage: true, context.RequestAborted);
                }
            }
            catch (Exception exception) when (exception is WebSocketException or OperationCanceledException) { }
        });
        await app.StartAsync();
        address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First().TrimEnd('/');
        return new SignalRTestHost(app, address, probe);
    }

    public async ValueTask DisposeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await _app.StopAsync(timeout.Token);
        }
        catch (OperationCanceledException) { }
        await _app.DisposeAsync();
    }
}
