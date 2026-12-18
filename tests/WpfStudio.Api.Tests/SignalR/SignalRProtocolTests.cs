using System.Text;
using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Streams;

namespace WpfStudio.Api.Tests.SignalR;

/// <summary>The hub protocol without a server: framing, reading and writing messages, negotiation, and what a request keeps.</summary>
public sealed class SignalRProtocolTests
{
    private const char Separator = '\u001e';

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static List<string> Feed(SignalRFramer framer, params byte[][] chunks) =>
        chunks.SelectMany(chunk => framer.Push(chunk)).Select(message => Encoding.UTF8.GetString(message)).ToList();

    // ------------------------------------------------------------------ framing

    [Fact]
    public void TwoMessagesCutAtEveryPlaceInTwoReadsArriveWhole()
    {
        var stream = Bytes("{\"type\":6}" + Separator + "{\"type\":1,\"target\":\"a\",\"arguments\":[]}" + Separator);
        for (var cut = 0; cut <= stream.Length; cut++)
        {
            var messages = Feed(new SignalRFramer(), stream[..cut], stream[cut..]);
            Assert.Equal(["{\"type\":6}", "{\"type\":1,\"target\":\"a\",\"arguments\":[]}"], messages);
        }
    }

    [Fact]
    public void TwoMessagesCutAtEveryPairOfPlacesInThreeReadsArriveWhole()
    {
        var stream = Bytes("{\"a\":1}" + Separator + "{\"b\":2}" + Separator);
        for (var first = 0; first <= stream.Length; first++)
            for (var second = first; second <= stream.Length; second++)
            {
                var framer = new SignalRFramer();
                Assert.Equal(["{\"a\":1}", "{\"b\":2}"], Feed(framer, stream[..first], stream[first..second], stream[second..]));
                Assert.Equal(0, framer.Pending);
            }
    }

    [Fact]
    public void SeveralMessagesInOneReadComeOutInOrder()
    {
        var messages = Feed(new SignalRFramer(), Bytes("{\"n\":1}" + Separator + "{\"n\":2}" + Separator + "{\"n\":3}" + Separator + "{\"n\":"));
        Assert.Equal(["{\"n\":1}", "{\"n\":2}", "{\"n\":3}"], messages);
    }

    [Fact]
    public void AnEmptyReadAndEmptyMessagesChangeNothing()
    {
        var framer = new SignalRFramer();
        Assert.Empty(framer.Push([]));
        Assert.Equal(["{\"x\":1}"], Feed(framer, Bytes("{\"x\""), [], Bytes(":1}" + Separator + Separator + Separator)));
        Assert.Equal(0, framer.Pending);
    }

    [Fact]
    public void AMessageOfOneMegabyteInSmallPiecesArrivesWhole()
    {
        var payload = new string('x', 1024 * 1024);
        var stream = Bytes("{\"type\":1,\"target\":\"big\",\"arguments\":[\"" + payload + "\"]}" + Separator);
        var framer = new SignalRFramer();
        var messages = new List<byte[]>();
        for (var offset = 0; offset < stream.Length; offset += 64 * 1024) messages.AddRange(framer.Push(stream.AsSpan(offset, Math.Min(64 * 1024, stream.Length - offset))));
        var message = SignalRProtocol.Parse(Assert.Single(messages));
        Assert.Equal(payload, message.Arguments!.Value[0].GetString());
    }

    [Fact]
    public void AMessageOverTheLimitIsLetGoAndTheNextIsRead()
    {
        var framer = new SignalRFramer(maxMessageBytes: 16);
        var messages = Feed(framer, Bytes("{\"long\":\"0123456789"), Bytes("0123456789\"}" + Separator + "{\"ok\":1}" + Separator));
        Assert.Equal(["{\"ok\":1}"], messages);
        Assert.Equal(1, framer.Dropped);
    }

    [Fact]
    public void ACharacterCutBetweenTwoReadsIsKeptWhole()
    {
        var stream = Bytes("[\"héllo ✓ 😀\"]" + Separator);
        for (var cut = 0; cut <= stream.Length; cut++)
            Assert.Equal(["[\"héllo ✓ 😀\"]"], Feed(new SignalRFramer(), stream[..cut], stream[cut..]));
    }

    [Fact]
    public void InvalidJsonInOneMessageDoesNotLoseTheNext()
    {
        var messages = new SignalRFramer().Push(Bytes("{not json" + Separator + "{\"type\":6}" + Separator));
        Assert.Equal(2, messages.Count);
        Assert.ThrowsAny<JsonException>(() => SignalRProtocol.Parse(messages[0]));
        Assert.Equal(SignalRMessageType.Ping, SignalRProtocol.Parse(messages[1]).Type);
    }

    // ------------------------------------------------------------------ messages

    [Fact]
    public void EveryMessageTypeTheHubSendsIsRead()
    {
        var invocation = SignalRProtocol.Parse(Bytes("{\"type\":1,\"invocationId\":\"4\",\"target\":\"Receive\",\"arguments\":[\"hi\",3]}"));
        Assert.Equal((SignalRMessageType.Invocation, "4", "Receive"), (invocation.Type, invocation.InvocationId, invocation.Target));
        Assert.Equal(2, invocation.Arguments!.Value.GetArrayLength());

        var item = SignalRProtocol.Parse(Bytes("{\"type\":2,\"invocationId\":\"7\",\"item\":{\"n\":1}}"));
        Assert.Equal((SignalRMessageType.StreamItem, "7", 1), (item.Type, item.InvocationId, item.Item!.Value.GetProperty("n").GetInt32()));

        var result = SignalRProtocol.Parse(Bytes("{\"type\":3,\"invocationId\":\"1\",\"result\":null}"));
        Assert.True(result.HasResult);
        Assert.Equal(JsonValueKind.Null, result.Item!.Value.ValueKind);

        var bare = SignalRProtocol.Parse(Bytes("{\"type\":3,\"invocationId\":\"2\"}"));
        Assert.False(bare.HasResult);

        var error = SignalRProtocol.Parse(Bytes("{\"type\":3,\"invocationId\":\"3\",\"error\":\"Boom\"}"));
        Assert.Equal("Boom", error.Error);

        Assert.Equal(SignalRMessageType.Ping, SignalRProtocol.Parse(Bytes("{\"type\":6}")).Type);

        var close = SignalRProtocol.Parse(Bytes("{\"type\":7,\"error\":\"Server is restarting\",\"allowReconnect\":true}"));
        Assert.Equal((SignalRMessageType.Close, "Server is restarting", true), (close.Type, close.Error, close.AllowReconnect));
    }

    [Fact]
    public void MessagesThatAreNotHubMessagesAreRefused()
    {
        Assert.ThrowsAny<JsonException>(() => SignalRProtocol.Parse(Bytes("[1,2]")));
        Assert.ThrowsAny<JsonException>(() => SignalRProtocol.Parse(Bytes("{\"target\":\"x\"}")));
        Assert.ThrowsAny<JsonException>(() => SignalRProtocol.Parse(Bytes("{\"type\":42}")));
    }

    [Fact]
    public void TheClientsMessagesAreWrittenAsTheProtocolSays()
    {
        Assert.True(SignalRProtocol.TryReadArguments("[\"hello\", 3]", out var arguments, out _));
        Assert.Equal("{\"type\":1,\"invocationId\":\"5\",\"target\":\"Send\",\"arguments\":[\"hello\",3]}", SignalRProtocol.TextOf(SignalRProtocol.Invocation("5", "Send", arguments)));
        Assert.Equal("{\"type\":1,\"target\":\"Send\",\"arguments\":[\"hello\",3]}", SignalRProtocol.TextOf(SignalRProtocol.Invocation(null, "Send", arguments)));
        Assert.Equal("{\"type\":4,\"invocationId\":\"6\",\"target\":\"Count\",\"arguments\":[\"hello\",3]}", SignalRProtocol.TextOf(SignalRProtocol.Invocation("6", "Count", arguments, stream: true)));
        Assert.Equal("{\"type\":5,\"invocationId\":\"6\"}", SignalRProtocol.TextOf(SignalRProtocol.CancelInvocation("6")));
        Assert.Equal("{\"type\":6}", SignalRProtocol.TextOf(SignalRProtocol.Ping()));
        var handshake = SignalRProtocol.Handshake();
        Assert.Equal(0x1E, handshake[^1]);
        Assert.Equal("{\"protocol\":\"json\",\"version\":1}", SignalRProtocol.TextOf(handshake));
    }

    [Fact]
    public void TheHandshakeReplyIsAcceptedOrItsErrorGiven()
    {
        Assert.Null(SignalRProtocol.ReadHandshakeReply(Bytes("{}")));
        Assert.Equal("Requested protocol 'json' is not available.", SignalRProtocol.ReadHandshakeReply(Bytes("{\"error\":\"Requested protocol 'json' is not available.\"}")));
        Assert.StartsWith("The hub's reply to the handshake is not JSON", SignalRProtocol.ReadHandshakeReply(Bytes("HTTP/1.1 400")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", true, "")]
    [InlineData("  ", true, "")]
    [InlineData("[1, \"two\", {\"three\": 3}]", true, "")]
    [InlineData("{\"a\": 1}", false, "Arguments are a JSON array")]
    [InlineData("[1, ", false, "Not valid JSON")]
    [InlineData("hello", false, "Not valid JSON")]
    public void ArgumentsMustBeAJsonArray(string text, bool valid, string error)
    {
        Assert.Equal(valid, SignalRProtocol.TryReadArguments(text, out var arguments, out var message));
        Assert.StartsWith(error, message, StringComparison.Ordinal);
        if (valid) Assert.Equal(JsonValueKind.Array, arguments.ValueKind);
    }

    // ------------------------------------------------------------------ negotiation

    [Fact]
    public void ANegotiateResponseGivesTheTokenToConnectWithAndTheTransports()
    {
        var version1 = SignalRNegotiation.Parse("{\"negotiateVersion\":1,\"connectionId\":\"abc\",\"connectionToken\":\"def\",\"availableTransports\":[{\"transport\":\"WebSockets\",\"transferFormats\":[\"Text\",\"Binary\"]},{\"transport\":\"LongPolling\",\"transferFormats\":[\"Text\"]}]}");
        Assert.Equal("def", version1.Id);
        Assert.True(version1.OffersWebSockets);
        Assert.Equal("WebSockets and Long Polling", version1.DescribeTransports());

        var version0 = SignalRNegotiation.Parse("{\"connectionId\":\"abc\",\"availableTransports\":[{\"transport\":\"ServerSentEvents\"},{\"transport\":\"LongPolling\"},{\"transport\":\"Custom\"}]}");
        Assert.Equal("abc", version0.Id);
        Assert.False(version0.OffersWebSockets);
        Assert.Equal("Server-Sent Events, Long Polling and Custom", version0.DescribeTransports());
    }

    [Fact]
    public void ARedirectAndAnErrorAreRead()
    {
        var token = TestSecrets.Make("hub");
        var redirect = SignalRNegotiation.Parse("{\"url\":\"https://example.service.signalr.net/client/?hub=chat\",\"accessToken\":\"" + token + "\"}");
        Assert.True(redirect.IsRedirect);
        Assert.Equal(token, redirect.AccessToken);
        Assert.Equal("Negotiation was rejected.", SignalRNegotiation.Parse("{\"error\":\"Negotiation was rejected.\"}").Error);
        Assert.Throws<ApiRequestException>(() => SignalRNegotiation.Parse("<html>"));
    }

    [Theory]
    [InlineData("https://host/chat", "https://host/chat/negotiate")]
    [InlineData("https://host/chat/", "https://host/chat/negotiate")]
    [InlineData("https://host/client/?hub=chat", "https://host/client/negotiate?hub=chat")]
    [InlineData("{{baseUrl}}/hubs/news", "{{baseUrl}}/hubs/news/negotiate")]
    public void TheNegotiateAddressFollowsTheHubsPathAndKeepsItsQuery(string hub, string negotiate) => Assert.Equal(negotiate, SignalRNegotiation.NegotiateAddress(hub));

    [Fact]
    public void TheWebSocketAddressCarriesTheIdAndTokenAndTheLogLeavesTheTokenOut()
    {
        var token = TestSecrets.Make("hub") + "+/=";
        var address = SignalRNegotiation.WebSocketAddress(new Uri("https://example.com/client/?hub=chat"), "a b", token);
        Assert.Equal("wss", address.Scheme);
        Assert.Equal("?hub=chat&id=a%20b&access_token=" + Uri.EscapeDataString(token), address.Query);
        Assert.Equal("ws://localhost:5000/chat", SignalRNegotiation.WebSocketAddress(new Uri("http://localhost:5000/chat"), null, null).ToString());
        var masked = SignalRNegotiation.Masked(address);
        Assert.DoesNotContain(Uri.EscapeDataString(token), masked, StringComparison.Ordinal);
        Assert.EndsWith("access_token=…", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void AHubIsRecognisedByWhatItAnswersAPlainRequest()
    {
        Assert.True(SignalRNegotiation.LooksLikeHub(400, "Connection ID required"));
        Assert.True(SignalRNegotiation.LooksLikeHub(200, "{\"connectionId\":\"a\",\"availableTransports\":[]}"));
        Assert.False(SignalRNegotiation.LooksLikeHub(400, "Bad request"));
        Assert.False(SignalRNegotiation.LooksLikeHub(200, "{\"items\":[]}"));
        Assert.False(SignalRNegotiation.LooksLikeHub(500, "{\"availableTransports\":[]}"));
    }

    // ------------------------------------------------------------------ what a request keeps

    [Fact]
    public void HubSettingsTravelWithTheRequestsMessagesAndComeBack()
    {
        var hub = new SignalRRequestSettings { IsHub = true, SkipNegotiation = true, Methods = [new() { Name = "Send", Arguments = "[\"hi\"]" }] };
        var request = new ApiRequest { Url = "https://host/chat", Messages = [new SavedMessage { Name = "Hello", Text = "hi" }, hub.ToSavedMessage()] };

        var read = JsonSerializer.Deserialize<ApiRequest>(JsonSerializer.Serialize(request, ApiJson.Options), ApiJson.Options)!;
        var (messages, settings) = SignalRRequestSettings.Split(read.Messages);

        Assert.Equal("Hello", Assert.Single(messages).Name);
        Assert.NotNull(settings);
        Assert.True(settings.IsHub);
        Assert.True(settings.SkipNegotiation);
        Assert.Equal(("Send", "[\"hi\"]"), (settings.Methods[0].Name, settings.Methods[0].Arguments));
        Assert.Null(SignalRRequestSettings.Split([new SavedMessage { Name = "Plain" }]).Hub);
    }

    [Fact]
    public void RememberedMethodsAreNewestFirstWithoutRepeatsAndBounded()
    {
        var methods = new List<SignalRRememberedMethod>();
        SignalRRequestSettings.Remember(methods, "Send", "[1]");
        SignalRRequestSettings.Remember(methods, "Join", "[\"room\"]");
        SignalRRequestSettings.Remember(methods, " Send ", "[2]");
        SignalRRequestSettings.Remember(methods, "  ", "[3]");
        Assert.Equal([("Send", "[2]"), ("Join", "[\"room\"]")], methods.Select(method => (method.Name, method.Arguments)));

        for (var i = 0; i < 50; i++) SignalRRequestSettings.Remember(methods, "M" + i, "[]");
        Assert.Equal(SignalRRequestSettings.MaxMethods, methods.Count);
        Assert.Equal("M49", methods[0].Name);
    }
}
