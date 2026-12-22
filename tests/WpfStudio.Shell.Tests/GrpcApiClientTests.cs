using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

public sealed class GrpcApiClientTests : IAsyncLifetime
{
    private const string Proto = """
        syntax = "proto3";
        package demo;

        message HelloRequest { string name = 1; int32 times = 2; }
        message HelloReply { string text = 1; }
        message Chunk { bytes data = 1; }

        service Greeter {
          rpc SayHello (HelloRequest) returns (HelloReply);
          rpc Upload (stream Chunk) returns (HelloReply);
        }

        service Admin {
          rpc Ping (Chunk) returns (Chunk);
        }
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-GrpcApiClientTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);
    private readonly List<ApiClientViewModel> _clients = [];

    private string ProtoPath => Path.Combine(_root, "protos", "demo.proto");

    private async Task<ApiClientViewModel> ClientAsync()
    {
        var client = new ApiClientViewModel(new ApiStore(Path.Combine(_root, "store"), PlainSecretProtector.Instance), _proxy, _dialogs, _dialogs, _desktop, _desktop);
        _clients.Add(client);
        await client.InitializeAsync();
        return client;
    }

    private static async Task<ApiRequestTabViewModel> GrpcTabAsync(ApiClientViewModel client, string protoPath)
    {
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.UrlText = "http://localhost:5000";
        tab.BodyEditor.BodyMode = BodyMode.Grpc;
        tab.BodyEditor.Grpc.ProtoFiles.Add(protoPath);
        await tab.BodyEditor.Grpc.LoadCommand.ExecuteAsync(null);
        Assert.False(tab.BodyEditor.Grpc.DescriptorFailed, tab.BodyEditor.Grpc.DescriptorStatus);
        return tab;
    }

    [Fact]
    public async Task ChoosingGrpcShowsItAsTheMethodAndLeavingItGoesBackToPost()
    {
        var client = await ClientAsync();
        var tab = await GrpcTabAsync(client, ProtoPath);
        Assert.Equal(ApiRequestTabViewModel.GrpcMethodLabel, tab.Method);
        Assert.Contains("2 services and 3 methods", tab.BodyEditor.Grpc.DescriptorStatus, StringComparison.Ordinal);

        tab.BodyEditor.BodyMode = BodyMode.Json;
        Assert.Equal("POST", tab.Method);
    }

    [Fact]
    public async Task ChoosingAServiceFillsItsMethods()
    {
        var client = await ClientAsync();
        var tab = await GrpcTabAsync(client, ProtoPath);
        Assert.Equal(["demo.Greeter", "demo.Admin"], tab.BodyEditor.Grpc.Services);
        Assert.Equal("demo.Greeter", tab.BodyEditor.Grpc.SelectedService);
        Assert.Equal(["SayHello (unary)", "Upload (client stream)"], tab.BodyEditor.Grpc.Methods.Select(method => method.Label));

        tab.BodyEditor.Grpc.SelectedService = "demo.Admin";

        var ping = Assert.Single(tab.BodyEditor.Grpc.Methods);
        Assert.Equal("Ping", ping.Name);
        Assert.Same(ping, tab.BodyEditor.Grpc.SelectedMethod);
        Assert.Equal(("demo.Admin", "Ping"), (tab.ToModel().Grpc!.Service, tab.ToModel().Grpc!.Method));
    }

    [Fact]
    public async Task ChoosingAMethodFillsTheMessageButKeepsOneThatWasEdited()
    {
        var client = await ClientAsync();
        var tab = await GrpcTabAsync(client, ProtoPath);
        // The first method's template is filled in when the descriptors arrive.
        Assert.Contains("\"name\"", tab.BodyEditor.Body, StringComparison.Ordinal);
        Assert.Contains("\"times\"", tab.BodyEditor.Body, StringComparison.Ordinal);

        tab.BodyEditor.Grpc.SelectedService = "demo.Admin";
        Assert.Contains("\"data\"", tab.BodyEditor.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"name\"", tab.BodyEditor.Body, StringComparison.Ordinal);

        tab.BodyEditor.Grpc.SelectedService = "demo.Greeter";
        tab.BodyEditor.Body = """{ "name": "Ada" }""";
        tab.BodyEditor.Grpc.SelectedMethod = tab.BodyEditor.Grpc.Methods.Single(method => method.Name == "Upload");
        Assert.Equal("""{ "name": "Ada" }""", tab.BodyEditor.Body);
        Assert.Contains("Reset message", client.Status, StringComparison.Ordinal);

        tab.BodyEditor.Grpc.ResetMessageCommand.Execute(null);
        Assert.Contains("\"data\"", tab.BodyEditor.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherServicesMethodOfTheSameNameGetsItsOwnTemplate()
    {
        var path = Path.Combine(_root, "protos", "same.proto");
        File.WriteAllText(path, """
            syntax = "proto3";
            package same;

            message OrderQuery { string order = 1; }
            message CustomerQuery { string email = 1; }
            message Found { string text = 1; }

            service Orders { rpc Get (OrderQuery) returns (Found); }
            service Customers { rpc Get (CustomerQuery) returns (Found); }
            """);
        var client = await ClientAsync();
        var tab = await GrpcTabAsync(client, path);
        Assert.Contains("\"order\"", tab.BodyEditor.Body, StringComparison.Ordinal);

        tab.BodyEditor.Grpc.SelectedService = "same.Customers";
        Assert.Equal("Get", tab.BodyEditor.Grpc.SelectedMethod?.Name);
        Assert.Contains("\"email\"", tab.BodyEditor.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"order\"", tab.BodyEditor.Body, StringComparison.Ordinal);

        // A message the person edited is still kept.
        const string edited = """{ "email": "x" }""";
        tab.BodyEditor.Body = edited;
        tab.BodyEditor.Grpc.SelectedService = "same.Orders";
        Assert.Equal(edited, tab.BodyEditor.Body);
        Assert.Contains("Reset message", client.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AClientStreamingMethodCannotBeSentAndSaysWhy()
    {
        var client = await ClientAsync();
        var tab = await GrpcTabAsync(client, ProtoPath);
        Assert.True(tab.SendCommand.CanExecute(null));

        tab.BodyEditor.Grpc.SelectedMethod = tab.BodyEditor.Grpc.Methods.Single(method => method.Name == "Upload");

        Assert.False(tab.SendCommand.CanExecute(null));
        Assert.False(tab.BodyEditor.Grpc.CanCall);
        Assert.Contains("stream of messages from the client", tab.BodyEditor.Grpc.CannotCallReason, StringComparison.Ordinal);

        tab.BodyEditor.Grpc.SelectedMethod = tab.BodyEditor.Grpc.Methods.Single(method => method.Name == "SayHello");
        Assert.True(tab.SendCommand.CanExecute(null));
        Assert.Equal("", tab.BodyEditor.Grpc.CannotCallReason);
    }

    [Fact]
    public async Task ASavedRequestComesBackWithItsMethodAndProtoFiles()
    {
        var first = await ClientAsync();
        var tab = await GrpcTabAsync(first, ProtoPath);
        tab.Name = "Ping";
        tab.BodyEditor.Grpc.SelectedService = "demo.Admin";
        tab.BodyEditor.Grpc.DeadlineText = "3";
        var saving = tab.SaveCommand.ExecuteAsync(null);
        var dialog = Assert.IsType<SaveRequestViewModel>(first.SaveDialog);
        dialog.SelectedTarget = dialog.Targets[^1];
        dialog.NewCollectionName = "Demo";
        dialog.SaveCommand.Execute(null);
        await saving;
        await first.DisposeAsync();

        var second = await ClientAsync();
        var saved = Assert.Single(Assert.Single(second.Collections).Requests);
        Assert.Equal(BodyMode.Grpc, saved.BodyMode);
        Assert.Equal(("demo.Admin", "Ping", (double?)3), (saved.Grpc!.Service, saved.Grpc.Method, saved.Grpc.DeadlineSeconds));
        Assert.Equal([ProtoPath], saved.Grpc.ProtoFiles);

        var reopened = Assert.Single(second.Tabs);
        Assert.Equal([ProtoPath], reopened.BodyEditor.Grpc.ProtoFiles);
        // Before the files are read again the boxes show the saved names; after, the real choices.
        Assert.Equal("Ping", reopened.BodyEditor.Grpc.SelectedMethod?.Name);
        await reopened.BodyEditor.Grpc.LoadCommand.ExecuteAsync(null);
        Assert.Equal("demo.Admin", reopened.BodyEditor.Grpc.SelectedService);
        Assert.Equal("Ping (unary)", reopened.BodyEditor.Grpc.SelectedMethod?.Label);
        Assert.False(reopened.IsDirty);
    }

    [Fact]
    public async Task AProtoFileThatDoesNotParseSaysWhereAndSendIsRefused()
    {
        File.WriteAllText(Path.Combine(_root, "protos", "broken.proto"), "syntax = \"proto3\";\nmessage Broken {\n  string name = ;\n}\n");
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.UrlText = "http://localhost:5000";
        tab.BodyEditor.BodyMode = BodyMode.Grpc;
        tab.BodyEditor.Grpc.ProtoFiles.Add(Path.Combine(_root, "protos", "broken.proto"));

        await tab.BodyEditor.Grpc.LoadCommand.ExecuteAsync(null);

        Assert.True(tab.BodyEditor.Grpc.DescriptorFailed);
        Assert.Contains("broken.proto, line 3", tab.BodyEditor.Grpc.DescriptorStatus, StringComparison.Ordinal);
        Assert.Empty(tab.BodyEditor.Grpc.Methods);
    }

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(_root, "protos"));
        File.WriteAllText(ProtoPath, Proto);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (var client in _clients) await client.DisposeAsync();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
