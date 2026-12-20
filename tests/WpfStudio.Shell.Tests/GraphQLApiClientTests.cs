using System.Net;
using System.Net.Sockets;
using System.Text;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

public sealed class GraphQLApiClientTests : IAsyncLifetime
{
    private const string Introspection = """
        {"data":{"__schema":{
          "queryType":{"name":"Query"},"mutationType":null,"subscriptionType":null,
          "types":[
            {"kind":"OBJECT","name":"Query","description":"Entry points.","fields":[
              {"name":"hero","description":"A hero by id.","args":[{"name":"id","description":"","type":{"kind":"NON_NULL","name":null,"ofType":{"kind":"SCALAR","name":"ID","ofType":null}},"defaultValue":null}],
               "type":{"kind":"OBJECT","name":"Character","ofType":null},"isDeprecated":false,"deprecationReason":null},
              {"name":"version","description":"The server's version.","args":[],"type":{"kind":"SCALAR","name":"String","ofType":null},"isDeprecated":false,"deprecationReason":null}],
             "inputFields":null,"interfaces":[],"enumValues":null,"possibleTypes":null},
            {"kind":"OBJECT","name":"Character","description":"Someone in the story.","fields":[
              {"name":"id","description":"","args":[],"type":{"kind":"NON_NULL","name":null,"ofType":{"kind":"SCALAR","name":"ID","ofType":null}},"isDeprecated":false,"deprecationReason":null},
              {"name":"name","description":"What everyone calls them.","args":[],"type":{"kind":"SCALAR","name":"String","ofType":null},"isDeprecated":false,"deprecationReason":null}],
             "inputFields":null,"interfaces":[],"enumValues":null,"possibleTypes":null},
            {"kind":"SCALAR","name":"ID","description":"","fields":null,"inputFields":null,"interfaces":null,"enumValues":null,"possibleTypes":null},
            {"kind":"SCALAR","name":"String","description":"","fields":null,"inputFields":null,"interfaces":null,"enumValues":null,"possibleTypes":null}],
          "directives":[]}}}
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-GraphQLApiClientTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);
    private readonly List<ApiClientViewModel> _clients = [];

    private async Task<ApiClientViewModel> ClientAsync()
    {
        var client = new ApiClientViewModel(new ApiStore(_root, PlainSecretProtector.Instance), _proxy, _dialogs, _dialogs, _desktop, _desktop);
        _clients.Add(client);
        await client.InitializeAsync();
        return client;
    }

    private async Task<ApiRequestTabViewModel> GraphQLTabAsync(ApiClientViewModel client, string address)
    {
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.BodyEditor.BodyMode = BodyMode.GraphQL;
        tab.UrlText = address;
        tab.BodyEditor.GraphQL.Activate();
        await tab.BodyEditor.GraphQL.AnalyzeNowAsync();
        return tab;
    }

    [Fact]
    public async Task FetchingTheSchemaSendsTheRequestsHeadersAndKeepsItForTheEndpointWithoutThem()
    {
        await using var server = new GraphQLTestServer(Introspection);
        var client = await ClientAsync();
        var tab = await GraphQLTabAsync(client, server.Address + "/graphql?key=1");
        tab.Headers.Rows[0].Key = "Authorization";
        tab.Headers.Rows[0].Value = "Bearer s3cret-token";
        Assert.False(tab.BodyEditor.GraphQL.HasSchema);
        tab.BodyEditor.Body = "{ version }";

        await tab.BodyEditor.GraphQL.FetchSchemaCommand.ExecuteAsync(null);

        Assert.True(tab.BodyEditor.GraphQL.HasSchema, tab.BodyEditor.GraphQL.SchemaStatus);
        Assert.Contains("fetched", tab.BodyEditor.GraphQL.SchemaStatus, StringComparison.Ordinal);
        var (head, body) = Assert.Single(server.Requests);
        Assert.StartsWith("POST /graphql?key=1 ", head, StringComparison.Ordinal);
        Assert.Contains("Authorization: Bearer s3cret-token", head, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"operationName\":\"IntrospectionQuery\"", body, StringComparison.Ordinal);
        Assert.Contains("__schema", body, StringComparison.Ordinal);
        // The request itself is unchanged by the fetch.
        Assert.Equal(BodyMode.GraphQL, tab.BodyEditor.BodyMode);
        Assert.Equal("{ version }", tab.BodyEditor.Body);

        var kept = Directory.GetFiles(Path.Combine(_root, "graphql-schemas"));
        Assert.Single(kept);
        var keptText = await File.ReadAllTextAsync(kept[0]);
        Assert.DoesNotContain("s3cret-token", keptText, StringComparison.Ordinal);
        Assert.DoesNotContain("key=1", keptText, StringComparison.Ordinal);

        // Another session finds the schema for the same endpoint without asking the server.
        await client.DisposeAsync();
        var again = await ClientAsync();
        var other = await GraphQLTabAsync(again, server.Address + "/graphql");
        await WaitForAsync(() => other.BodyEditor.GraphQL.HasSchema);
        Assert.Single(server.Requests);
        Assert.Equal("Query", Assert.IsType<GraphQLExplorerViewModel>(other.BodyEditor.GraphQL.Explorer).Roots[0].Label);
    }

    [Fact]
    public async Task SwitchingTheEnvironmentLooksTheSchemaUpForTheEndpointItNowResolvesTo()
    {
        await using var server = new GraphQLTestServer(Introspection);
        var client = await ClientAsync();
        var local = new ApiEnvironment { Name = "Local", Variables = [new KeyValue("baseUrl", server.Address)] };
        // Port 9 on loopback: nothing is sent there, the address only has to resolve to another endpoint.
        var staging = new ApiEnvironment { Name = "Staging", Variables = [new KeyValue("baseUrl", "http://127.0.0.1:9")] };
        var secret = new ApiEnvironment { Name = "Secret", Variables = [new KeyValue("baseUrl", "http://127.0.0.1:10") { Secret = true }] };
        var other = new ApiEnvironment { Name = "Other secret", Variables = [new KeyValue("baseUrl", server.Address) { Secret = true }] };
        foreach (var environment in new[] { local, staging, secret, other }) client.Environments.Add(environment);
        client.ActiveEnvironment = local;
        var tab = await GraphQLTabAsync(client, "{{baseUrl}}/graphql");
        await tab.BodyEditor.GraphQL.FetchSchemaCommand.ExecuteAsync(null);
        Assert.True(tab.BodyEditor.GraphQL.HasSchema, tab.BodyEditor.GraphQL.SchemaStatus);

        client.ActiveEnvironment = staging;
        await WaitForAsync(() => !tab.BodyEditor.GraphQL.HasSchema);
        Assert.Null(tab.BodyEditor.GraphQL.Explorer);
        client.ActiveEnvironment = local;
        await WaitForAsync(() => tab.BodyEditor.GraphQL.HasSchema);

        // A secret base address shows masked in the preview, which then does not change; the switch is still seen.
        client.ActiveEnvironment = other;
        await WaitForAsync(() => tab.BodyEditor.GraphQL.HasSchema);
        client.ActiveEnvironment = secret;
        await WaitForAsync(() => !tab.BodyEditor.GraphQL.HasSchema);
        client.ActiveEnvironment = other;
        await WaitForAsync(() => tab.BodyEditor.GraphQL.HasSchema);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task AVariableChangedWithoutTypingLooksTheSchemaUpForTheNewEndpoint()
    {
        await using var server = new GraphQLTestServer(Introspection);
        var client = await ClientAsync();
        var local = new ApiEnvironment { Name = "Local", Variables = [new KeyValue("baseUrl", server.Address)] };
        client.Environments.Add(local);
        client.ActiveEnvironment = local;
        var tab = await GraphQLTabAsync(client, "{{baseUrl}}/graphql");
        await tab.BodyEditor.GraphQL.FetchSchemaCommand.ExecuteAsync(null);
        Assert.True(tab.BodyEditor.GraphQL.HasSchema, tab.BodyEditor.GraphQL.SchemaStatus);

        // As when the mock server points the environment at itself: the variable changes and the previews are resolved again.
        local.Variables[0].Value = "http://127.0.0.1:9";
        tab.PreviewVariables();
        await WaitForAsync(() => !tab.BodyEditor.GraphQL.HasSchema);
        local.Variables[0].Value = server.Address;
        tab.PreviewVariables();
        await WaitForAsync(() => tab.BodyEditor.GraphQL.HasSchema);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task AServerWithIntrospectionTurnedOffSaysWhatToDoInstead()
    {
        await using var server = new GraphQLTestServer("""{"errors":[{"message":"GraphQL introspection is not allowed"}]}""");
        var client = await ClientAsync();
        var tab = await GraphQLTabAsync(client, server.Address + "/graphql");

        await tab.BodyEditor.GraphQL.FetchSchemaCommand.ExecuteAsync(null);

        Assert.False(tab.BodyEditor.GraphQL.HasSchema);
        Assert.Contains("introspection is not allowed", tab.BodyEditor.GraphQL.SchemaStatus, StringComparison.Ordinal);
        Assert.Contains("Load schema file", tab.BodyEditor.GraphQL.SchemaStatus, StringComparison.Ordinal);
        Assert.Contains("not fetched", client.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheQueryIsCheckedAgainstTheSchemaWithPositions()
    {
        await using var server = new GraphQLTestServer(Introspection);
        var client = await ClientAsync();
        var tab = await GraphQLTabAsync(client, server.Address + "/graphql");
        tab.BodyEditor.Body = "{ version(";
        await tab.BodyEditor.GraphQL.AnalyzeNowAsync();
        Assert.NotEmpty(tab.BodyEditor.GraphQL.Diagnostics);
        Assert.Contains("problem", tab.BodyEditor.GraphQL.ProblemSummary, StringComparison.Ordinal);

        await tab.BodyEditor.GraphQL.FetchSchemaCommand.ExecuteAsync(null);
        tab.BodyEditor.Body = "{ hero(id: 1) { nmae } }";
        await tab.BodyEditor.GraphQL.AnalyzeNowAsync();

        var problem = Assert.Single(tab.BodyEditor.GraphQL.Diagnostics);
        Assert.Contains("name", problem.Message, StringComparison.Ordinal);
        Assert.Equal(tab.BodyEditor.Body.IndexOf("nmae", StringComparison.Ordinal), problem.Start);
        Assert.Contains("line 1", tab.BodyEditor.GraphQL.ProblemSummary, StringComparison.Ordinal);

        var completion = tab.BodyEditor.GraphQL.Complete("{ hero(id: 1) { n } }", "{ hero(id: 1) { n".Length);
        Assert.Contains(completion.Items, item => item.Label == "name");
        Assert.DoesNotContain(completion.Items, item => item.Label == "version");
    }

    [Fact]
    public async Task TickingAFieldBuildsTheQueryAndARequiredArgumentBecomesAVariable()
    {
        await using var server = new GraphQLTestServer(Introspection);
        var client = await ClientAsync();
        var tab = await GraphQLTabAsync(client, server.Address + "/graphql");
        await tab.BodyEditor.GraphQL.FetchSchemaCommand.ExecuteAsync(null);
        var explorer = tab.BodyEditor.GraphQL.Explorer!;
        var query = explorer.Roots[0];
        Assert.True(query.IsExpanded);
        var hero = query.Children.Single(node => node.Label == "hero");
        Assert.True(Assert.Single(hero.Children).IsPlaceholder);

        hero.IsChecked = true;

        Assert.Contains("$id: ID!", tab.BodyEditor.Body, StringComparison.Ordinal);
        Assert.Contains("hero(id: $id)", tab.BodyEditor.Body, StringComparison.Ordinal);
        Assert.Contains("\"id\"", tab.BodyEditor.GraphQLVariables, StringComparison.Ordinal);
        Assert.Contains("$id", client.Status, StringComparison.Ordinal);

        await tab.BodyEditor.GraphQL.AnalyzeNowAsync();
        Assert.Empty(tab.BodyEditor.GraphQL.Diagnostics);
        hero.IsExpanded = true;
        var name = hero.Children.Single(node => node.Label == "name");
        Assert.False(name.IsChecked);
        name.IsChecked = true;
        await tab.BodyEditor.GraphQL.AnalyzeNowAsync();
        Assert.Contains("name", tab.BodyEditor.Body, StringComparison.Ordinal);
        Assert.True(name.IsChecked);

        // Typing in the query moves the ticks with it, and unticking takes the field and its variable away.
        tab.BodyEditor.Body = tab.BodyEditor.Body.Replace("name", "", StringComparison.Ordinal);
        await tab.BodyEditor.GraphQL.AnalyzeNowAsync();
        Assert.False(name.IsChecked);
        Assert.True(hero.IsChecked);
        hero.IsChecked = false;
        Assert.DoesNotContain("hero", tab.BodyEditor.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("$id", tab.BodyEditor.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheChosenOperationIsSentAsOperationNameAndKept()
    {
        await using var server = new GraphQLTestServer("""{"data":{"version":"1"}}""");
        var client = await ClientAsync();
        var tab = await GraphQLTabAsync(client, server.Address + "/graphql");
        tab.BodyEditor.Body = "query First { version }\nquery Second { version }";
        await tab.BodyEditor.GraphQL.AnalyzeNowAsync();

        Assert.Equal(["First", "Second"], tab.BodyEditor.GraphQL.Operations);
        Assert.True(tab.BodyEditor.GraphQL.HasOperationChoice);
        Assert.Equal("First", tab.BodyEditor.GraphQL.SelectedOperation);
        tab.BodyEditor.GraphQL.SelectedOperation = "Second";
        Assert.Equal("Second", tab.BodyEditor.GraphQLOperation);

        await tab.SendCommand.ExecuteAsync(null);
        var (_, body) = Assert.Single(server.Requests);
        Assert.Contains("\"operationName\":\"Second\"", body, StringComparison.Ordinal);

        await client.DisposeAsync();
        var reopened = Assert.Single((await ClientAsync()).Tabs);
        Assert.Equal("Second", reopened.BodyEditor.GraphQLOperation);
        Assert.Equal("Second", reopened.ToModel().GraphQLOperation);
    }

    [Fact]
    public async Task ChoosingTheGraphQLBodyMakesAGetRequestAPostAndGetStillSendsInTheAddress()
    {
        await using var server = new GraphQLTestServer("""{"data":{"version":"1"}}""");
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        Assert.Equal("GET", tab.Method);

        // A new request is a GET; the GraphQL body makes it a POST and says so.
        tab.BodyEditor.BodyMode = BodyMode.GraphQL;
        Assert.Equal("POST", tab.Method);
        Assert.Contains("POST", client.Status, StringComparison.Ordinal);

        tab.UrlText = server.Address + "/graphql";
        tab.BodyEditor.Body = "query Version { version }";
        await tab.SendCommand.ExecuteAsync(null);
        var (postHead, postBody) = Assert.Single(server.Requests);
        Assert.StartsWith("POST /graphql ", postHead, StringComparison.Ordinal);
        Assert.Contains("\"query\":\"query Version { version }\"", postBody, StringComparison.Ordinal);

        // GET chosen afterwards stays, and puts the query in the address with no body.
        tab.Method = "GET";
        Assert.Equal(BodyMode.GraphQL, tab.BodyEditor.BodyMode);
        await tab.SendCommand.ExecuteAsync(null);
        Assert.Equal(2, server.Requests.Count);
        var (getHead, getBody) = server.Requests.Last();
        Assert.StartsWith("GET /graphql?query=", getHead, StringComparison.Ordinal);
        Assert.Equal("", getBody);

        // A request saved as a GET is loaded as a GET.
        await client.DisposeAsync();
        var reopened = Assert.Single((await ClientAsync()).Tabs);
        Assert.Equal(BodyMode.GraphQL, reopened.BodyEditor.BodyMode);
        Assert.Equal("GET", reopened.Method);
    }

    [Fact]
    public async Task ASubscriptionSaysItIsNotSentFromHereAndPrettifyLaysTheQueryOut()
    {
        var client = await ClientAsync();
        var tab = await GraphQLTabAsync(client, "https://api.example.com/graphql");
        tab.BodyEditor.Body = "subscription Ticks { tick }";
        await tab.BodyEditor.GraphQL.AnalyzeNowAsync();
        Assert.Contains("Subscriptions are not sent", tab.BodyEditor.GraphQL.SubscriptionNote, StringComparison.Ordinal);

        tab.BodyEditor.Body = "query Q { me { id name } }";
        await tab.BodyEditor.GraphQL.AnalyzeNowAsync();
        Assert.Equal("", tab.BodyEditor.GraphQL.SubscriptionNote);
        tab.BodyEditor.GraphQL.PrettifyCommand.Execute(null);
        Assert.Equal("query Q {\n  me {\n    id\n    name\n  }\n}", tab.BodyEditor.Body.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task TheExplorerSearchFindsFieldsAndDescribesWhatIsSelected()
    {
        var previous = GraphQLExplorerViewModel.SearchDelay;
        GraphQLExplorerViewModel.SearchDelay = TimeSpan.Zero;
        try
        {
            await using var server = new GraphQLTestServer(Introspection);
            var client = await ClientAsync();
            var tab = await GraphQLTabAsync(client, server.Address + "/graphql");
            await tab.BodyEditor.GraphQL.FetchSchemaCommand.ExecuteAsync(null);
            var explorer = tab.BodyEditor.GraphQL.Explorer!;

            explorer.Search = "NAME";
            Assert.True(explorer.IsSearching);
            await WaitForAsync(() => explorer.Results.Count > 0);
            var result = Assert.Single(explorer.Results);
            Assert.Equal("Character.name", result.Label);
            explorer.Selected = result;
            Assert.Equal("Character.name", explorer.DetailsTitle);
            Assert.Contains("What everyone calls them.", explorer.Details, StringComparison.Ordinal);

            explorer.Search = "zzz";
            await WaitForAsync(() => explorer.ResultNote.Length > 0);
            Assert.Empty(explorer.Results);

            explorer.Search = "";
            Assert.False(explorer.IsSearching);
            explorer.Selected = explorer.Roots[0].Children.Single(node => node.Label == "hero");
            Assert.Contains("required", explorer.Details, StringComparison.Ordinal);
        }
        finally
        {
            GraphQLExplorerViewModel.SearchDelay = previous;
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The condition did not become true.");
            await Task.Delay(20);
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var client in _clients) await client.DisposeAsync();
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    /// <summary>Answers every request on the loopback interface with the same JSON, keeping each request's head and body.</summary>
    private sealed class GraphQLTestServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;
        private readonly string _answer;

        public GraphQLTestServer(string answer)
        {
            _answer = answer;
            _listener.Start();
            _loop = ServeAsync();
        }

        public System.Collections.Concurrent.ConcurrentQueue<(string Head, string Body)> Requests { get; } = new();
        public string Address => "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;

        private async Task ServeAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    return;
                }
                using (client)
                {
                    var stream = client.GetStream();
                    var received = new List<byte>();
                    var buffer = new byte[8192];
                    int headEnd;
                    while ((headEnd = IndexOfBlankLine(received)) < 0)
                    {
                        var read = await stream.ReadAsync(buffer, _stop.Token);
                        if (read == 0) break;
                        received.AddRange(buffer.AsSpan(0, read));
                    }
                    if (headEnd < 0) continue;
                    var head = Encoding.ASCII.GetString([.. received.Take(headEnd)]);
                    var length = head.Split("\r\n").Select(line => line.Split(':', 2)).Where(parts => parts.Length == 2 && parts[0].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                        .Select(parts => int.Parse(parts[1].Trim(), System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
                    while (received.Count < headEnd + 4 + length)
                    {
                        var read = await stream.ReadAsync(buffer, _stop.Token);
                        if (read == 0) break;
                        received.AddRange(buffer.AsSpan(0, read));
                    }
                    Requests.Enqueue((head, Encoding.UTF8.GetString([.. received.Skip(headEnd + 4)])));
                    var response = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(_answer)}\r\nConnection: close\r\n\r\n{_answer}";
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(response), _stop.Token);
                }
            }
        }

        private static int IndexOfBlankLine(List<byte> bytes)
        {
            for (var i = 0; i + 3 < bytes.Count; i++)
                if (bytes[i] == '\r' && bytes[i + 1] == '\n' && bytes[i + 2] == '\r' && bytes[i + 3] == '\n') return i;
            return -1;
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            try
            {
                await _loop;
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException or IOException) { }
            _stop.Dispose();
        }
    }
}
