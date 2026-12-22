using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Streams;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Tests.SignalR;

/// <summary>
/// The hub client against a real ASP.NET Core SignalR hub on Kestrel in this process: negotiation and its redirects,
/// the handshake, invocations both ways, streams, pings, a silent hub, and a hub that closes with an error.
/// </summary>
public sealed class SignalRHubTests : IAsyncLifetime
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);
    private readonly ConcurrentQueue<SignalREvent> _events = new();
    private readonly ApiSender _sender = new(() => ProxyConfiguration.Direct);
    private readonly List<SignalRSession> _sessions = [];
    private SignalRTestHost _host = null!;

    public async Task InitializeAsync() => _host = await SignalRTestHost.StartAsync();

    public async Task DisposeAsync()
    {
        foreach (var session in _sessions) await session.DisposeAsync();
        _sender.Dispose();
        await _host.DisposeAsync();
    }

    private async Task<SignalRSession> ConnectAsync(string path, SignalRConnectOptions? options = null, ApiRequest? request = null, SignalRTestHost? host = null)
    {
        request ??= new ApiRequest();
        if (request.Url.Length == 0) request.Url = (host ?? _host).Address + path;
        using var timeout = new CancellationTokenSource(Deadline);
        var session = await SignalRSession.ConnectAsync(_sender, request, null, null, options ?? new SignalRConnectOptions(), _events.Enqueue, timeout.Token);
        _sessions.Add(session);
        return session;
    }

    private static JsonElement Arguments(string json)
    {
        Assert.True(SignalRProtocol.TryReadArguments(json, out var arguments, out var error), error);
        return arguments;
    }

    private static async Task<SignalRCompletion> InvokeAsync(SignalRSession session, string target, string arguments, SignalRInvokeMode mode = SignalRInvokeMode.WaitForResult)
    {
        using var timeout = new CancellationTokenSource(Deadline);
        var invocation = await session.InvokeAsync(target, Arguments(arguments), mode, timeout.Token);
        return await invocation.Completion.WaitAsync(Deadline);
    }

    private static async Task WaitForAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Deadline;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail("Timed out waiting for " + what);
            await Task.Delay(10);
        }
    }

    private List<SignalREvent> Events(SignalREventKind kind) => _events.Where(item => item.Kind == kind).ToList();

    private static byte[] Framed(string text) => Encoding.UTF8.GetBytes(text + "\u001e");

    // ------------------------------------------------------------------ connecting

    [Fact]
    public async Task ItNegotiatesConnectsAndShakesHandsSayingEachStep()
    {
        var session = await ConnectAsync("/chat");

        Assert.True(session.IsOpen);
        var steps = Events(SignalREventKind.Status).Select(item => item.Text).ToList();
        Assert.StartsWith("Negotiating with " + _host.Address + "/chat/negotiate?negotiateVersion=1", steps[0], StringComparison.Ordinal);
        Assert.Contains(steps, step => step.StartsWith("Negotiated a connection; the hub offers WebSockets", StringComparison.Ordinal));
        Assert.Contains(steps, step => step.StartsWith("Connecting to ws://127.0.0.1:", StringComparison.Ordinal) && step.Contains("/chat?id=", StringComparison.Ordinal));
        Assert.Equal("Handshake accepted. Listening to the hub.", steps[^1]);
        Assert.False(session.SentAccessToken);
    }

    [Fact]
    public async Task SkippingNegotiationConnectsTheWebSocketDirectly()
    {
        var session = await ConnectAsync("/chat", new SignalRConnectOptions { SkipNegotiation = true });

        Assert.Empty(_host.Probe.NegotiateQueries);
        Assert.DoesNotContain("id=", session.Address, StringComparison.Ordinal);
        Assert.Equal("Hello Ada!", (await InvokeAsync(session, "Hello", "[\"Ada\", 1]")).Result!.Value.GetString());
    }

    [Fact]
    public async Task AWebSocketAddressWorksAsTheHubsAddress()
    {
        var session = await ConnectAsync("", request: new ApiRequest { Url = _host.Address.Replace("http://", "ws://", StringComparison.Ordinal) + "/chat" });
        Assert.Single(_host.Probe.NegotiateQueries);
        Assert.True(session.IsOpen);
    }

    [Fact]
    public async Task TheRequestsQueryAndHeadersReachTheNegotiationAndTheHub()
    {
        var request = new ApiRequest { Query = [new KeyValue("room", "{{room}}")], Headers = [new KeyValue("X-Client", "studio")] };
        request.Url = _host.Address + "/chat";
        using var timeout = new CancellationTokenSource(Deadline);
        var collection = new ApiCollection { Variables = [new KeyValue("room", "lobby")] };
        var session = await SignalRSession.ConnectAsync(_sender, request, collection, null, new SignalRConnectOptions(), _events.Enqueue, timeout.Token);
        _sessions.Add(session);

        Assert.Contains("room=lobby", Assert.Single(_host.Probe.NegotiateQueries), StringComparison.Ordinal);
        Assert.Equal("lobby", (await InvokeAsync(session, "Query", "[\"room\"]")).Result!.Value.GetString());
        Assert.Equal("studio", (await InvokeAsync(session, "Header", "[\"X-Client\"]")).Result!.Value.GetString());
    }

    [Fact]
    public async Task ABearerTokenReachesTheHubInTheAddressAsSignalRSendsIt()
    {
        // Made at run time: a literal token would read as a leaked credential to secret scanners.
        var token = TestSecrets.Make("hub");
        var session = await ConnectAsync("/chat", request: new ApiRequest { Url = _host.Address + "/chat", Auth = new ApiAuth { Kind = AuthKind.Bearer, Token = token } });

        Assert.True(session.SentAccessToken);
        Assert.DoesNotContain(token, session.Address, StringComparison.Ordinal);
        Assert.Equal(token, (await InvokeAsync(session, "AccessToken", "[]")).Result!.Value.GetString());
        Assert.Equal("Bearer " + token, (await InvokeAsync(session, "Header", "[\"Authorization\"]")).Result!.Value.GetString());
        Assert.DoesNotContain(_events, item => item.Kind == SignalREventKind.Status && item.Text.Contains(token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ANegotiateRedirectIsFollowedWithItsAccessToken()
    {
        var session = await ConnectAsync("/redirect");

        Assert.Contains(Events(SignalREventKind.Status), item => item.Text.StartsWith("Redirected to " + _host.Address + "/chat with an access token", StringComparison.Ordinal));
        Assert.Contains(_host.Probe.NegotiateQueries, query => query.StartsWith("/chat/negotiate?tenant=blue&negotiateVersion=1", StringComparison.Ordinal));
        Assert.Equal(_host.Probe.RedirectToken, (await InvokeAsync(session, "AccessToken", "[]")).Result!.Value.GetString());
        Assert.Equal("blue", (await InvokeAsync(session, "Query", "[\"tenant\"]")).Result!.Value.GetString());
    }

    [Fact]
    public async Task EndlessRedirectsStopAfterThree()
    {
        var exception = await Assert.ThrowsAsync<ApiRequestException>(() => ConnectAsync("/loop"));
        Assert.Equal("The negotiation was redirected more than 3 times. Check the hub's address.", exception.Message);
        Assert.Equal(4, _host.Probe.NegotiateQueries.Count);
    }

    [Fact]
    public async Task AHubWithoutWebSocketsSaysWhatItOffers()
    {
        var exception = await Assert.ThrowsAsync<ApiRequestException>(() => ConnectAsync("/nows"));
        Assert.Equal("The hub does not offer WebSockets, which this client connects with. It offers Server-Sent Events and Long Polling.", exception.Message);
    }

    [Fact]
    public async Task AnAddressWithoutAHubSaysSo()
    {
        var exception = await Assert.ThrowsAsync<ApiRequestException>(() => ConnectAsync("/nothing"));
        Assert.StartsWith("No hub answers at " + _host.Address + "/nothing", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APlainRequestToAHubIsRecognised()
    {
        using var timeout = new CancellationTokenSource(Deadline);
        var response = await _sender.SendAsync(new ApiRequest { Url = _host.Address + "/chat" }, null, null, timeout.Token);
        Assert.True(SignalRNegotiation.LooksLikeHub(response.StatusCode, response.Text), response.StatusCode + " " + response.Text);
    }

    [Fact]
    public async Task ARefusedHandshakeGivesTheHubsReason()
    {
        lock (_host.Probe.RawFrames) _host.Probe.RawFrames.Add(Framed("{\"error\":\"Requested protocol 'json' is not available.\"}"));
        var exception = await Assert.ThrowsAsync<ApiRequestException>(() => ConnectAsync("/raw", new SignalRConnectOptions { SkipNegotiation = true }));
        Assert.Equal("The hub refused the handshake: Requested protocol 'json' is not available.", exception.Message);
    }

    // ------------------------------------------------------------------ messages

    [Fact]
    public async Task MessagesCutAndJoinedAnyHowAcrossFramesAreAllRead()
    {
        // The handshake reply and the first message share a frame; the second is cut in three; an unreadable one sits between.
        var invocation = "{\"type\":1,\"target\":\"Tick\",\"arguments\":[1]}";
        lock (_host.Probe.RawFrames)
        {
            _host.Probe.RawFrames.Add(Framed("{}").Concat(Framed(invocation)).ToArray());
            var second = Framed("{\"type\":1,\"target\":\"Tick\",\"arguments\":[\"héllo\"]}").Concat(Framed("{oops")).Concat(Framed("{\"type\":6}")).ToArray();
            _host.Probe.RawFrames.Add(second[..10]);
            _host.Probe.RawFrames.Add(second[10..33]);
            _host.Probe.RawFrames.Add(second[33..]);
        }
        await ConnectAsync("/raw", new SignalRConnectOptions { SkipNegotiation = true });

        await WaitForAsync(() => Events(SignalREventKind.Ping).Count == 1, "the ping after the unreadable message");
        var ticks = Events(SignalREventKind.Invocation);
        Assert.Equal(["[\n  1\n]", "[\n  \"héllo\"\n]"], ticks.Select(item => item.Text.ReplaceLineEndings("\n")));
        Assert.All(ticks, item => Assert.Equal("Tick", item.Target));
        Assert.Contains("{oops", Assert.Single(Events(SignalREventKind.Unreadable)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHubCallingTheClientIsReportedWithItsTargetAndArguments()
    {
        var session = await ConnectAsync("/chat");
        await InvokeAsync(session, "Echo", "[\"hi there\"]");

        await WaitForAsync(() => Events(SignalREventKind.Invocation).Count == 1, "the hub's invocation");
        var call = Events(SignalREventKind.Invocation)[0];
        Assert.Equal("Receive", call.Target);
        using var arguments = JsonDocument.Parse(call.Text);
        Assert.Equal(("hi there", 3), (arguments.RootElement[0].GetString(), arguments.RootElement[1].GetInt32()));
    }

    [Fact]
    public async Task InvokingWaitsForTheResultWhichTheLogTiesToTheInvocation()
    {
        var session = await ConnectAsync("/chat");
        var completion = await InvokeAsync(session, "Hello", "[\"Ada\", 2]");

        Assert.True(completion.Succeeded);
        Assert.Equal("Hello Ada!Hello Ada!", completion.Result!.Value.GetString());
        var sent = Assert.Single(Events(SignalREventKind.Sent));
        var result = Assert.Single(Events(SignalREventKind.Result));
        Assert.Equal(("1", "Hello"), (sent.InvocationId, sent.Target));
        Assert.Equal(("1", "Hello", "\"Hello Ada!Hello Ada!\""), (result.InvocationId, result.Target, result.Text));
    }

    [Fact]
    public async Task AHubExceptionsMessageArrivesAsTheError()
    {
        var session = await ConnectAsync("/chat");
        var completion = await InvokeAsync(session, "Fail", "[]");

        Assert.False(completion.Succeeded);
        Assert.Contains("Not allowed here", completion.Error, StringComparison.Ordinal);
        var error = Assert.Single(Events(SignalREventKind.Error));
        Assert.Equal(("Fail", completion.Error), (error.Target, error.Text));
    }

    [Fact]
    public async Task AWrongArgumentCountComesBackAsAnError()
    {
        var session = await ConnectAsync("/chat");
        var completion = await InvokeAsync(session, "Hello", "[\"Ada\"]");
        Assert.False(completion.Succeeded);
        Assert.False(string.IsNullOrEmpty(completion.Error));
    }

    [Fact]
    public async Task SendingWithoutWaitingReachesTheHubWithoutAnInvocationId()
    {
        var session = await ConnectAsync("/chat");
        using var timeout = new CancellationTokenSource(Deadline);
        var invocation = await session.InvokeAsync("Note", Arguments("[\"remember this\"]"), SignalRInvokeMode.SendWithoutWaiting, timeout.Token);

        Assert.Null(invocation.Id);
        Assert.True(invocation.Completion.IsCompleted);
        Assert.Equal("remember this", await _host.Probe.Noted.Task.WaitAsync(Deadline));
        Assert.DoesNotContain("invocationId", Assert.Single(Events(SignalREventKind.Sent)).Text, StringComparison.Ordinal);
        // The next invocation that waits still gets its answer: the hub sent nothing for this one.
        Assert.True((await InvokeAsync(session, "Hello", "[\"Bo\", 1]")).Succeeded);
        Assert.Single(Events(SignalREventKind.Result));
    }

    [Fact]
    public async Task AStreamsItemsAreCollectedUntilItCompletes()
    {
        var session = await ConnectAsync("/chat");
        using var timeout = new CancellationTokenSource(Deadline);
        var stream = await session.InvokeAsync("Count", Arguments("[5]"), SignalRInvokeMode.Stream, timeout.Token);
        var completion = await stream.Completion.WaitAsync(Deadline);

        Assert.True(completion.Succeeded);
        Assert.Equal([1, 2, 3, 4, 5], stream.Items.Select(item => item.GetInt32()));
        Assert.Contains("\"type\":4", Assert.Single(Events(SignalREventKind.Sent)).Text, StringComparison.Ordinal);
        Assert.Equal(5, Events(SignalREventKind.StreamItem).Count(item => item.InvocationId == stream.Id && item.Target == "Count"));
        Assert.Equal("The stream completed.", Assert.Single(Events(SignalREventKind.Result)).Text);
    }

    [Fact]
    public async Task CancellingAStreamStopsItOnTheHub()
    {
        var session = await ConnectAsync("/chat");
        using var timeout = new CancellationTokenSource(Deadline);
        var stream = await session.InvokeAsync("Endless", Arguments("[]"), SignalRInvokeMode.Stream, timeout.Token);
        await WaitForAsync(() => stream.Items.Count >= 2, "two stream items");

        Assert.True(await session.CancelStreamAsync(stream.Id!, timeout.Token));

        await _host.Probe.StreamCancelled.Task.WaitAsync(Deadline);
        var completion = await stream.Completion.WaitAsync(Deadline);
        Assert.True(completion.Cancelled);
        Assert.False(await session.CancelStreamAsync(stream.Id!, timeout.Token));
        Assert.Contains(Events(SignalREventKind.Sent), item => item.Text == "{\"type\":5,\"invocationId\":\"" + stream.Id + "\"}");
        // The connection carries on.
        Assert.True((await InvokeAsync(session, "Hello", "[\"Cy\", 1]")).Succeeded);
    }

    [Fact]
    public async Task AHubWaitingForAClientResultIsToldThereIsNoHandler()
    {
        var session = await ConnectAsync("/chat");
        var completion = await InvokeAsync(session, "AskClient", "[]");

        Assert.StartsWith("refused: ", completion.Result!.Value.GetString(), StringComparison.Ordinal);
        Assert.Contains("no handler for 'Question'", completion.Result!.Value.GetString(), StringComparison.Ordinal);
        Assert.Equal("Question", Assert.Single(Events(SignalREventKind.Invocation)).Target);
    }

    // ------------------------------------------------------------------ keeping alive and ending

    [Fact]
    public async Task TheClientPingsTheHubAtItsInterval()
    {
        await ConnectAsync("/chat", new SignalRConnectOptions { KeepAliveInterval = TimeSpan.FromMilliseconds(30) });
        await WaitForAsync(() => Events(SignalREventKind.PingSent).Count >= 3, "three pings sent");
    }

    /// <summary>
    /// The hub looks once a second whether a ping is due, however short its interval, so the timeout leaves room for several that
    /// come late: with two seconds, one stall of the machine lost the connection. Six pings outlast the timeout, which only they
    /// keep from running out.
    /// </summary>
    [Fact]
    public async Task TheHubsPingsArriveAndKeepASilentConnectionAlive()
    {
        await using var host = await SignalRTestHost.StartAsync(keepAlive: TimeSpan.FromMilliseconds(50));
        var session = await ConnectAsync("/chat", new SignalRConnectOptions { ServerTimeout = TimeSpan.FromSeconds(5) }, host: host);

        await WaitForAsync(() => Events(SignalREventKind.Ping).Count >= 6 || !session.IsOpen, "six pings from the hub");
        Assert.True(session.IsOpen, session.Ending);
    }

    [Fact]
    public async Task AHubThatSaysNothingForTheServerTimeoutCountsAsLost()
    {
        var session = await ConnectAsync("/chat", new SignalRConnectOptions { ServerTimeout = TimeSpan.FromMilliseconds(300), KeepAliveInterval = TimeSpan.Zero });

        await session.Completion.WaitAsync(Deadline);
        Assert.Equal("The connection was lost: nothing came from the hub for 0.3 seconds.", session.Ending.Replace(',', '.'));
        Assert.False(session.IsOpen);
        Assert.Contains(Events(SignalREventKind.Status), item => item.Text.StartsWith("The connection was lost: nothing came", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AHubThatClosesWithAnErrorGivesItAsTheReason()
    {
        var session = await ConnectAsync("/reject");

        await session.Completion.WaitAsync(Deadline);
        var close = Assert.Single(Events(SignalREventKind.Close));
        Assert.StartsWith("The hub closed the connection: ", close.Text, StringComparison.Ordinal);
        Assert.Contains("Go away", close.Text, StringComparison.Ordinal);
        Assert.Equal(close.Text, session.Ending);
    }

    [Fact]
    public async Task TheHubsCloseMessageEndsTheConnectionAtOnceThoughTheSocketStaysOpen()
    {
        // The raw hub answers the invocation with a Close message and keeps the socket open; nothing else would end the session.
        lock (_host.Probe.RawFrames)
        {
            _host.Probe.RawFrames.Add(Framed("{}"));
            _host.Probe.RawReplies.Add(Framed("{\"type\":7,\"error\":\"Server is shutting down\",\"allowReconnect\":true}"));
        }
        var session = await ConnectAsync("/raw", new SignalRConnectOptions { SkipNegotiation = true, KeepAliveInterval = TimeSpan.Zero, ServerTimeout = TimeSpan.FromMinutes(10) });
        using var timeout = new CancellationTokenSource(Deadline);
        var pending = await session.InvokeAsync("Hello", Arguments("[\"x\", 1]"), SignalRInvokeMode.WaitForResult, timeout.Token);

        await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        var completion = await pending.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("The connection ended before the hub answered.", completion.Error);
        Assert.Equal("The hub closed the connection: Server is shutting down It allows reconnecting.", session.Ending);
        Assert.False(session.IsOpen);
        Assert.Single(Events(SignalREventKind.Close));
    }

    [Fact]
    public async Task ALongStreamKeepsOnlyItsNewestItemsButCountsThemAll()
    {
        var session = await ConnectAsync("/chat");
        using var timeout = new CancellationTokenSource(Deadline);
        var count = SignalRInvocation.MaxKeptItems + 500;
        var stream = await session.InvokeAsync("Count", Arguments("[" + count + "]"), SignalRInvokeMode.Stream, timeout.Token);
        Assert.True((await stream.Completion.WaitAsync(Deadline)).Succeeded);

        Assert.Equal(SignalRInvocation.MaxKeptItems, stream.Items.Count);
        Assert.Equal(501, stream.Items[0].GetInt32());
        Assert.Equal(count, stream.Items[^1].GetInt32());
        Assert.Equal(count, stream.ItemCount);
    }

    [Fact]
    public async Task ClosingEndsTheConnectionAndWhatWaitedOnIt()
    {
        var session = await ConnectAsync("/chat");
        using var timeout = new CancellationTokenSource(Deadline);
        var hanging = await session.InvokeAsync("Hang", Arguments("[]"), SignalRInvokeMode.WaitForResult, timeout.Token);

        await session.CloseAsync();

        Assert.Equal("Disconnected", session.Ending);
        var completion = await hanging.Completion.WaitAsync(Deadline);
        Assert.Equal("The connection ended before the hub answered.", completion.Error);
        await Assert.ThrowsAsync<ApiRequestException>(() => session.InvokeAsync("Hello", Arguments("[\"x\", 1]"), SignalRInvokeMode.WaitForResult, timeout.Token));
    }

    [Fact]
    public async Task AnInvocationNeedsAMethodName()
    {
        var session = await ConnectAsync("/chat");
        using var timeout = new CancellationTokenSource(Deadline);
        var exception = await Assert.ThrowsAsync<ApiRequestException>(() => session.InvokeAsync("  ", Arguments("[]"), SignalRInvokeMode.WaitForResult, timeout.Token));
        Assert.Equal("Name the hub method to invoke.", exception.Message);
    }
}
