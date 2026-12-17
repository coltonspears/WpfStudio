using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>The outgoing calls and endpoints "Find in solution" offers the API client as requests.</summary>
public sealed class HttpCallFinderTests
{
    // The fixture's project has no implicit usings; this file stands in for them.
    private const string GlobalUsings = "global using System; global using System.Threading.Tasks;";

    private static async Task<IReadOnlyList<HttpCallEntry>> FindAsync(params string[] sources)
    {
        using var fixture = RoslynFixture.Create([.. sources, GlobalUsings]);
        return await HttpCallFinder.FindAsync(fixture.Document.Project, 100);
    }

    private static IEnumerable<string> Requests(IEnumerable<HttpCallEntry> calls) => calls.Select(call => call.Method + " " + call.Url);

    [Fact]
    public async Task EachHttpClientCallShapeIsFound()
    {
        var calls = await FindAsync("""
            using System.Net.Http;
            using System.Net.Http.Json;
            class Orders(HttpClient http)
            {
                const string Root = "https://shop.example.com/api";
                async Task Run(int id, Order order)
                {
                    await http.GetAsync("https://shop.example.com/api/orders");
                    await http.GetStringAsync(Root + "/orders/" + id);
                    await http.GetFromJsonAsync<Order>($"https://shop.example.com/api/orders/{id}?expand={order.Name}");
                    await http.PostAsJsonAsync("https://shop.example.com/api/orders", order);
                    await http.PutAsync(new Uri($"https://shop.example.com/api/orders/{order.Id}"), null);
                    await http.DeleteAsync(requestUri: "https://shop.example.com/api/orders/7");
                    await HttpClientJsonExtensions.PatchAsJsonAsync(http, "https://shop.example.com/api/orders/7", order);
                    using var message = new HttpRequestMessage(HttpMethod.Post, "https://shop.example.com/api/refunds");
                    await http.SendAsync(message);
                }
            }
            record Order(int Id, string Name);
            """);

        Assert.Equal(
        [
            "GET https://shop.example.com/api/orders",
            "GET https://shop.example.com/api/orders/{{id}}",
            "GET https://shop.example.com/api/orders/{{id}}?expand={{orderName}}",
            "POST https://shop.example.com/api/orders",
            "PUT https://shop.example.com/api/orders/{{orderId}}",
            "DELETE https://shop.example.com/api/orders/7",
            "PATCH https://shop.example.com/api/orders/7",
            "POST https://shop.example.com/api/refunds",
        ], Requests(calls));
        Assert.All(calls, call => Assert.Equal(HttpCallKind.ClientCall, call.Kind));
        Assert.Equal("Orders.Run", calls[0].Name);
        Assert.Equal(8, calls[0].Line);
        Assert.Contains("GetAsync", calls[0].Code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALocalAddressIsFollowedAndAnUnknownOneIsLeftOut()
    {
        var calls = await FindAsync("""
            using System.Net.Http;
            class Client(HttpClient http)
            {
                async Task Run(string anything, string user)
                {
                    var address = $"users/{user}/repos";
                    await http.GetAsync(address);
                    await http.GetAsync(anything);
                    var changed = "a";
                    changed = "b";
                    await http.GetAsync(changed);
                }
            }
            """);
        Assert.Equal(["GET {{baseUrl}}/users/{{user}}/repos"], Requests(calls));
    }

    [Fact]
    public async Task BaseAddressesOfTheClientAndOfItsRegistrationAreJoined()
    {
        var calls = await FindAsync("""
            using System.Net.Http;
            class Startup
            {
                void Configure(IServices services)
                {
                    services.AddHttpClient<GitHub>(client => client.BaseAddress = new Uri("https://api.github.com/"));
                    services.AddHttpClient("weather", client => { client.BaseAddress = new Uri("https://weather.example.com/v2/"); });
                }
            }
            class GitHub(HttpClient http)
            {
                Task<string> Repos(string owner) => http.GetStringAsync($"users/{owner}/repos");
                Task<string> Root() => http.GetStringAsync("/meta");
            }
            class Weather(IHttpClientFactory factory)
            {
                Task<string> Today()
                {
                    var client = factory.CreateClient("weather");
                    return client.GetStringAsync("today");
                }
            }
            class Own
            {
                private readonly HttpClient _http = new() { BaseAddress = new Uri("https://own.example.com/api") };
                Task<string> Ping() => _http.GetStringAsync("ping");
            }
            interface IServices { void AddHttpClient<T>(Action<HttpClient> configure); void AddHttpClient(string name, Action<HttpClient> configure); }
            interface IHttpClientFactory { HttpClient CreateClient(string name); }
            """);
        Assert.Equal(
        [
            "GET https://api.github.com/users/{{owner}}/repos",
            "GET https://api.github.com/meta",
            "GET https://weather.example.com/v2/today",
            "GET https://own.example.com/ping",
        ], Requests(calls));
    }

    [Fact]
    public async Task AnUnrelatedGetAsyncIsNotACall()
    {
        var calls = await FindAsync("""
            class Repository
            {
                public Task<object?> GetAsync(string key) => Task.FromResult<object?>(null);
                public Task<object?> PostAsync(string key) => Task.FromResult<object?>(null);
                async Task Use() { await GetAsync("https://example.com/not-a-request"); await PostAsync("orders/1"); }
            }
            class Builder { public void MapGet(string a, string b) { } void Use() => MapGet("/x", "y"); }
            """);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task RefitStyleInterfacesBecomeRequests()
    {
        var calls = await FindAsync("""
            namespace Refit
            {
                [AttributeUsage(AttributeTargets.Method)] public sealed class GetAttribute(string path) : Attribute;
                [AttributeUsage(AttributeTargets.Method)] public sealed class PostAttribute(string path) : Attribute;
            }
            namespace App
            {
                using Refit;
                public interface IUsersApi
                {
                    [Get("/users/{id}")] Task<string> GetUser(int id);
                    [Post("/users")] Task Create(object user);
                    Task NotAnEndpoint();
                }
            }
            """);
        Assert.Equal(["GET {{baseUrl}}/users/{id}", "POST {{baseUrl}}/users"], Requests(calls));
        Assert.All(calls, call => Assert.Equal(HttpCallKind.ClientInterface, call.Kind));
        Assert.Equal("IUsersApi.GetUser", calls[0].Name);
    }

    [Fact]
    public async Task ControllerActionsTakeTheirRoutePrefixesAndTokens()
    {
        // Without ASP.NET Core's references the attributes are not resolved, as in a project that has not been restored; their names are enough.
        var calls = await FindAsync("""
            [ApiController]
            [Route("api/[controller]")]
            public class OrdersController : ControllerBase
            {
                [HttpGet] public object List() => null!;
                [HttpGet("{id:int}")] public object Get(int id) => null!;
                [HttpPost] public object Create(object order) => null!;
                [HttpDelete("{id}/lines/{line?}")] public object RemoveLine(int id, int? line) => null!;
                [HttpGet("/health")] public object Health() => null!;
                [HttpPut("[action]/{*path}")] public Task RenameAsync(string path) => Task.CompletedTask;
                [NonAction, HttpGet("hidden")] public object Hidden() => null!;
                public object NoVerb() => null!;
                private object Helper() => null!;
            }
            [Area("Admin")]
            [Route("[area]/settings")]
            public class SettingsController : Controller
            {
                [HttpGet("")] [HttpGet("all")] public object Read() => null!;
            }
            """);
        Assert.Equal(
        [
            "GET {{baseUrl}}/api/Orders",
            "GET {{baseUrl}}/api/Orders/{id}",
            "POST {{baseUrl}}/api/Orders",
            "DELETE {{baseUrl}}/api/Orders/{id}/lines/{line}",
            "GET {{baseUrl}}/health",
            "PUT {{baseUrl}}/api/Orders/Rename/{path}",
            "GET {{baseUrl}}/Admin/settings",
            "GET {{baseUrl}}/Admin/settings/all",
        ], Requests(calls));
        Assert.All(calls, call => Assert.Equal(HttpCallKind.ControllerAction, call.Kind));
        Assert.Equal("OrdersController.Get", calls[1].Name);
    }

    [Fact]
    public async Task MinimalApisIncludeTheirRouteGroups()
    {
        var calls = await FindAsync("""
            var app = WebApplication.Create();
            app.MapGet("/", () => "hello");
            var api = app.MapGroup("/api").WithTags("api");
            var v1 = api.MapGroup("v1");
            v1.MapGet("/todos/{id:guid}", (Guid id) => id);
            v1.MapPost("todos", (object todo) => todo);
            app.MapGroup("/admin").MapDelete("/cache", () => 0);
            app.MapMethods("/ping", new[] { "HEAD" }, () => 0);
            """);
        Assert.Equal(
        [
            "GET {{baseUrl}}/",
            "GET {{baseUrl}}/api/v1/todos/{id}",
            "POST {{baseUrl}}/api/v1/todos",
            "DELETE {{baseUrl}}/admin/cache",
            "HEAD {{baseUrl}}/ping",
        ], Requests(calls));
        Assert.All(calls, call => Assert.Equal(HttpCallKind.MinimalApi, call.Kind));
        Assert.Equal(5, calls[1].Line);
    }

    [Fact]
    public async Task TheSearchStopsAtItsLimit()
    {
        using var fixture = RoslynFixture.Create("""
            using System.Net.Http;
            class C(HttpClient http) { void Run() { http.GetAsync("https://a/1"); http.GetAsync("https://a/2"); http.GetAsync("https://a/3"); } }
            """, GlobalUsings);
        Assert.Equal(2, (await HttpCallFinder.FindAsync(fixture.Document.Project, 2)).Count);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HttpCallFinder.FindAsync(fixture.Document.Project, 10, cancellationToken: new CancellationToken(canceled: true)));
    }

    [Theory]
    [InlineData("https://api.example.com/v1/", "items", "https://api.example.com/v1/items")]
    [InlineData("https://api.example.com/v1", "items", "https://api.example.com/items")]
    [InlineData("https://api.example.com/v1/", "/items", "https://api.example.com/items")]
    [InlineData("https://api.example.com", "items", "https://api.example.com/items")]
    [InlineData(null, "/items", "{{baseUrl}}/items")]
    [InlineData("https://ignored/", "https://other/items", "https://other/items")]
    public void RelativeAddressesJoinAsHttpClientJoinsThem(string? baseAddress, string address, string expected) =>
        Assert.Equal(expected, HttpCallFinder.Combine(baseAddress, address));
}
