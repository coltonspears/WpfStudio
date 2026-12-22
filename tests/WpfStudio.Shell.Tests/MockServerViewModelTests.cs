using System.Net;
using System.Net.Sockets;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.Contracts;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

/// <summary>The API client's mock server view model, against a real server on a port the system chose.</summary>
public sealed class MockServerViewModelTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-MockServerTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);
    private readonly List<ApiClientViewModel> _clients = [];
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false });

    private ApiStore Store() => new(_root, PlainSecretProtector.Instance);

    private async Task<ApiClientViewModel> ClientAsync()
    {
        var client = new ApiClientViewModel(Store(), _proxy, _dialogs, _dialogs, _desktop, _desktop);
        _clients.Add(client);
        await client.InitializeAsync();
        return client;
    }

    private async Task<ApiCollection> SaveShopAsync()
    {
        var collection = new ApiCollection
        {
            Name = "Shop",
            Variables = [new KeyValue("baseUrl", "https://shop.example.com")],
            Requests = [new ApiRequest { Name = "Order", Method = "GET", Url = "{{baseUrl}}/orders/{id}" }],
        };
        await Store().SaveCollectionAsync(collection);
        return collection;
    }

    [Fact]
    public async Task MocksACollectionServesItAndKeepsTheRoutesForNextTime()
    {
        await SaveShopAsync();
        var client = await ClientAsync();
        var mock = client.MockServer;
        await mock.OpenCommand.ExecuteAsync(null);
        Assert.True(mock.IsOpen);
        Assert.Equal("Shop", mock.SourceCollection?.Name);

        await mock.MockCollectionCommand.ExecuteAsync(null);
        var route = Assert.Single(mock.Routes);
        Assert.Equal(("GET", "/orders/{id}", "Shop"), (route.Method, route.Path, route.Source));
        route.SelectedResponse!.Body = """{"id":"{{id}}"}""";
        route.SelectedResponse.StatusCode = 202;

        await mock.StartCommand.ExecuteAsync(null);
        Assert.True(mock.IsRunning);
        Assert.StartsWith("http://127.0.0.1:", mock.BaseAddress, StringComparison.Ordinal);
        Assert.StartsWith("Mock :", mock.ButtonLabel, StringComparison.Ordinal);
        using (var response = await _http.GetAsync(mock.BaseAddress + "/orders/7"))
        {
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            Assert.Equal("""{"id":"7"}""", await response.Content.ReadAsStringAsync());
        }
        await WaitForAsync(() => mock.Log.Count == 1);
        Assert.Equal(("GET", "/orders/7", "GET /orders/{id}"), (mock.Log[0].Method, mock.Log[0].Target, mock.Log[0].RouteText));

        mock.CopyAddressCommand.Execute(null);
        Assert.Equal(mock.BaseAddress, _desktop.Copied[^1]);

        await mock.CloseCommand.ExecuteAsync(null);
        await mock.StopCommand.ExecuteAsync(null);
        Assert.False(mock.IsRunning);
        Assert.True(File.Exists(Path.Combine(_root, MockDefinition.FileName)));

        var again = (await ClientAsync()).MockServer;
        await again.OpenCommand.ExecuteAsync(null);
        var kept = Assert.Single(again.Routes);
        Assert.Equal((202, """{"id":"{{id}}"}"""), (kept.SelectedResponse!.StatusCode, kept.SelectedResponse.Body));
    }

    [Fact]
    public async Task UseInEnvironmentPointsTheChosenVariableAtTheMock()
    {
        var local = new ApiEnvironment { Name = "Local", Variables = [new KeyValue("baseUrl", "https://shop.example.com")] };
        await Store().SaveEnvironmentsAsync(new EnvironmentFile { Environments = [local], ActiveEnvironmentId = local.Id });
        var client = await ClientAsync();
        var mock = client.MockServer;
        await mock.OpenCommand.ExecuteAsync(null);
        Assert.Equal("Local", mock.Environment?.Name);
        Assert.False(mock.UseInEnvironmentCommand.CanExecute(null));

        await mock.StartCommand.ExecuteAsync(null);
        await mock.UseInEnvironmentCommand.ExecuteAsync(null);

        Assert.Equal(mock.BaseAddress, client.CurrentEnvironment!.Variables.Single(variable => variable.Key == "baseUrl").Value);
        var saved = await Store().LoadEnvironmentsAsync();
        Assert.Equal(mock.BaseAddress, saved.Environments.Single().Variables.Single(variable => variable.Key == "baseUrl").Value);
        await mock.StopCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task MocksTheOpenApiDescriptionKeptWithACollectionAndAsksBeforeReplacing()
    {
        var collection = new ApiCollection { Name = "Pets", HasSpecification = true };
        await Store().SaveCollectionAsync(collection);
        await Store().SaveSpecificationAsync(collection.Id, """
            { "openapi": "3.0.3", "info": { "title": "Pets" }, "paths": { "/pets/{id}": { "get": { "responses": {
              "200": { "description": "A pet", "content": { "application/json": { "example": { "name": "Rex" } } } },
              "404": { "description": "Missing", "content": { "application/json": { "example": { "error": "no pet" } } } } } } } } }
            """);
        var client = await ClientAsync();
        var mock = client.MockServer;
        await mock.OpenCommand.ExecuteAsync(null);

        await mock.MockFromOpenApiCommand.ExecuteAsync(null);
        var route = Assert.Single(mock.Routes);
        Assert.Equal(MockResponseRule.ByHeader, route.Rule);
        Assert.Equal([200, 404], route.Responses.Select(response => response.StatusCode));

        _dialogs.Confirmations.Enqueue(true);
        await mock.MockFromOpenApiCommand.ExecuteAsync(null);
        Assert.Single(mock.Routes);
        Assert.Single(_dialogs.Confirmed);
    }

    [Fact]
    public async Task StopsWhenTheSolutionClosesAndWhenTheClientIsDisposed()
    {
        var client = await ClientAsync();
        client.SetWorkspace(new WorkspaceSnapshot(Path.Combine(_root, "App.sln"), "10.0.100", [], []));
        var mock = client.MockServer;
        await mock.OpenCommand.ExecuteAsync(null);
        await mock.StartCommand.ExecuteAsync(null);
        Assert.True(mock.IsRunning);
        client.SetWorkspace(null);
        Assert.False(mock.IsRunning);
        Assert.Contains("solution", mock.Status, StringComparison.Ordinal);

        await mock.StartCommand.ExecuteAsync(null);
        var port = new Uri(mock.BaseAddress).Port;
        await client.DisposeAsync();
        using var probe = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => probe.ConnectAsync(IPAddress.Loopback, port));
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var waited = 0; !condition(); waited += 25)
        {
            if (waited > 30_000) throw new TimeoutException("The condition did not become true.");
            await Task.Delay(25);
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _http.Dispose();
        foreach (var client in _clients) await client.DisposeAsync();
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }
}
