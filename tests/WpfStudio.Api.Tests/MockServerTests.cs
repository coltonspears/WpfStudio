using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Tests;

/// <summary>The mock server, through a real HttpClient on a port the system chose.</summary>
public sealed class MockServerTests
{
    // A deadline for things that happen at once on an idle machine, generous for a busy build agent. Never a sleep.
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    private sealed class Running(MockServer server, HttpClient client) : IAsyncDisposable
    {
        public MockServer Server { get; } = server;
        public HttpClient Client { get; } = client;
        public ConcurrentQueue<MockLogEntry> Log { get; } = new();
        public string Address => Server.BaseAddress!;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Server.DisposeAsync();
        }

        /// <summary>Waits until the server has logged <paramref name="count"/> requests; it logs after the response is written.</summary>
        public async Task<MockLogEntry[]> LoggedAsync(int count)
        {
            var until = DateTime.UtcNow + Deadline;
            while (Log.Count < count)
            {
                Assert.True(DateTime.UtcNow < until, $"Only {Log.Count} of {count} requests were logged.");
                await Task.Yield();
                await Task.Delay(5);
            }
            return Log.ToArray();
        }
    }

    private static Running Start(MockDefinition definition, IEnumerable<KeyValue>? environment = null, MockServerOptions? options = null)
    {
        var server = new MockServer(options);
        server.Configure(definition, environment);
        server.Start(0);
        var running = new Running(server, new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new Uri(server.BaseAddress!) });
        server.RequestHandled += running.Log.Enqueue;
        return running;
    }

    private static MockRoute Route(string method, string path, string body, int status = 200) =>
        new() { Method = method, Path = path, Responses = [new MockResponse { StatusCode = status, ContentType = "text/plain", Body = body }] };

    [Fact]
    public async Task MostSpecificRouteWins()
    {
        var conditional = Route("GET", "/orders/{id}", "vip");
        conditional.Headers.Add(new KeyValue("X-Tier", "gold"));
        await using var mock = Start(new MockDefinition
        {
            Routes =
            [
                Route("ANY", "/orders/{id}", "any method"),
                Route("GET", "/orders/*", "rest"),
                Route("GET", "/orders/{id}", "parameter"),
                Route("GET", "/orders/latest", "literal"),
                conditional,
                Route("GET", "/orders/{id}", "second of two alike"),
            ],
        });

        Assert.Equal("literal", await mock.Client.GetStringAsync("/orders/latest"));
        Assert.Equal("parameter", await mock.Client.GetStringAsync("/orders/42"));
        Assert.Equal("parameter", await mock.Client.GetStringAsync("/orders/42/"));
        Assert.Equal("rest", await mock.Client.GetStringAsync("/orders/42/items/7"));
        using (var post = await mock.Client.PostAsync("/orders/42", new StringContent("")))
            Assert.Equal("any method", await post.Content.ReadAsStringAsync());
        using var gold = new HttpRequestMessage(HttpMethod.Get, "/orders/42");
        gold.Headers.Add("X-Tier", "gold");
        using (var response = await mock.Client.SendAsync(gold)) Assert.Equal("vip", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task QueryConditionsChooseBetweenRoutes()
    {
        var mine = Route("GET", "/orders", "mine");
        mine.Query.Add(new KeyValue("owner", "me"));
        var paged = Route("GET", "/orders", "paged");
        paged.Query.Add(new KeyValue("page", ""));
        await using var mock = Start(new MockDefinition { Routes = [Route("GET", "/orders", "all"), mine, paged] });

        Assert.Equal("all", await mock.Client.GetStringAsync("/orders"));
        Assert.Equal("mine", await mock.Client.GetStringAsync("/orders?owner=me"));
        Assert.Equal("all", await mock.Client.GetStringAsync("/orders?owner=you"));
        Assert.Equal("paged", await mock.Client.GetStringAsync("/orders?page=2"));
    }

    [Fact]
    public async Task PathParametersAndEnvironmentFillInTheBodyButSecretsDoNot()
    {
        var route = Route("GET", "/users/{userId}/orders/:orderId", """{"user":"{{userId}}","order":"{{orderId}}","region":"{{region}}","token":"{{token}}","unknown":"{{nothing}}"}""");
        route.Responses[0].Headers.Add(new KeyValue("X-Order", "{{orderId}}"));
        var environment = new[] { new KeyValue("region", "eu-west"), new KeyValue("token", "s3cret") { Secret = true } };
        await using var mock = Start(new MockDefinition { Routes = [route] }, environment);

        using var response = await mock.Client.GetAsync("/users/ann%20lee/orders/77");
        Assert.Equal("""{"user":"ann lee","order":"77","region":"eu-west","token":"{{token}}","unknown":"{{nothing}}"}""", await response.Content.ReadAsStringAsync());
        Assert.Equal("77", response.Headers.GetValues("X-Order").Single());

        // A parameter's value is put in as it is: a request cannot read the environment through a placeholder of its own.
        var sneaky = await mock.Client.GetStringAsync("/users/%7B%7Bregion%7D%7D/orders/1");
        Assert.Contains("\"user\":\"{{region}}\"", sneaky, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SequenceAndHeaderSelectedResponses()
    {
        var sequence = new MockRoute
        {
            Path = "/flaky", Rule = MockResponseRule.Sequence,
            Responses = [new MockResponse { StatusCode = 200, Body = "one" }, new MockResponse { StatusCode = 503, Body = "two" }, new MockResponse { StatusCode = 200, Body = "three" }],
        };
        var byHeader = new MockRoute
        {
            Path = "/pets/{id}", Rule = MockResponseRule.ByHeader,
            Responses = [new MockResponse { Name = "Found", StatusCode = 200, Body = "pet" }, new MockResponse { Name = "Missing", StatusCode = 404, Body = "no pet" }, new MockResponse { Name = "Broken", StatusCode = 500, Body = "oops" }],
        };
        await using var mock = Start(new MockDefinition { Routes = [sequence, byHeader] });

        var seen = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            using var response = await mock.Client.GetAsync("/flaky");
            seen.Add((int)response.StatusCode + " " + await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(["200 one", "503 two", "200 three", "200 one"], seen);

        async Task<string> Pick(string? wanted)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/pets/1");
            if (wanted is not null) request.Headers.Add("x-mock-response", wanted);
            using var response = await mock.Client.SendAsync(request);
            return (int)response.StatusCode + " " + await response.Content.ReadAsStringAsync();
        }
        Assert.Equal("200 pet", await Pick(null));
        Assert.Equal("404 no pet", await Pick("missing"));
        Assert.Equal("500 oops", await Pick("500"));
        Assert.Equal("200 pet", await Pick("nothing like it"));
    }

    [Fact]
    public async Task ADelayedResponseWaitsWhileOthersAreAnswered()
    {
        var asked = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new MockServerOptions { Delay = async (delay, cancellationToken) => { asked.TrySetResult(delay); await release.Task.WaitAsync(cancellationToken); } };
        var slow = Route("GET", "/slow", "slow");
        slow.Responses[0].DelayMilliseconds = 1500;
        await using var mock = Start(new MockDefinition { Routes = [slow, Route("GET", "/fast", "fast")] }, options: options);

        var slowAnswer = mock.Client.GetStringAsync("/slow");
        Assert.Equal(TimeSpan.FromMilliseconds(1500), await asked.Task.WaitAsync(Deadline));
        Assert.Equal("fast", await mock.Client.GetStringAsync("/fast"));
        Assert.False(slowAnswer.IsCompleted);
        release.SetResult();
        Assert.Equal("slow", await slowAnswer.WaitAsync(Deadline));

        var log = await mock.LoggedAsync(2);
        Assert.Equal(["/fast", "/slow"], log.Select(entry => entry.Target));
    }

    [Fact]
    public async Task ADelayLongerThanTheRequestTimeLimitStillAnswers()
    {
        // The time limit is for a client that is slow to send or to read. A route's own delay may be longer, up to the cap on delays.
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delays = 0;
        var options = new MockServerOptions
        {
            RequestTimeout = TimeSpan.FromSeconds(2),
            Delay = async (_, cancellationToken) => { Interlocked.Increment(ref delays); asked.TrySetResult(); await release.Task.WaitAsync(cancellationToken); },
        };
        var slow = Route("GET", "/slow", "slow");
        slow.Responses[0].DelayMilliseconds = 60_000;
        await using var mock = Start(new MockDefinition { Routes = [slow] }, options: options);

        var answer = mock.Client.GetStringAsync("/slow");
        await asked.Task.WaitAsync(Deadline);
        // The one wait on the clock here: the time limit has to pass while the route is still delaying.
        await Task.Delay(options.RequestTimeout + TimeSpan.FromMilliseconds(500));
        release.SetResult();

        Assert.Equal("slow", await answer.WaitAsync(Deadline));
        var entry = Assert.Single(await mock.LoggedAsync(1));
        Assert.Equal(200, entry.StatusCode);
        // HttpClient asks again when a connection closes before any answer, which would hide a first connection cut off by the
        // time limit: the answer would come from a second request. One delay means the first connection was the one answered.
        Assert.Equal(1, Volatile.Read(ref delays));
    }

    [Fact]
    public async Task APlusInAPathIsAPlusAndInAQueryASpace()
    {
        var search = Route("GET", "/search", "found");
        search.Query.Add(new KeyValue("q", "a b"));
        await using var mock = Start(new MockDefinition
        {
            Routes = [Route("GET", "/items/{id}", "item {{id}}"), Route("GET", "/sum/1+1", "two"), search],
        });

        Assert.Equal("item C++", await mock.Client.GetStringAsync("/items/C++"));
        Assert.Equal("item a b", await mock.Client.GetStringAsync("/items/a%20b"));
        Assert.Equal("item a+b", await mock.Client.GetStringAsync("/items/a%2Bb"));
        Assert.Equal("two", await mock.Client.GetStringAsync("/sum/1+1"));
        using var space = await mock.Client.GetAsync("/sum/1%201");
        Assert.Equal(HttpStatusCode.NotFound, space.StatusCode);
        Assert.Equal("found", await mock.Client.GetStringAsync("/search?q=a+b"));
        Assert.Equal("found", await mock.Client.GetStringAsync("/search?q=a%20b"));
    }

    [Fact]
    public async Task ReadsAChunkedRequestBodyAndLogsIt()
    {
        await using var mock = Start(new MockDefinition { Routes = [Route("POST", "/upload", "stored", 201)] });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/upload") { Content = new StringContent(new string('x', 20_000) + "end") };
        request.Headers.TransferEncodingChunked = true;
        using var response = await mock.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entry = Assert.Single(await mock.LoggedAsync(1));
        Assert.Equal(20_003, entry.BodyLength);
        Assert.EndsWith("end", entry.Body, StringComparison.Ordinal);
        Assert.Equal("POST /upload", entry.Route);
        Assert.Contains(entry.Headers, header => header.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RefusesBodiesOverTheLimitAndKeepsOnlyTheStartInTheLog()
    {
        await using var mock = Start(new MockDefinition { Routes = [Route("POST", "/upload", "stored")] }, options: new MockServerOptions { MaxRequestBodyBytes = 100 * 1024 });

        using (var tooLong = await mock.Client.PostAsync("/upload", new ByteArrayContent(new byte[200 * 1024])))
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLong.StatusCode);
        using (var chunked = new HttpRequestMessage(HttpMethod.Post, "/upload") { Content = new ByteArrayContent(new byte[200 * 1024]) })
        {
            chunked.Headers.TransferEncodingChunked = true;
            using var response = await mock.Client.SendAsync(chunked);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        }
        using (var fits = await mock.Client.PostAsync("/upload", new StringContent(new string('a', 90 * 1024))))
            Assert.Equal(HttpStatusCode.OK, fits.StatusCode);

        var log = await mock.LoggedAsync(3);
        Assert.Equal([413, 413, 200], log.Select(entry => entry.StatusCode));
        Assert.Equal(90 * 1024, log[2].BodyLength);
        Assert.Equal(MockServerOptions.LogBodyLimit, log[2].Body.Length);
    }

    [Fact]
    public async Task UnmatchedRequestsGetA404ListingTheRoutes()
    {
        await using var mock = Start(new MockDefinition { Routes = [Route("GET", "/orders/{id}", ""), Route("POST", "orders", ""), new MockRoute { Path = "/off", Enabled = false }] });
        using var response = await mock.Client.GetAsync("/nothing/here");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var listing = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Contains("GET /nothing/here", listing["error"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(["GET /orders/{id}", "POST /orders"], listing["routes"]!.AsArray().Select(node => node!.GetValue<string>()));
        Assert.Null((await mock.LoggedAsync(1))[0].Route);
    }

    [Fact]
    public async Task AnswersCORSPreflightOnlyWhenTurnedOn()
    {
        static HttpRequestMessage Preflight()
        {
            var request = new HttpRequestMessage(HttpMethod.Options, "/orders/1");
            request.Headers.Add("Origin", "http://localhost:3000");
            request.Headers.Add("Access-Control-Request-Method", "PUT");
            request.Headers.Add("Access-Control-Request-Headers", "content-type, x-trace");
            return request;
        }
        await using (var off = Start(new MockDefinition { Routes = [Route("PUT", "/orders/{id}", "")] }))
        {
            using var request = Preflight();
            using var response = await off.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        }
        await using var on = Start(new MockDefinition { Cors = true, Routes = [Route("PUT", "/orders/{id}", "saved")] });
        using (var request = Preflight())
        using (var response = await on.Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal("*", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
            Assert.Contains("PUT", response.Headers.GetValues("Access-Control-Allow-Methods").Single(), StringComparison.Ordinal);
            Assert.Equal("content-type, x-trace", response.Headers.GetValues("Access-Control-Allow-Headers").Single());
        }
        using var put = new HttpRequestMessage(HttpMethod.Put, "/orders/1") { Content = new StringContent("{}") };
        put.Headers.Add("Origin", "http://localhost:3000");
        using var actual = await on.Client.SendAsync(put);
        Assert.Equal("*", actual.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task ServesConcurrentRequests()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = 0;
        var options = new MockServerOptions { Delay = async (_, cancellationToken) => { if (Interlocked.Increment(ref waiting) == 8) gate.TrySetResult(); await gate.Task.WaitAsync(cancellationToken); } };
        var route = Route("GET", "/item/{n}", "item {{n}}");
        route.Responses[0].DelayMilliseconds = 1;
        await using var mock = Start(new MockDefinition { Routes = [route] }, options: options);

        // Every request is held until all eight are in the server at once, so they cannot have been served one by one.
        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(n => mock.Client.GetStringAsync($"/item/{n}"))).WaitAsync(Deadline);
        Assert.Equal(Enumerable.Range(0, 8).Select(n => $"item {n}"), answers);
    }

    [Fact]
    public async Task StopsCleanlyAndFreesThePort()
    {
        var mock = Start(new MockDefinition { Routes = [Route("GET", "/", "hi")] });
        Assert.Equal("hi", await mock.Client.GetStringAsync("/"));
        var port = mock.Server.Port;
        Assert.NotEqual(0, port);

        // A connection that never sends anything does not hold the stop up.
        using var idle = new TcpClient();
        await idle.ConnectAsync(IPAddress.Loopback, port);
        await mock.Server.StopAsync();
        Assert.False(mock.Server.IsRunning);
        Assert.Null(mock.Server.BaseAddress);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => mock.Client.GetStringAsync("http://127.0.0.1:" + port + "/"));

        // The same port can be taken again, by the mock or anything else.
        mock.Server.Start(port);
        Assert.Equal(port, mock.Server.Port);
        Assert.Equal("hi", await mock.Client.GetStringAsync("/"));
        await mock.DisposeAsync();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        listener.Stop();
    }

    [Fact]
    public async Task StopWhileAnAnswerIsBeingLoggedEndsCleanly()
    {
        await using var server = new MockServer();
        using var isCutOff = new ManualResetEventSlim();
        var stopping = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.RequestHandled += _ =>
        {
            stopping.SetResult(server.StopAsync());
            isCutOff.Wait(Deadline);
        };
        server.Start();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port);
        await client.GetStream().WriteAsync("GET / HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"u8.ToArray());

        await ReadToEndAsync(client);
        isCutOff.Set();

        await await stopping.Task;
        Assert.False(server.IsRunning);
    }

    [Fact]
    public async Task ListensOnTheLoopbackAddressOnly()
    {
        await using var mock = Start(new MockDefinition());
        Assert.StartsWith("http://127.0.0.1:", mock.Address, StringComparison.Ordinal);
        Assert.True(MockServer.IsLoopbackHost("localhost:5000"));
        Assert.True(MockServer.IsLoopbackHost("[::1]:5000"));
        Assert.False(MockServer.IsLoopbackHost("127.0.0.1.attacker.example"));
    }

    [Fact]
    public async Task SurvivesMalformedRequestsAndRefusesForeignHosts()
    {
        await using var mock = Start(new MockDefinition { Routes = [Route("GET", "/ok", "fine")] });

        Assert.StartsWith("HTTP/1.1 400 ", await RawAsync(mock.Server.Port, "NOT A VALID REQUEST LINE AT ALL\r\n\r\n"), StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 400 ", await RawAsync(mock.Server.Port, "POST /ok HTTP/1.1\r\nHost: 127.0.0.1\r\nTransfer-Encoding: chunked\r\n\r\nzz\r\n"), StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 400 ", await RawAsync(mock.Server.Port, "POST /ok HTTP/1.1\r\nContent-Length: 5\r\nContent-Length: 6\r\n\r\nhello"), StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 431 ", await RawAsync(mock.Server.Port, "GET /ok HTTP/1.1\r\nX-Big: " + new string('a', 70_000) + "\r\n\r\n"), StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 403 ", await RawAsync(mock.Server.Port, "GET /ok HTTP/1.1\r\nHost: rebound.example:80\r\n\r\n"), StringComparison.Ordinal);
        // A client that sends half a request and stops sending.
        Assert.StartsWith("HTTP/1.1 400 ", await RawAsync(mock.Server.Port, "GET /ok HT", closeAfterSending: true), StringComparison.Ordinal);

        var head = await RawAsync(mock.Server.Port, "HEAD /ok HTTP/1.1\r\nHost: localhost\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200 ", head, StringComparison.Ordinal);
        Assert.Contains("Content-Length: 4\r\n", head, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\n", head, StringComparison.Ordinal);
        Assert.Equal("fine", await mock.Client.GetStringAsync("/ok"));
    }

    private static async Task<string> RawAsync(int port, string request, bool closeAfterSending = false)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        if (closeAfterSending) client.Client.Shutdown(SocketShutdown.Send);
        using var reader = new StreamReader(stream, Encoding.ASCII);
        return await reader.ReadToEndAsync().WaitAsync(Deadline);
    }

    [Fact]
    public async Task RoutesFromACollectionAnswerItsRequests()
    {
        var collection = new ApiCollection
        {
            Name = "Shop",
            Requests = [new ApiRequest { Name = "Order", Method = "get", Url = "{{baseUrl}}/orders/{id}" }],
            Folders = [new ApiFolder { Name = "Users", Requests = [new ApiRequest { Name = "User", Method = "PUT", Url = "https://api.example.com/v1/users/{{userId}}?full=true" }, new ApiRequest { Name = "Ping", Url = "{{baseUrl}}" }] }],
        };
        var routes = MockRouteBuilder.FromCollection(collection, request => request.Name == "Order" ? new MockResponse { StatusCode = 200, Body = """{"id":"{{id}}"}""" } : null);

        Assert.Equal(["GET /orders/{id}", "PUT /v1/users/{userId}", "GET /"], routes.Select(MockRouter.Label));
        Assert.All(routes, route => Assert.Equal("Shop", route.Source));
        Assert.Equal("Users / User", routes[1].Name);
        Assert.Equal("", routes[1].Responses.Single().Body);
        Assert.Equal(200, routes[1].Responses.Single().StatusCode);

        await using var mock = Start(new MockDefinition { Routes = routes });
        Assert.Equal("""{"id":"12"}""", await mock.Client.GetStringAsync("/orders/12"));
        using var put = await mock.Client.PutAsync("/v1/users/ann", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
    }

    private const string PetStore = """
        {
          "openapi": "3.0.3",
          "info": { "title": "Pets" },
          "paths": {
            "/pets/{petId}": {
              "get": {
                "summary": "Get a pet",
                "responses": {
                  "404": { "description": "Not found", "content": { "application/json": { "example": { "message": "No such pet" } } } },
                  "200": { "description": "The pet", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Pet" } } } }
                }
              },
              "delete": { "responses": { "204": { "description": "Deleted" } } }
            }
          },
          "components": { "schemas": { "Pet": { "type": "object", "properties": { "id": { "type": "integer" }, "name": { "type": "string", "example": "Rex" }, "secret": { "type": "string", "writeOnly": true } } } } }
        }
        """;

    [Fact]
    public async Task RoutesFromAnOpenAPIDescriptionAnswerWithExamplesAndSchemas()
    {
        var routes = MockRouteBuilder.FromOpenApi(JsonNode.Parse(PetStore)!);

        Assert.Equal(["GET /pets/{petId}", "DELETE /pets/{petId}"], routes.Select(MockRouter.Label));
        var get = routes[0];
        Assert.Equal(MockResponseRule.ByHeader, get.Rule);
        Assert.Equal([200, 404], get.Responses.Select(response => response.StatusCode));
        Assert.Equal("Pets", get.Source);
        Assert.Equal("Get a pet", get.Name);

        await using var mock = Start(new MockDefinition { Routes = routes });
        var pet = JsonNode.Parse(await mock.Client.GetStringAsync("/pets/1"))!;
        Assert.Equal("Rex", pet["name"]!.GetValue<string>());
        Assert.Null(pet["secret"]);
        using var missing = new HttpRequestMessage(HttpMethod.Get, "/pets/1");
        missing.Headers.Add("x-mock-response", "404");
        using var response = await mock.Client.SendAsync(missing);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("No such pet", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var deleted = await mock.Client.DeleteAsync("/pets/1");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task RouteEditsApplyWhileRunning()
    {
        await using var mock = Start(new MockDefinition { Routes = [Route("GET", "/v", "one")] });
        Assert.Equal("one", await mock.Client.GetStringAsync("/v"));
        mock.Server.Configure(new MockDefinition { Routes = [Route("GET", "/v", "two")] });
        Assert.Equal("two", await mock.Client.GetStringAsync("/v"));
    }

    private static async Task ReadToEndAsync(TcpClient client)
    {
        var buffer = new byte[4096];
        try
        {
            while (await client.GetStream().ReadAsync(buffer) > 0)
            {
            }
        }
        catch (IOException)
        {
            // Closing the connection on the server's side can also reset it.
        }
    }
}
