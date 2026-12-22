using System.Collections.Concurrent;
using System.Net;
using Google.Protobuf;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WpfStudio.Api.Tests.Grpc.Proto;
using GrpcCore = global::Grpc.Core;

namespace WpfStudio.Api.Tests.Grpc;

/// <summary>
/// The Orders service on Kestrel, plain-text HTTP/2 on a loopback port the system chooses, with server reflection.
/// What the service saw is recorded so tests can check it on the server side.
/// </summary>
internal sealed class GrpcTestServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private GrpcTestServer(WebApplication app, GrpcServerLog log)
    {
        _app = app;
        Log = log;
    }

    public GrpcServerLog Log { get; }
    public string Address { get; private set; } = "";

    public static async Task<GrpcTestServer> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        var log = new GrpcServerLog();
        builder.Services.AddSingleton(log);
        builder.Services.AddGrpc();
        builder.Services.AddGrpcReflection();
        var app = builder.Build();
        app.MapGrpcService<OrdersService>();
        app.MapGrpcReflectionService();
        await app.StartAsync();
        var server = new GrpcTestServer(app, log);
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        server.Address = address.Replace("[::1]", "127.0.0.1", StringComparison.Ordinal);
        return server;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

/// <summary>What the service saw: metadata, and calls it saw cancelled.</summary>
internal sealed class GrpcServerLog
{
    public ConcurrentQueue<(string Key, string Value)> Metadata { get; } = new();
    public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public DateTime? Deadline { get; set; }
}

internal sealed class OrdersService(GrpcServerLog log) : Orders.OrdersBase
{
    public override Task<Order> GetOrder(GetOrderRequest request, GrpcCore.ServerCallContext context) =>
        Task.FromResult(new Order { Id = request.Id, CustomerName = "Ada", Status = Status.Open, Lines = { new Line { Sku = "A-1", Quantity = 2, Price = 9.5 } } });

    public override async Task<Order> Echo(Order request, GrpcCore.ServerCallContext context)
    {
        foreach (var entry in context.RequestHeaders) log.Metadata.Enqueue((entry.Key, entry.IsBinary ? Convert.ToBase64String(entry.ValueBytes) : entry.Value));
        var echo = context.RequestHeaders.GetValue("x-echo");
        if (echo is not null)
        {
            await context.WriteResponseHeadersAsync(new GrpcCore.Metadata { { "x-echo-header", echo } });
            context.ResponseTrailers.Add("x-echo-trailer", echo);
        }
        return request;
    }

    public override Task<Order> Fail(FailRequest request, GrpcCore.ServerCallContext context) =>
        throw new GrpcCore.RpcException(new GrpcCore.Status((GrpcCore.StatusCode)request.Code, request.Message));

    public override async Task Watch(WatchRequest request, GrpcCore.IServerStreamWriter<Order> responseStream, GrpcCore.ServerCallContext context)
    {
        for (var i = 1; i <= request.Count; i++) await responseStream.WriteAsync(new Order { Id = i, CustomerName = "Order " + i });
        if (!request.Hold) return;
        try
        {
            await Task.Delay(Timeout.Infinite, context.CancellationToken);
        }
        catch (OperationCanceledException)
        {
            log.Cancelled.TrySetResult();
        }
    }

    public override async Task<Order> Slow(GetOrderRequest request, GrpcCore.ServerCallContext context)
    {
        // The server reads grpc-timeout into the call's deadline.
        if (context.Deadline != DateTime.MaxValue) log.Deadline = context.Deadline;
        try
        {
            await Task.Delay(Timeout.Infinite, context.CancellationToken);
        }
        catch (OperationCanceledException)
        {
            log.Cancelled.TrySetResult();
        }
        return new Order();
    }

    public override async Task<BigReply> Big(BigRequest request, GrpcCore.ServerCallContext context)
    {
        // Grpc.AspNetCore compresses this call's reply when asked through this header.
        if (request.Gzip) await context.WriteResponseHeadersAsync(new GrpcCore.Metadata { { "grpc-internal-encoding-request", "gzip" } });
        var data = new byte[request.Size];
        for (var i = 0; i < data.Length; i++) data[i] = (byte)(i % 7);
        return new BigReply { Data = ByteString.CopyFrom(data) };
    }
}
