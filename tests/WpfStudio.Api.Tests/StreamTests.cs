using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Streams;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Tests;

/// <summary>Server-sent events read as they arrive, the bounded log they go into, and WebSocket requests.</summary>
public sealed class StreamTests
{
    private static List<SseEvent> Parse(params string[] pieces)
    {
        var parser = new SseParser();
        var events = new List<SseEvent>();
        foreach (var piece in pieces) events.AddRange(parser.Feed(piece));
        parser.Complete();
        return events;
    }

    [Fact]
    public void DataLinesAreJoinedAndTheEventTypeAndIdAreKept()
    {
        var events = Parse("event: update\nid: 7\ndata: {\"a\":1,\ndata:  \"b\":2}\n\ndata: plain\n\n");
        Assert.Equal(2, events.Count);
        Assert.Equal(("update", "7", "{\"a\":1,\n \"b\":2}"), (events[0].Event, events[0].Id, events[0].Data));
        // The id stays until another sets it, and an unnamed event is a message.
        Assert.Equal(("message", "7", "plain"), (events[1].Event, events[1].Id, events[1].Data));
    }

    [Fact]
    public void CommentsRetryAndEmptyEventsAreHandledAsTheStandardSays()
    {
        var parser = new SseParser();
        var events = parser.Feed(": keep-alive\n:another\nretry: 2500\n\nevent: nothing\n\nretry: soon\ndata\n\n").ToList();
        Assert.Equal(2, parser.Comments);
        Assert.Equal(TimeSpan.FromMilliseconds(2500), parser.Retry);
        // An event without data is not dispatched; "data" with no colon is an empty data line, which is.
        var only = Assert.Single(events);
        Assert.Equal(("message", ""), (only.Event, only.Data));
    }

    [Fact]
    public void AnyLineEndingWorksEvenWhenCutBetweenPieces()
    {
        var events = Parse("\uFEFFdata: one\r", "\n\r", "\ndata: two\r\rdata: three\n", "\n");
        Assert.Equal(["one", "two", "three"], events.Select(item => item.Data));
    }

    [Fact]
    public void AnEventCutAnywhereArrivesWholeAndAnUnfinishedOneIsDropped()
    {
        const string stream = "id: 1\nevent: tick\ndata: hello world\n\n";
        for (var cut = 1; cut < stream.Length; cut++)
        {
            var events = Parse(stream[..cut], stream[cut..]);
            Assert.Equal(("tick", "1", "hello world"), (Assert.Single(events).Event, events[0].Id, events[0].Data));
        }
        Assert.Empty(Parse("data: never finished\n"));
    }

    [Fact]
    public async Task ABodyReadInSmallPiecesKeepsCharactersCutBetweenThem()
    {
        var bytes = Encoding.UTF8.GetBytes("data: héllo — ✓\r\n\r\ndata: second\r\n\r\n");
        await using var stream = new TricklingStream(bytes, 1);
        var events = new List<SseEvent>();
        await foreach (var item in SseReader.ReadAsync(stream)) events.Add(item);
        Assert.Equal(["héllo — ✓", "second"], events.Select(item => item.Data));
    }

    [Fact]
    public void TheLogKeepsTheNewestAndCountsWhatItDropped()
    {
        var log = new StreamLog<int>(3);
        for (var i = 1; i <= 5; i++) log.Add(i, out _);
        Assert.Equal([3, 4, 5], log.Items());
        Assert.Equal((3, 5L, 2L), (log.Count, log.Total, log.Dropped));
        Assert.True(log.Add(6, out var removed));
        Assert.Equal(3, removed);
        log.Clear();
        Assert.Empty(log.Items());
        Assert.True(StreamFilter.Matches("ORDER created", "order.created", "{\"id\":1}"));
        Assert.False(StreamFilter.Matches("order deleted", "order.created"));
        Assert.True(StreamFilter.Matches("  ", "anything"));
    }

    [Fact]
    public async Task AnEventStreamIsHandedOverAsItArrivesInsteadOfBeingRead()
    {
        await using var server = new TestServer((_, _) => "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\nevent: a\ndata: 1\n\ndata: 2\n\n");
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var events = new List<SseEvent>();
        var response = await sender.SendAsync(new ApiRequest { Url = server.Address + "/events", Settings = new RequestSettings { TimeoutSeconds = 30 } }, null, null,
            async (head, stream, cancellationToken) =>
            {
                Assert.Equal(200, head.StatusCode);
                await foreach (var item in SseReader.ReadAsync(stream, cancellationToken: cancellationToken)) events.Add(item);
            }, CancellationToken.None);

        Assert.Equal("text/event-stream", response.MediaType);
        Assert.Empty(response.Body);
        Assert.Equal(["1", "2"], events.Select(item => item.Data));
        Assert.Equal("a", events[0].Event);
    }

    [Fact]
    public void AWebSocketRequestIsPreparedFromItsSections()
    {
        var collection = new ApiCollection { Variables = [new KeyValue("host", "chat.example.com"), new KeyValue("token", "t0k") { Secret = true }] };
        var request = new ApiRequest
        {
            Url = "wss://{{host}}/rooms/{room}",
            PathParameters = [new KeyValue("room", "lobby")],
            Query = [new KeyValue("v", "2")],
            Headers = [new KeyValue("X-Client", "studio"), new KeyValue("Sec-WebSocket-Protocol", "chat, superchat")],
            Auth = new ApiAuth { Kind = AuthKind.Bearer, Token = "{{token}}" },
            BodyMode = BodyMode.Json,
            Body = "{}",
        };
        var target = WebSocketSession.Prepare(request, collection, new VariableResolver(collection.Variables));

        Assert.Equal("wss://chat.example.com/rooms/lobby?v=2", target.Address.ToString());
        Assert.Equal(["chat", "superchat"], target.SubProtocols);
        Assert.Contains(new KeyValuePair<string, string>("Authorization", "Bearer t0k"), target.Headers);
        Assert.Contains(new KeyValuePair<string, string>("X-Client", "studio"), target.Headers);
        Assert.DoesNotContain(target.Headers, header => header.Key == "Sec-WebSocket-Protocol");
        Assert.Contains(target.Warnings, warning => warning.Contains("no body", StringComparison.Ordinal));
        Assert.True(WebSocketSession.IsWebSocketAddress("  WS://localhost:5000"));
        Assert.False(WebSocketSession.IsWebSocketAddress("https://localhost"));
        Assert.Throws<ApiRequestException>(() => WebSocketSession.Prepare(new ApiRequest { Url = "https://example.com" }, null, VariableResolver.Empty));
    }

    [Fact]
    public async Task AWebSocketSessionSendsReceivesAndReportsTheServerClosing()
    {
        await using var server = new EchoServer();
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var messages = new List<WebSocketMessage>();
        var gate = new Lock();
        void Report(WebSocketMessage message)
        {
            lock (gate) messages.Add(message);
        }
        var request = new ApiRequest
        {
            Url = "ws://127.0.0.1:" + server.Port + "/echo",
            Headers = [new KeyValue("Sec-WebSocket-Protocol", "chat")],
            Auth = new ApiAuth { Kind = AuthKind.ApiKey, KeyName = "X-Api-Key", KeyValue = "k1" },
            Settings = new RequestSettings { TimeoutSeconds = 30 },
        };

        await using var session = await sender.ConnectWebSocketAsync(request, null, null, Report, CancellationToken.None);
        Assert.Equal("chat", session.SubProtocol);
        Assert.Equal("k1", await server.ApiKey.Task.WaitAsync(TimeSpan.FromSeconds(30)));
        await session.SendTextAsync("hello", CancellationToken.None);
        await session.SendTextAsync("bye", CancellationToken.None);
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(30));

        List<WebSocketMessage> seen;
        lock (gate) seen = [.. messages];
        Assert.Equal(WebSocketDirection.Status, seen[0].Direction);
        Assert.Contains(seen, message => message is { Direction: WebSocketDirection.Sent, Text: "hello", Size: 5 });
        Assert.Contains(seen, message => message is { Direction: WebSocketDirection.Received, Text: "echo: hello" });
        Assert.Contains(seen, message => message.Direction == WebSocketDirection.Status && message.Text.Contains("Closed by the server", StringComparison.Ordinal) && message.Text.Contains("done", StringComparison.Ordinal));
        await Assert.ThrowsAsync<ApiRequestException>(() => session.SendTextAsync("late", CancellationToken.None));
        Assert.StartsWith("Closed by the server", session.Ending, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStreamCutOffAfterItsFirstEventFailsWhileBeingRead()
    {
        // Chunked, and the connection closes before the last chunk: the headers and an event arrived, then the server went away.
        await using var server = new TestServer((_, _) => "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n9\r\ndata: 1\n\n\r\n");
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var events = new List<SseEvent>();
        var failure = await Assert.ThrowsAnyAsync<IOException>(() => sender.SendAsync(new ApiRequest { Url = server.Address + "/events", Settings = new RequestSettings { TimeoutSeconds = 30 } }, null, null,
            async (_, stream, cancellationToken) =>
            {
                await foreach (var item in SseReader.ReadAsync(stream, cancellationToken: cancellationToken)) events.Add(item);
            }, CancellationToken.None));

        Assert.Equal("1", Assert.Single(events).Data);
        Assert.NotEmpty(failure.Message);
    }

    [Fact]
    public void AStreamThatStartsKeepsWhatItSentBeforeTheUiLearntOfIt()
    {
        var inbox = new StreamInbox<string>();
        var first = inbox.Begin();
        inbox.Post(first, "old");

        // The reading side starts the next stream and posts three events before the UI runs at all.
        var second = inbox.Begin();
        inbox.Post(second, "1");
        inbox.Post(second, "2");
        inbox.Post(second, "3");
        inbox.Post(first, "late from the old stream");

        Assert.Equal(["1", "2", "3"], inbox.Take());
        Assert.True(inbox.IsEmpty);

        // Letting go, as closing the tab does, drops what is still queued.
        inbox.Post(second, "4");
        inbox.Begin();
        Assert.Empty(inbox.Take());
    }

    [Fact]
    public async Task EntriesPostedWhileTheyAreTakenAreNeitherLostNorRepeated()
    {
        var inbox = new StreamInbox<int>();
        var generation = inbox.Begin();
        var posting = Task.Run(() =>
        {
            for (var i = 0; i < 20_000; i++) inbox.Post(generation, i);
        });
        var taken = new List<int>();
        while (!posting.IsCompleted) taken.AddRange(inbox.Take());
        await posting;
        taken.AddRange(inbox.Take());

        Assert.Equal(Enumerable.Range(0, 20_000), taken);
    }

    /// <summary>Hands out a body a few bytes at a time, as a slow network does.</summary>
    private sealed class TricklingStream(byte[] bytes, int step) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => base.ReadAsync(buffer[..Math.Min(step, buffer.Length)], cancellationToken);
    }

    /// <summary>A one-connection WebSocket server on the loopback interface: it echoes text and closes when told "bye".</summary>
    private sealed class EchoServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Task _serving;

        public EchoServer()
        {
            _listener.Start();
            _serving = ServeAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public TaskCompletionSource<string?> ApiKey { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private async Task ServeAsync()
        {
            using var client = await _listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var head = new StringBuilder();
            var one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal) && await stream.ReadAsync(one) == 1) head.Append((char)one[0]);
            var headers = head.ToString().Split("\r\n").Skip(1).Where(line => line.Contains(':', StringComparison.Ordinal))
                .ToDictionary(line => line[..line.IndexOf(':', StringComparison.Ordinal)].Trim(), line => line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim(), StringComparer.OrdinalIgnoreCase);
            ApiKey.TrySetResult(headers.GetValueOrDefault("X-Api-Key"));
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(headers["Sec-WebSocket-Key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\nSec-WebSocket-Protocol: chat\r\n\r\n"));
            using var socket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, SubProtocol = "chat" });
            var buffer = new byte[4096];
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close) break;
                var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                if (text == "bye")
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
                    break;
                }
                await socket.SendAsync(Encoding.UTF8.GetBytes("echo: " + text), WebSocketMessageType.Text, true, CancellationToken.None);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            try
            {
                await _serving.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException or WebSocketException or TimeoutException or IOException) { }
        }
    }
}
