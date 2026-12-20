using System.Text.Json.Nodes;
using WpfStudio.Api.Grpc;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Tests.Grpc;

/// <summary>Calls through <see cref="ApiSender"/> to a real gRPC server on Kestrel, plain-text HTTP/2 on loopback.</summary>
public sealed class GrpcTransportTests : IAsyncLifetime
{
    private GrpcTestServer _server = null!;
    private readonly ApiSender _sender = new(() => ProxyConfiguration.Direct);

    public async Task InitializeAsync() => _server = await GrpcTestServer.StartAsync();

    public async Task DisposeAsync()
    {
        _sender.Dispose();
        await _server.DisposeAsync();
    }

    private ApiRequest Request(string method, string body, double? deadline = null) => new()
    {
        Url = _server.Address,
        BodyMode = BodyMode.Grpc,
        Body = body,
        Grpc = new GrpcRequestSettings { ProtoFiles = [GrpcFixture.OrdersProto], Service = "shop.Orders", Method = method, DeadlineSeconds = deadline },
    };

    private Task<GrpcReply> SendAsync(ApiRequest request, Func<GrpcDecodedMessage, Task>? onMessage = null, CancellationToken cancellationToken = default) =>
        _sender.SendGrpcAsync(request, null, null, GrpcFixture.Set, onMessage, cancellationToken);

    [Fact]
    public async Task AUnaryCallReturnsItsMessageAsJsonAndStatusOk()
    {
        var reply = await SendAsync(Request("GetOrder", """{"id":"7"}"""));
        Assert.Equal("OK (0)", reply.Status.Text);
        var json = JsonNode.Parse(reply.Text)!;
        Assert.Equal("7", json["id"]!.GetValue<string>());
        Assert.Equal("STATUS_OPEN", json["status"]!.GetValue<string>());
        Assert.Equal(1, reply.MessageCount);
        Assert.Contains(reply.Trailers, trailer => trailer.Key == "grpc-status" && trailer.Value == "0");
        Assert.Equal("HTTP/2.0", reply.HttpVersion);
    }

    [Fact]
    public async Task VariablesAreFilledIntoTheAddressMetadataAndMessage()
    {
        var collection = new ApiCollection { Variables = [new KeyValue("host", _server.Address), new KeyValue("who", "Grace"), new KeyValue("tag", "v1")] };
        var request = Request("Echo", """{"customerName":"{{who}}"}""");
        request.Url = "{{host}}";
        request.Headers = [new KeyValue("x-echo", "{{tag}}")];
        var reply = await _sender.SendGrpcAsync(request, collection, null, GrpcFixture.Set, null, default);
        Assert.Equal("Grace", JsonNode.Parse(reply.Text)!["customerName"]!.GetValue<string>());
        Assert.Contains(reply.Headers, header => header.Key == "x-echo-header" && header.Value == "v1");
    }

    [Fact]
    public async Task AnErrorStatusComesWithItsMessagePercentDecoded()
    {
        var reply = await SendAsync(Request("Fail", """{"code":5,"message":"Order 7 was not found: 100% sure ✓"}"""));
        Assert.Equal("NOT_FOUND (5)", reply.Status.Text);
        Assert.Equal("Order 7 was not found: 100% sure ✓", reply.Status.Message);
        Assert.Equal(0, reply.MessageCount);
        var response = reply.ToApiResponse();
        Assert.Contains(response.Warnings, warning => warning.Contains("NOT_FOUND (5): Order 7", StringComparison.Ordinal));
        Assert.Contains(response.Headers, header => header.Key == "grpc-status" && header.Value == "5");
    }

    [Fact]
    public async Task MetadataReachesTheServerAndTrailersReachTheClient()
    {
        var request = Request("Echo", """{"id":"1"}""");
        var token = TestSecrets.Make("token");
        // Binary metadata travels as base64; the server sees the bytes.
        request.Headers = [new KeyValue("x-echo", "hello"), new KeyValue("x-data-bin", "AQID"), new KeyValue("x-off", "no", enabled: false)];
        request.Auth = new ApiAuth { Kind = AuthKind.Bearer, Token = token };
        var reply = await SendAsync(request);
        var seen = _server.Log.Metadata.ToList();
        Assert.Contains(("x-echo", "hello"), seen);
        Assert.Contains(("x-data-bin", "AQID"), seen);
        Assert.Contains(("authorization", "Bearer " + token), seen);
        Assert.DoesNotContain(seen, entry => entry.Key == "x-off");
        Assert.Contains(reply.Trailers, trailer => trailer.Key == "x-echo-trailer" && trailer.Value == "hello");
        Assert.Contains(reply.Headers, header => header.Key == "x-echo-header" && header.Value == "hello");
    }

    [Fact]
    public async Task AServerStreamHandsOverEachMessageAsItArrives()
    {
        var arrived = new List<string>();
        var reply = await SendAsync(Request("Watch", """{"count":3}"""), message =>
        {
            arrived.Add(message.Json!["customerName"]!.GetValue<string>());
            return Task.CompletedTask;
        });
        Assert.Equal(["Order 1", "Order 2", "Order 3"], arrived);
        Assert.True(reply.Status.IsOk);
        Assert.Equal(3, reply.MessageCount);
        Assert.Equal(3, JsonNode.Parse(reply.Text)!.AsArray().Count);
    }

    [Fact]
    public async Task ADeadlineThatPassesEndsTheCallWithDeadlineExceeded()
    {
        var reply = await SendAsync(Request("Slow", "{}", deadline: 1));
        Assert.Equal((int)GrpcStatusCode.DeadlineExceeded, reply.Status.Code);
        Assert.NotNull(_server.Log.Deadline);
        await _server.Log.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task CancellingAStreamStopsTheCallOnBothSides()
    {
        using var cancel = new CancellationTokenSource();
        var received = 0;
        var call = SendAsync(Request("Watch", """{"count":2,"hold":true}"""), _ =>
        {
            if (++received == 2) cancel.Cancel();
            return Task.CompletedTask;
        }, cancel.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.Equal(2, received);
        await _server.Log.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task AGzipReplyIsExpanded()
    {
        var reply = await SendAsync(Request("Big", """{"size":100000,"gzip":true}"""));
        Assert.True(reply.Status.IsOk, reply.Status.Message);
        Assert.Contains(reply.Headers, header => header.Key == "grpc-encoding" && header.Value == "gzip");
        // Compressed, far fewer bytes travelled than the message holds.
        Assert.True(reply.ReceivedBytes < 50_000, reply.ReceivedBytes + " bytes");
        Assert.Equal(100_000, Convert.FromBase64String(JsonNode.Parse(reply.Text)!["data"]!.GetValue<string>()).Length);
    }

    [Fact]
    public async Task AReplyLargerThanTheLimitStopsTheCallAndSaysSo()
    {
        _sender.GrpcMessageLimit = 64 * 1024;
        var reply = await SendAsync(Request("Big", """{"size":200000}"""));
        Assert.Equal((int)GrpcStatusCode.ResourceExhausted, reply.Status.Code);
        Assert.Contains("more than the limit of 64 KB", reply.Status.Message, StringComparison.Ordinal);
        var gzipped = await SendAsync(Request("Big", """{"size":200000,"gzip":true}"""));
        Assert.Equal((int)GrpcStatusCode.ResourceExhausted, gzipped.Status.Code);
    }

    [Fact]
    public async Task AMessageThatDoesNotFitIsRefusedBeforeSending()
    {
        var exception = await Assert.ThrowsAsync<ApiRequestException>(() => SendAsync(Request("GetOrder", """{"id":"seven"}""")));
        Assert.Contains("id ", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AClientStreamingMethodCannotBeCalledAndSaysWhy()
    {
        var exception = await Assert.ThrowsAsync<ApiRequestException>(() => SendAsync(Request("Upload", "{}")));
        Assert.Contains("cannot", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReflectionListsTheServicesAndReadsAMethodsMessages()
    {
        var request = Request("GetOrder", "{}");
        request.Grpc!.UseReflection = true;
        var set = await _sender.LoadGrpcDescriptorsAsync(request, null, null, default);
        Assert.Contains(set.Services, service => service.FullName == "shop.Orders");
        Assert.DoesNotContain(set.Services, service => service.FullName.StartsWith("grpc.reflection", StringComparison.Ordinal));
        var echo = set.FindMethod("shop.Orders", "Echo")!;
        Assert.Equal("shop.Order", echo.Input.FullName);
        Assert.Equal("shop.common.Money", echo.Input.FieldByName("total")!.MessageType!.FullName);
        // The reflected descriptors drive a call just as the files do.
        var reply = await _sender.SendGrpcAsync(Request("GetOrder", """{"id":"3"}"""), null, null, set, null, default);
        Assert.Equal("3", JsonNode.Parse(reply.Text)!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task TheCollectionRunnersSendCallsAndAdaptsTheReplyForTests()
    {
        var response = await _sender.SendAsync(Request("GetOrder", """{"id":"11"}"""), null, null, default);
        Assert.Equal(200, response.StatusCode);
        Assert.True(response.IsJson);
        Assert.Equal("11", JsonNode.Parse(response.Text)!["id"]!.GetValue<string>());
        Assert.Contains(response.Headers, header => header.Key == "grpc-status" && header.Value == "0");
    }

    [Fact]
    public async Task AnAddressWithNoServerSaysItCouldNotConnect()
    {
        var request = Request("GetOrder", "{}");
        request.Url = "http://127.0.0.1:1";
        var exception = await Assert.ThrowsAsync<ApiRequestException>(() => SendAsync(request));
        Assert.Contains("127.0.0.1:1", exception.Message, StringComparison.Ordinal);
    }
}
