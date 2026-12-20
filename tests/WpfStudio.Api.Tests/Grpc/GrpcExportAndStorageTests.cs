using WpfStudio.Api.Grpc;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Storage;

namespace WpfStudio.Api.Tests.Grpc;

/// <summary>Copy as grpcurl, and a gRPC request saved with its collection and read back.</summary>
public sealed class GrpcExportAndStorageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wpfstudio-grpc-store-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { }
    }

    private static ApiRequest Request(string url) => new()
    {
        Url = url,
        BodyMode = BodyMode.Grpc,
        Body = """{"id":"{{orderId}}"}""",
        Headers = [new KeyValue("x-tenant", "north")],
        Grpc = new GrpcRequestSettings { ProtoFiles = [Path.Combine("/protos", "shop", "orders.proto")], ImportFolders = ["/protos"], Service = "shop.Orders", Method = "GetOrder", DeadlineSeconds = 2.5 },
    };

    [Fact]
    public void GrpcurlGetsTheProtoFilesMetadataMessageAndAddress()
    {
        var environment = new ApiEnvironment { Variables = [new KeyValue("orderId", "7")] };
        var command = GrpcurlExporter.Export(Request("http://localhost:5000"), null, environment);
        Assert.Contains("-plaintext", command, StringComparison.Ordinal);
        Assert.Contains("-import-path '/protos'", command, StringComparison.Ordinal);
        Assert.Contains("-proto 'shop/orders.proto'", command, StringComparison.Ordinal);
        Assert.Contains("-H 'x-tenant: north'", command, StringComparison.Ordinal);
        Assert.Contains("-max-time 2.5", command, StringComparison.Ordinal);
        Assert.Contains("""-d '{"id":"7"}'""", command, StringComparison.Ordinal);
        Assert.EndsWith("localhost:5000 'shop.Orders/GetOrder'", command, StringComparison.Ordinal);
    }

    [Fact]
    public void GrpcurlOverTlsUsesPort443AndReflectionNeedsNoProtoFiles()
    {
        var request = Request("https://api.example.com");
        request.Grpc!.UseReflection = true;
        request.Settings.VerifyCertificates = false;
        var command = GrpcurlExporter.Export(request, null, null, CurlShell.Cmd);
        Assert.Contains("-insecure", command, StringComparison.Ordinal);
        Assert.DoesNotContain("-proto", command, StringComparison.Ordinal);
        Assert.Contains("api.example.com:443", command, StringComparison.Ordinal);
        Assert.Contains(" ^\n  ", command, StringComparison.Ordinal);
    }

    [Fact]
    public void GrpcurlLeavesSecretsOutWhenAsked()
    {
        var token = TestSecrets.Make("token");
        var request = Request("https://api.example.com");
        request.Auth = new ApiAuth { Kind = AuthKind.Bearer, Token = token };
        var environment = new ApiEnvironment { Variables = [new KeyValue("orderId", "7") { Secret = true }] };
        var command = GrpcurlExporter.Export(request, null, environment, includeSecrets: false);
        Assert.DoesNotContain(token, command, StringComparison.Ordinal);
        Assert.Contains("{{orderId}}", command, StringComparison.Ordinal);
        Assert.Contains(token, GrpcurlExporter.Export(request, null, environment), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASavedRequestComesBackWithItsMethodAndProtoPathsRelativeInTheFile()
    {
        var store = new ApiStore(_folder, PlainSecretProtector.Instance);
        var inside = Path.Combine(_folder, "collections", "protos", "orders.proto");
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere", "other.proto");
        var request = Request("https://localhost:5001");
        request.Grpc!.ProtoFiles = [inside, outside];
        request.Grpc.ImportFolders = [];
        var collection = new ApiCollection { Name = "Shop", Requests = [request] };
        await store.SaveCollectionAsync(collection);

        var text = await File.ReadAllTextAsync(Path.Combine(_folder, "collections", collection.Id + ".json"));
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(Path.Combine("protos", "orders.proto")), text, StringComparison.Ordinal);
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(outside), text, StringComparison.Ordinal);
        // The collection in memory keeps full paths.
        Assert.Equal(inside, collection.Requests[0].Grpc!.ProtoFiles[0]);

        var loaded = Assert.Single(await new ApiStore(_folder, PlainSecretProtector.Instance).LoadCollectionsAsync());
        var back = Assert.Single(loaded.Requests);
        Assert.Equal(BodyMode.Grpc, back.BodyMode);
        Assert.Equal(("shop.Orders", "GetOrder", 2.5), (back.Grpc!.Service, back.Grpc.Method, back.Grpc.DeadlineSeconds));
        Assert.Equal([inside, outside], back.Grpc.ProtoFiles);
    }

    [Fact]
    public void ARequestWithoutGrpcStaysAsOlderFilesHadIt()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new ApiRequest(), ApiJson.Options);
        Assert.DoesNotContain("grpc", json, StringComparison.OrdinalIgnoreCase);
    }
}
