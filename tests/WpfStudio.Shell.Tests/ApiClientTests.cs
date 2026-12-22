using System.Net;
using System.Net.Sockets;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.CodeGeneration;
using WpfStudio.Api.Export;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.App.Services;
using WpfStudio.Core;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

public sealed class ApiClientTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiClientTests-" + Guid.NewGuid().ToString("N"));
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

    [Fact]
    public async Task TheAddressBarAndTheParamsTableEditTheSameQuery()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.UrlText = "https://api.example.com/pets/{petId}?limit=5&tag=dog";

        Assert.Equal(["limit=5", "tag=dog"], tab.Query.ToModels().Select(row => row.Key + "=" + row.Value));
        Assert.Equal("petId", Assert.Single(tab.PathParameters.ToModels()).Key);
        Assert.True(tab.IsDirty);

        tab.Query.Rows[0].Enabled = false;
        Assert.Equal("https://api.example.com/pets/{petId}?tag=dog", tab.UrlText);
        tab.Query.Rows[^1].Key = "page";
        Assert.Equal("https://api.example.com/pets/{petId}?tag=dog&page", tab.UrlText);
        // The disabled row stays in the table, though the address bar leaves it out.
        tab.UrlText = "https://api.example.com/pets/{petId}?tag=cat";
        Assert.Equal(["tag=cat:True", "limit=5:False"], tab.Query.ToModels().Select(row => $"{row.Key}={row.Value}:{row.Enabled}"));
    }

    [Fact]
    public async Task SavingANewRequestAsksWhereAndCanCreateACollection()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.Name = "List pets";
        tab.UrlText = "https://api.example.com/pets";

        var saving = tab.SaveCommand.ExecuteAsync(null);
        var dialog = Assert.IsType<SaveRequestViewModel>(client.SaveDialog);
        dialog.SelectedTarget = dialog.Targets[^1];
        Assert.True(dialog.IsNewCollection);
        dialog.NewCollectionName = "Pet store";
        dialog.SaveCommand.Execute(null);
        await saving;

        var collection = Assert.Single(client.Collections);
        Assert.Equal("Pet store", collection.Name);
        var saved = Assert.Single(collection.Requests);
        Assert.Equal(("List pets", "https://api.example.com/pets"), (saved.Name, saved.Url));
        Assert.False(tab.IsDirty);
        Assert.Equal(saved.Id, tab.SavedRequestId);
        Assert.Null(client.SaveDialog);
        Assert.True(File.Exists(Path.Combine(_root, "collections", collection.Id + ".json")));

        // Saving again writes into the same request without asking.
        tab.UrlText = "https://api.example.com/pets?limit=1";
        await tab.SaveCommand.ExecuteAsync(null);
        Assert.Null(client.SaveDialog);
        Assert.Equal("limit", Assert.Single(Assert.Single(client.Collections).Requests).Query.Single().Key);
    }

    [Fact]
    public async Task OpenTabsAndTheirUnsavedEditsComeBack()
    {
        var first = await ClientAsync();
        first.NewRequestCommand.Execute(null);
        first.SelectedTab!.UrlText = "https://api.example.com/draft?x=1";
        first.SelectedTab.BodyEditor.BodyMode = BodyMode.Json;
        first.SelectedTab.BodyEditor.Body = """{"a":1}""";
        await first.DisposeAsync();

        var second = await ClientAsync();
        var tab = Assert.Single(second.Tabs);
        Assert.Equal("https://api.example.com/draft?x=1", tab.UrlText);
        Assert.Equal((BodyMode.Json, """{"a":1}"""), (tab.BodyEditor.BodyMode, tab.BodyEditor.Body));
        Assert.True(tab.IsDirty);
        Assert.Same(tab, second.SelectedTab);
    }

    [Fact]
    public async Task AFailedSendExplainsItselfAndIsKeptInHistory()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.UrlText = "{{baseUrl}}/pets";
        await tab.SendCommand.ExecuteAsync(null);

        Assert.True(tab.Response!.HasError);
        Assert.Contains("{{baseUrl}}", tab.Response.Error, StringComparison.Ordinal);
        var entry = Assert.Single(client.History);
        Assert.Null(entry.StatusCode);
        client.OpenHistoryCommand.Execute(entry);
        Assert.Equal(2, client.Tabs.Count);
        Assert.Equal("{{baseUrl}}/pets", client.SelectedTab!.UrlText);
    }

    [Fact]
    public async Task ARequestSaysWhichProxyItUsesAndFollowsSettings()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        Assert.Contains("No proxy", tab.Proxy.Effective, StringComparison.Ordinal);
        Assert.Contains("Settings", tab.Proxy.Effective, StringComparison.Ordinal);

        _proxy.Update(new ProxyConfiguration(ProxyMode.Manual, "proxy.example.com:8080"));
        Assert.Contains("proxy.example.com:8080", tab.Proxy.Effective, StringComparison.Ordinal);
        Assert.Contains("proxy.example.com:8080", client.ProxySummary, StringComparison.Ordinal);

        tab.Proxy.Mode = ProxyOverrideMode.None;
        Assert.Contains("this request", tab.Proxy.Effective, StringComparison.Ordinal);
        Assert.Equal(ProxyOverrideMode.None, tab.ToModel().Proxy.Mode);
    }

    [Fact]
    public async Task ModelsAreGeneratedFromAJsonBodyAndSavedWhereAsked()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.Name = "Create pet";
        tab.BodyEditor.BodyMode = BodyMode.Json;
        tab.BodyEditor.Body = """{ "id": 1, "name": "Rex", "tags": [ { "label": "good" } ] }""";
        tab.GenerateModelsCommand.Execute(null);

        var generator = client.CodeGenerator;
        await WaitForAsync(() => generator.IsOpen && generator.Preview.Contains("class CreatePetRequest", StringComparison.Ordinal));
        Assert.Equal(CodeSource.Sample, generator.Source);
        Assert.Contains("[JsonPropertyName(\"name\")]", generator.Preview, StringComparison.Ordinal);

        generator.Framework = JsonFramework.NewtonsoftJson;
        await WaitForAsync(() => generator.Preview.Contains("[JsonProperty(\"name\")]", StringComparison.Ordinal));
        generator.Layout = FileLayout.FilePerType;
        generator.OutputDirectory = Path.Combine(_root, "Models");
        generator.FileName = "Pets.cs";
        generator.OpenAfterSaving = false;
        await generator.SaveCommand.ExecuteAsync(null);

        Assert.True(File.Exists(Path.Combine(_root, "Models", "CreatePetRequest.cs")));
        Assert.True(File.Exists(Path.Combine(_root, "Models", "Tag.cs")));
        Assert.True(File.Exists(Path.Combine(_root, "Models", "Pets.cs")));
        Assert.Contains("Newtonsoft.Json", await File.ReadAllTextAsync(Path.Combine(_root, "Models", "Tag.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheNamespaceBoxOffersEachProjectsModelsNamespaceAndKeepsOneTypedBefore()
    {
        var client = await ClientAsync();
        WpfStudio.Contracts.WorkspaceProject Project(string name, bool executable) => new(name, name, Path.Combine(_root, name, name + ".csproj"), "net10.0", null, executable, []);
        client.SetWorkspace(new(Path.Combine(_root, "Shop.slnx"), "10.0.100", [Project("Shop.Core", false), Project("Shop.App", true)], []));
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.BodyEditor.BodyMode = BodyMode.Json;
        tab.BodyEditor.Body = """{ "id": 1 }""";
        tab.GenerateModelsCommand.Execute(null);
        var generator = client.CodeGenerator;
        await WaitForAsync(() => generator.IsOpen);

        // The program's project first: its namespace is the one the generator starts with.
        Assert.Equal(["Shop.App.Models", "Shop.Core.Models"], generator.NamespaceChoices.Items);
        Assert.Equal("Shop.App.Models", generator.NamespaceChoices.Text);
        generator.NamespaceChoices.Text = "Shop.Contracts";
        Assert.Equal("Shop.Contracts", generator.Namespace);
        await WaitForAsync(() => generator.Preview.Contains("namespace Shop.Contracts", StringComparison.Ordinal));

        // A namespace typed before is kept when the generator opens again, beside the same list.
        await generator.CloseCommand.ExecuteAsync(null);
        tab.GenerateModelsCommand.Execute(null);
        await WaitForAsync(() => generator.IsOpen);
        Assert.Equal("Shop.Contracts", generator.NamespaceChoices.Text);
        Assert.Equal(["Shop.App.Models", "Shop.Core.Models"], generator.NamespaceChoices.Items);
    }

    [Fact]
    public void NetworkSettingsApplyAtOnceAndKeepThePasswordProtected()
    {
        var proxy = new StudioWebProxy();
        var network = new NetworkPreferences(proxy, PlainSecretProtector.Instance);
        var changes = 0;
        network.Changed += () => changes++;
        network.Mode = ProxyMode.Manual;
        network.Address = "proxy.corp.example.com:3128";
        // Made fresh each run: literals would read as a leaked credential to secret scanners.
        var (user, password) = ("user-" + Guid.NewGuid().ToString("N")[..8], "proxy-" + Guid.NewGuid().ToString("N")[..12]);
        network.UserName = user;
        network.Password = password;

        Assert.Equal(new Uri("http://proxy.corp.example.com:3128/"), proxy.GetProxy(new Uri("https://api.example.com/")));
        Assert.Equal(password, proxy.Credentials!.GetCredential(new Uri("https://api.example.com/"), "Basic")!.Password);
        Assert.True(changes >= 4);

        var saved = network.ToSettings();
        Assert.Equal(("proxy.corp.example.com:3128", user), (saved.ProxyAddress, saved.ProxyUserName));
        var restored = new NetworkPreferences(new StudioWebProxy(), PlainSecretProtector.Instance);
        restored.Load(saved);
        Assert.Equal((ProxyMode.Manual, password), (restored.Mode, restored.Password));
        Assert.Contains("proxy.corp.example.com", restored.Summary, StringComparison.Ordinal);

        network.Address = "not a proxy://";
        Assert.NotEmpty(network.AddressError);
        // An unusable address sends requests straight to the server rather than breaking them all.
        Assert.True(proxy.IsBypassed(new Uri("https://api.example.com/")));
    }

    [Fact]
    public async Task TheShellSavesAndRestoresTheNetworkSettings()
    {
        await using var test = new ShellTestContext();
        await test.Shell.InitializeAsync([]);
        test.Shell.Network.Mode = ProxyMode.None;
        await test.Shell.TryCloseAsync();
        var settings = await new SettingsStore(Path.Combine(test.Root, "state")).LoadAsync();
        Assert.Equal(ProxyMode.None, settings.Network.ProxyMode);
    }

    [Fact]
    public async Task TestsAndCapturesShowTheirResultsAndCapturedValuesGoToTheEnvironment()
    {
        await using var server = new JsonServer("""{"token":"abc123","items":[1,2]}""");
        var client = await ClientAsync();
        var environment = new ApiEnvironment { Name = "Local" };
        client.Environments.Add(environment);
        client.ActiveEnvironment = environment;
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.UrlText = server.Address + "/sign-in";
        tab.Checks.Add(new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.Equals, Expected = "200" });
        tab.Checks.Add(new ResponseTest { Subject = TestSubject.JsonValue, Target = "$.items", Operator = TestOperator.HasLength, Expected = "3" });
        tab.Checks.Add(new ResponseCapture { Variable = "accessToken", Source = CaptureSource.JsonValue, Expression = "$.token", Secret = true });

        await tab.SendCommand.ExecuteAsync(null);

        Assert.Equal("1 of 2 tests passed", tab.Response!.ChecksSummary);
        Assert.Equal([CheckState.Passed, CheckState.Failed], tab.Checks.Tests.Select(row => row.State));
        Assert.Equal(CheckState.Passed, Assert.Single(tab.Checks.Captures).State);
        Assert.DoesNotContain("abc123", tab.Checks.Captures[0].ResultText, StringComparison.Ordinal);
        Assert.Equal(ApiRequestTabViewModel.TestsSection, tab.ResponseSection);
        var stored = Assert.Single(environment.Variables);
        Assert.Equal(("accessToken", "abc123", true), (stored.Key, stored.Value, stored.Secret));
        // The JSON target and the capture's expression now suggest the paths the response held.
        Assert.Equal(["$.token", "$.items", "$.items[0]"], tab.Checks.Tests[1].TargetSuggestions);
        Assert.Equal(["$.token", "$.items", "$.items[0]"], tab.Checks.Captures[0].ExpressionSuggestions);

        // Editing a test clears its result, and the tests are kept with the request.
        tab.Checks.Tests[1].Expected = "2";
        Assert.Equal(CheckState.None, tab.Checks.Tests[1].State);
        Assert.Equal(2, tab.ToModel().Tests.Count);
        Assert.Equal("$.token", Assert.Single(tab.ToModel().Captures).Expression);
    }

    [Fact]
    public void TargetsSuggestTheLastResponseHeadersOrPathsForTheSubjectWithoutEditingTheRequest()
    {
        var messenger = new WeakReferenceMessenger();
        using var checks = new ChecksEditorViewModel(messenger);
        var edits = 0;
        // The test itself is the recipient: the messenger holds recipients weakly, and a local nobody reads again can be
        // collected, which would leave the assertions below passing without a listener.
        messenger.Register<ApiClientTests, ChecksChangedMessage>(this, (_, message) =>
        {
            if (ReferenceEquals(message.Source, checks))
            {
                edits++;
            }
        });
        checks.Add(new ResponseTest { Subject = TestSubject.Header, Target = "", Operator = TestOperator.Exists });
        Assert.NotEqual(0, edits);
        var row = checks.Tests[0];
        edits = 0;
        // Before any response, common headers are offered.
        Assert.Contains("Content-Type", row.TargetSuggestions);

        checks.ShowTargets(new WpfStudio.Api.Testing.ResponseTargets(["ETag", "X-Trace"], ["$.id"]));
        // A response arriving does not edit the request.
        Assert.Equal(0, edits);
        Assert.Equal(["ETag", "X-Trace"], row.TargetSuggestions);
        row.Subject = TestSubject.JsonValue;
        Assert.Equal(["$.id"], row.TargetSuggestions);
        // A target that a newer response lacks stays in the list, so the dropdown does not clear it.
        row.Target = "$.id";
        checks.ShowTargets(new WpfStudio.Api.Testing.ResponseTargets([], ["$.name"]));
        Assert.Equal(["$.id", "$.name"], row.TargetSuggestions);
        Assert.Equal("$.id", row.Target);
        // So does a target when the response has nothing to suggest at all, as a body that is not JSON has not.
        checks.ShowTargets(new WpfStudio.Api.Testing.ResponseTargets([], []));
        Assert.Equal(["$.id"], row.TargetSuggestions);
        Assert.Equal("$.id", row.Target);
        row.Subject = TestSubject.Status;
        Assert.Empty(row.TargetSuggestions);
        // Rows added later suggest the same.
        checks.ShowTargets(new WpfStudio.Api.Testing.ResponseTargets(["ETag", "X-Trace"], ["$.id"]));
        checks.Add(new ResponseCapture { Source = CaptureSource.Header });
        Assert.Equal(["ETag", "X-Trace"], checks.Captures[0].ExpressionSuggestions);
    }

    [Fact]
    public async Task CopyAsLeavesCredentialsOutUnlessAskedAndCanWriteEachLanguage()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.UrlText = "https://api.example.com/items";
        tab.Auth.Kind = AuthKind.Bearer;
        tab.Auth.Token = "s3cret-token";

        foreach (var target in Enum.GetValues<SnippetTarget>())
        {
            tab.Settings.CopyTarget = target;
            tab.CopyAsCommand.Execute(null);
            Assert.Contains("api.example.com/items", _desktop.Copied[^1], StringComparison.Ordinal);
            Assert.DoesNotContain("s3cret-token", _desktop.Copied[^1], StringComparison.Ordinal);
        }

        tab.Settings.CopyWithCredentials = true;
        tab.CopyAsCommand.Execute(null);
        Assert.Contains("s3cret-token", _desktop.Copied[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACurlCommandOnTheClipboardOpensAsANewRequest()
    {
        var client = await ClientAsync();
        _desktop.ClipboardText = """curl -X POST 'https://api.example.com/items?draft=1' -H 'Content-Type: application/json' -d '{"name":"pen"}'""";

        await client.ImportCurlCommand.ExecuteAsync(null);

        var tab = Assert.Single(client.Tabs);
        Assert.Equal(("POST", "https://api.example.com/items?draft=1"), (tab.Method, tab.UrlText));
        Assert.Equal((BodyMode.Json, """{"name":"pen"}"""), (tab.BodyEditor.BodyMode, tab.BodyEditor.Body));
        Assert.True(tab.IsDirty);
    }

    [Fact]
    public async Task TheRunnerSendsACollectionInOrderAndKeepsWhatItCaptured()
    {
        await using var server = new JsonServer("""{"token":"run-token"}""");
        var client = await ClientAsync();
        _dialogs.Prompts.Enqueue("Runs");
        await client.NewCollectionCommand.ExecuteAsync(null);
        var collection = Assert.Single(client.Collections);
        collection.Variables[0].Value = server.Address;
        collection.Requests.Add(new ApiRequest
        {
            Name = "Sign in", Method = "POST", Url = "{{baseUrl}}/sign-in",
            Captures = [new ResponseCapture { Variable = "token", Source = CaptureSource.JsonValue, Expression = "$.token" }],
        });
        collection.Requests.Add(new ApiRequest
        {
            Name = "List", Url = "{{baseUrl}}/items", Headers = [new KeyValue("Authorization", "Bearer {{token}}")],
            Tests = [new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.Equals, Expected = "200" }],
        });

        client.RunCollectionCommand.Execute(client.Tree[0]);
        var runner = Assert.IsType<ApiRunnerViewModel>(client.Runner);
        runner.Iterations = 2;
        await runner.RunCommand.ExecuteAsync(null);

        var report = runner.Report!;
        Assert.Equal(4, report.Results.Count);
        Assert.True(report.Succeeded);
        Assert.Equal(["Sign in", "List", "Sign in", "List"], report.Results.Select(result => result.Name));
        Assert.Contains(server.Requests, request => request.Contains("Bearer run-token", StringComparison.Ordinal));
        Assert.Equal("run-token", collection.Variables.Single(variable => variable.Key == "token").Value);

        var path = Path.Combine(_root, "results.xml");
        _dialogs.SavePaths.Enqueue(path);
        await runner.ExportJUnitCommand.ExecuteAsync(null);
        Assert.Contains("<testsuites", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
        runner.CloseCommand.Execute(null);
        Assert.Null(client.Runner);
    }

    [Fact]
    public async Task OAuthSettingsGraphQLAndHeaderSuggestionsAreKeptAndOffered()
    {
        var client = await ClientAsync();
        var environment = new ApiEnvironment { Name = "Local", Variables = [new KeyValue("host", "https://api.example.com"), new KeyValue("key", "hidden") { Secret = true }] };
        client.Environments.Add(environment);
        client.ActiveEnvironment = environment;
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;

        tab.UrlText = "{{host}}/items?key={{key}}&v={{version}}";
        Assert.DoesNotContain("hidden", tab.UrlPreview, StringComparison.Ordinal);
        Assert.StartsWith("https://api.example.com/items?key=", tab.UrlPreview, StringComparison.Ordinal);
        Assert.Contains("version", tab.MissingVariables, StringComparison.Ordinal);

        tab.Headers.Rows[0].Key = "Accept";
        Assert.Contains("application/json", tab.Headers.Rows[0].ValueSuggestions);

        tab.BodyEditor.BodyMode = BodyMode.GraphQL;
        tab.BodyEditor.Body = "query { items { id } }";
        tab.BodyEditor.GraphQLVariables = """{"first":10}""";
        tab.Auth.Kind = AuthKind.OAuth2;
        tab.Auth.Grant = OAuthGrant.ClientCredentials;
        tab.Auth.TokenUrl = "https://login.example.com/token";
        tab.Auth.ClientId = "app";
        tab.Auth.ClientSecret = "shh";
        await client.DisposeAsync();

        var reopened = Assert.Single((await ClientAsync()).Tabs);
        Assert.Equal((BodyMode.GraphQL, """{"first":10}"""), (reopened.BodyEditor.BodyMode, reopened.BodyEditor.GraphQLVariables));
        Assert.Equal((AuthKind.OAuth2, OAuthGrant.ClientCredentials, "app", "shh"), (reopened.Auth.Kind, reopened.Auth.Grant, reopened.Auth.ClientId, reopened.Auth.ClientSecret));
        Assert.Equal("https://login.example.com/token", reopened.Auth.TokenUrl);
    }

    /// <summary>Answers every request on the loopback interface with the same JSON, and keeps each request's head.</summary>
    private sealed class JsonServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;
        private readonly string _body;

        public JsonServer(string body)
        {
            _body = body;
            _listener.Start();
            _loop = ServeAsync();
        }

        public System.Collections.Concurrent.ConcurrentQueue<string> Requests { get; } = new();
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
                    var head = new StringBuilder();
                    var buffer = new byte[8192];
                    while (!head.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                    {
                        var read = await stream.ReadAsync(buffer);
                        if (read == 0) break;
                        head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                    }
                    Requests.Enqueue(head.ToString());
                    var response = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(_body)}\r\nConnection: close\r\n\r\n{_body}";
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(response));
                }
            }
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

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var waited = 0; !condition(); waited += 25)
        {
            if (waited > 10_000) throw new TimeoutException("The condition did not become true.");
            await Task.Delay(25);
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
}
