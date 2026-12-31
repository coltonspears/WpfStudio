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

    public static TheoryData<string, Action<MockServerViewModel>, Func<MockDefinition, bool>> RouteEdits => new()
    {
        { "path", mock => RouteOf(mock).Path = "/x", saved => saved.Routes[0].Path == "/x" },
        { "switched off", mock => RouteOf(mock).IsEnabled = false, saved => !saved.Routes[0].Enabled },
        {
            "rule",
            mock => RouteOf(mock).Rule = MockResponseRule.Sequence,
            saved => saved.Routes[0].Rule == MockResponseRule.Sequence
        },
        {
            "condition",
            mock => RouteOf(mock).Query.Rows[0].Key = "x",
            saved => saved.Routes[0].Query.Any(row => row.Key == "x")
        },
        { "body", mock => ResponseOf(mock).Body = "x", saved => saved.Routes[0].Responses.Last().Body == "x" },
        {
            "response header",
            mock => ResponseOf(mock).Headers.Rows[0].Key = "x",
            saved => saved.Routes[0].Responses.Last().Headers.Any(row => row.Key == "x")
        },
        {
            "removed response",
            mock => mock.Routes.RemoveResponseCommand.Execute(null),
            saved => saved.Routes[0].Responses.Count == 1
        },
        {
            "added response",
            mock =>
            {
                mock.Routes.AddResponseCommand.Execute(null);
                ResponseOf(mock).Body = "x";
            },
            saved => saved.Routes[0].Responses.Last().Body == "x"
        },
        {
            "duplicate",
            mock =>
            {
                mock.Routes.DuplicateCommand.Execute(null);
                RouteOf(mock).Path = "/x";
            },
            saved => saved.Routes.Count == 2 && saved.Routes[1].Path == "/x"
        },
    };

    public static TheoryData<string, Action<MockSettingsViewModel>, Func<MockDefinition, bool>> SettingEdits => new()
    {
        {
            "port",
            settings =>
            {
                settings.ShouldUseFreePort = false;
                settings.Port = 5055;
            },
            saved => saved.Port == 5055
        },
        { "CORS", settings => settings.ShouldAllowCors = true, saved => saved.Cors },
        { "variable", settings => settings.VariableName = " host ", saved => saved.BaseUrlVariable == "host" },
    };

    public static TheoryData<string, Action<MockServerViewModel>, HttpStatusCode> Switches => new()
    {
        { "route off", mock => RouteOf(mock).IsEnabled = false, HttpStatusCode.NotFound },
        { "rule", mock => RouteOf(mock).Rule = MockResponseRule.First, HttpStatusCode.OK },
        { "status", mock => ResponseOf(mock).StatusCode = 202, HttpStatusCode.Accepted },
        { "removed response", mock => mock.Routes.RemoveResponseCommand.Execute(null), HttpStatusCode.OK },
    };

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
        Assert.Equal("Shop", mock.Import.Collection?.Name);

        await mock.Import.MockCollectionCommand.ExecuteAsync(null);
        var route = Assert.Single(mock.Routes.Items);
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
        await UntilAsync(() => mock.Log.Entries.Count == 1);
        var logged = Assert.Single(mock.Log.Entries);
        Assert.Equal(("GET", "/orders/7", "GET /orders/{id}"), (logged.Method, logged.Target, logged.RouteText));

        mock.CopyAddressCommand.Execute(null);
        Assert.Equal(mock.BaseAddress, _desktop.Copied[^1]);

        await mock.CloseCommand.ExecuteAsync(null);
        await mock.StopCommand.ExecuteAsync(null);
        Assert.False(mock.IsRunning);
        Assert.True(File.Exists(Path.Combine(_root, MockDefinition.FileName)));

        var again = (await ClientAsync()).MockServer;
        await again.OpenCommand.ExecuteAsync(null);
        var kept = Assert.Single(again.Routes.Items);
        Assert.Equal((202, """{"id":"{{id}}"}"""), (kept.SelectedResponse!.StatusCode, kept.SelectedResponse.Body));
    }

    [Theory]
    [MemberData(nameof(RouteEdits))]
    public async Task EditOfAnyPartOfARouteIsSaved(
        string part,
        Action<MockServerViewModel> edit,
        Func<MockDefinition, bool> isSaved)
    {
        var mock = await OpenMockAsync();
        await mock.Routes.NewCommand.ExecuteAsync(null);
        mock.Routes.AddResponseCommand.Execute(null);
        await UntilAsync(async () => await SavedAsync() is { Routes: [{ Responses.Count: 2 }] });
        var before = await SavedAsync();
        Assert.NotNull(before);
        Assert.False(isSaved(before), part);

        edit(mock);

        await UntilAsync(async () => await SavedAsync() is { } saved && isSaved(saved), part);
    }

    [Theory]
    [MemberData(nameof(SettingEdits))]
    public async Task EditOfAnySettingIsSaved(
        string setting,
        Action<MockSettingsViewModel> edit,
        Func<MockDefinition, bool> isSaved)
    {
        var mock = await OpenMockAsync();

        edit(mock.Settings);

        await UntilAsync(async () => await SavedAsync() is { } saved && isSaved(saved), setting);
    }

    [Fact]
    public async Task EditWhileRunningReachesTheServer()
    {
        var mock = await OpenMockAsync();
        await mock.Routes.NewCommand.ExecuteAsync(null);
        await mock.StartCommand.ExecuteAsync(null);

        ResponseOf(mock).Body = "edited";

        await UntilAsync(async () => await _http.GetStringAsync(mock.BaseAddress + "/items/1") == "edited");
        await mock.StopCommand.ExecuteAsync(null);
    }

    [Theory]
    [MemberData(nameof(Switches))]
    public async Task SwitchWhileRunningReachesTheNextRequest(
        string what,
        Action<MockServerViewModel> change,
        HttpStatusCode expected)
    {
        var mock = await OpenMockAsync();
        await mock.Routes.NewCommand.ExecuteAsync(null);
        mock.Routes.AddResponseCommand.Execute(null);
        ResponseOf(mock).Name = "Gone";
        ResponseOf(mock).StatusCode = 410;
        await mock.StartCommand.ExecuteAsync(null);
        Assert.Equal(HttpStatusCode.Gone, await StatusOfGoneAsync(mock));

        change(mock);

        var status = await StatusOfGoneAsync(mock);
        Assert.True(status == expected, $"{what}: {status}");
    }

    [Fact]
    public async Task OfferCollectionChosenBeforeStaysChosen()
    {
        await SaveShopAsync();
        await Store().SaveCollectionAsync(new ApiCollection { Name = "Art" });
        var mock = await OpenMockAsync();
        var last = mock.Import.Collections.Last();
        mock.Import.Collection = last;

        await mock.OpenCommand.ExecuteAsync(null);

        Assert.Equal(2, mock.Import.Collections.Count);
        Assert.Same(last, mock.Import.Collection);
    }

    [Fact]
    public async Task ConditionsLabelHeaderAddedCountsOnlyTheRoutesOwn()
    {
        var mock = await OpenMockAsync();
        await mock.Routes.NewCommand.ExecuteAsync(null);
        await mock.Routes.NewCommand.ExecuteAsync(null);
        var (first, second) = (mock.Routes.Items.First(), mock.Routes.Items.Last());
        var counted = new List<string>();
        first.PropertyChanged += (_, e) => counted.Add("first " + e.PropertyName);
        second.PropertyChanged += (_, e) => counted.Add("second " + e.PropertyName);

        second.Headers.Rows[0].Key = "X-Tenant";
        ResponseOf(mock).Headers.Rows[0].Key = "ETag";

        Assert.Equal(["second " + nameof(MockRouteViewModel.ConditionsLabel)], counted);
        Assert.Equal(("", "1"), (first.ConditionsLabel, second.ConditionsLabel));
    }

    [Fact]
    public async Task DeleteRouteStopsHearingIt()
    {
        var mock = await OpenMockAsync();
        await mock.Routes.NewCommand.ExecuteAsync(null);
        await mock.Routes.NewCommand.ExecuteAsync(null);
        var (first, second) = (mock.Routes.Items.First(), mock.Routes.Items.Last());

        mock.Routes.DeleteCommand.Execute(first);

        Assert.False(first.IsActive);
        Assert.Same(second, Assert.Single(mock.Routes.Items));
        Assert.Same(second, mock.Routes.Selected);
    }

    [Fact]
    public async Task UseInEnvironmentPointsTheChosenVariableAtTheMock()
    {
        var local = new ApiEnvironment { Name = "Local", Variables = [new KeyValue("baseUrl", "https://shop.example.com")] };
        await Store().SaveEnvironmentsAsync(new EnvironmentFile { Environments = [local], ActiveEnvironmentId = local.Id });
        var client = await ClientAsync();
        var mock = client.MockServer;
        await mock.OpenCommand.ExecuteAsync(null);
        Assert.Equal("Local", mock.Settings.Environment?.Name);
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

        await mock.Import.MockFromOpenApiCommand.ExecuteAsync(null);
        var route = Assert.Single(mock.Routes.Items);
        Assert.Equal(MockResponseRule.ByHeader, route.Rule);
        Assert.Equal([200, 404], route.Responses.Select(response => response.StatusCode));

        _dialogs.Confirmations.Enqueue(true);
        await mock.Import.MockFromOpenApiCommand.ExecuteAsync(null);
        Assert.Single(mock.Routes.Items);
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

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _http.Dispose();
        foreach (var client in _clients) await client.DisposeAsync();
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private async Task<MockServerViewModel> OpenMockAsync()
    {
        var mock = (await ClientAsync()).MockServer;
        await mock.OpenCommand.ExecuteAsync(null);

        return mock;
    }

    private Task<MockDefinition?> SavedAsync() => Store().ReadSettingsAsync<MockDefinition>(MockDefinition.FileName);

    private async Task<HttpStatusCode> StatusOfGoneAsync(MockServerViewModel mock)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, mock.BaseAddress + "/items/1");
        request.Headers.Add("x-mock-response", "Gone");
        using var answer = await _http.SendAsync(request);

        return answer.StatusCode;
    }

    private static MockRouteViewModel RouteOf(MockServerViewModel mock) =>
        mock.Routes.Selected ?? throw new InvalidOperationException("No route is selected.");

    private static MockResponseViewModel ResponseOf(MockServerViewModel mock) =>
        RouteOf(mock).SelectedResponse ?? throw new InvalidOperationException("The route shows no response.");
}
