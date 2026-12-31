using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Agents;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Mcp;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Shell.Tests;

/// <summary>The server as the application runs it: off until asked, with a token that survives a restart and never reaches the disk in the clear.</summary>
public sealed class McpServerControllerTests : IDisposable
{
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"tests","version":"1"}}}""";
    private readonly string _data = Directory.CreateTempSubdirectory("WpfStudio-Mcp-").FullName;
    private readonly FakeTraceProfiler _profiler = new();

    public void Dispose() => Directory.Delete(_data, true);

    private string SettingsFile => Path.Combine(_data, "mcp.json");

    private McpServerController Controller() =>
        new(new McpSettingsStore(_data), [new TracingToolProvider(_profiler)], new McpActivityLog(), NullLoggerFactory.Instance, Options.Create(new StudioPaths { DataDirectory = _data }));

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<HttpStatusCode> PostAsync(Uri endpoint, string? token)
    {
        using var client = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(Initialize, Encoding.UTF8, "application/json") };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task NothingListensAndNothingIsWrittenUntilTheServerIsTurnedOn()
    {
        await using var controller = Controller();
        await controller.InitializeAsync();
        Assert.False(controller.IsRunning); Assert.Null(controller.Error);
        Assert.False(controller.Configuration.Enabled);
        Assert.True(controller.Token.Length >= 32);
        Assert.False(File.Exists(SettingsFile));
        // A token that is shown or copied is one a client will be given, so from then on it is kept.
        await controller.PersistTokenAsync();
        Assert.True(File.Exists(SettingsFile));
        Assert.DoesNotContain(controller.Token, await File.ReadAllTextAsync(SettingsFile));
    }

    [Fact]
    public async Task TurningItOnServesTheToolsToWhoeverHasTheToken()
    {
        int port = FreePort();
        int changes = 0;
        await using var controller = Controller();
        controller.Changed += () => changes++;
        await controller.InitializeAsync();
        await controller.ApplyAsync(configuration => configuration with { Enabled = true, Port = port });
        Assert.True(controller.IsRunning, controller.Error);
        Assert.Equal(2, changes);
        Assert.Equal($"http://127.0.0.1:{port}/mcp", controller.Endpoint.ToString());
        Assert.Contains("trace_start", controller.ToolNames);
        Assert.Equal(HttpStatusCode.OK, await PostAsync(controller.Endpoint, controller.Token));
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(controller.Endpoint, null));
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(controller.Endpoint, new string('x', 43)));

        // Without the right to control, the tools that record are not offered at all.
        await controller.ApplyAsync(configuration => configuration with { AllowControl = false });
        Assert.True(controller.IsRunning);
        Assert.DoesNotContain("trace_start", controller.ToolNames);
        Assert.Contains("trace_summary", controller.ToolNames);

        await controller.ApplyAsync(configuration => configuration with { Enabled = false });
        Assert.False(controller.IsRunning);
        await Assert.ThrowsAsync<HttpRequestException>(() => PostAsync(controller.Endpoint, controller.Token));
    }

    [Fact]
    public async Task TheSameTokenAndSettingsComeBackAfterARestart()
    {
        int port = FreePort();
        string token;
        await using (var first = Controller())
        {
            await first.InitializeAsync();
            await first.ApplyAsync(configuration => configuration with { Enabled = true, Port = port, AllowLaunch = true });
            token = first.Token;
        }
        Assert.DoesNotContain(token, await File.ReadAllTextAsync(SettingsFile));
        await using var second = Controller();
        await second.InitializeAsync();
        Assert.True(second.IsRunning, second.Error);
        Assert.Equal(token, second.Token);
        Assert.False(second.TokenWasReplaced);
        Assert.True(second.Configuration.AllowLaunch);
        Assert.Equal(HttpStatusCode.OK, await PostAsync(second.Endpoint, token));
    }

    [Fact]
    public async Task BuildingAndTestingStayOffForOldSettingsAndComeBackOnceAllowed()
    {
        // A file saved before the level existed has no field for it.
        await File.WriteAllTextAsync(SettingsFile, """{ "Enabled": false, "Port": 7341, "AllowControl": true, "AllowLaunch": true }""");
        await using (var first = Controller())
        {
            await first.InitializeAsync();
            Assert.False(first.Configuration.AllowBuild);
            Assert.False(first.Configuration.AllowSaveDocuments);
            Assert.True(first.Configuration.AllowLaunch);
            await first.ApplyAsync(configuration => configuration with { AllowBuild = true, AllowSaveDocuments = true });
        }
        Assert.Contains("\"AllowBuild\": true", await File.ReadAllTextAsync(SettingsFile));
        Assert.Contains("\"AllowSaveDocuments\": true", await File.ReadAllTextAsync(SettingsFile));
        await using var second = Controller();
        await second.InitializeAsync();
        Assert.True(second.Configuration.AllowBuild);
        Assert.True(second.Configuration.AllowSaveDocuments);
    }

    [Fact]
    public async Task ReplacingTheTokenLocksOutClientsThatHaveTheOldOne()
    {
        int port = FreePort();
        await using var controller = Controller();
        await controller.InitializeAsync();
        await controller.ApplyAsync(configuration => configuration with { Enabled = true, Port = port });
        string old = controller.Token;
        await controller.RegenerateTokenAsync();
        Assert.NotEqual(old, controller.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(controller.Endpoint, old));
        Assert.Equal(HttpStatusCode.OK, await PostAsync(controller.Endpoint, controller.Token));
    }

    [Fact]
    public async Task ATokenThisAccountCannotUnlockIsReplacedAndSaidToBe()
    {
        await new McpSettingsStore(_data).SaveAsync(new() { ProtectedToken = Convert.ToBase64String(Encoding.UTF8.GetBytes("copied from another machine")) });
        await using var controller = Controller();
        await controller.InitializeAsync();
        Assert.True(controller.TokenWasReplaced);
        Assert.True(controller.Token.Length >= 32);
        Assert.Equal(controller.Token, McpSettingsStore.ReadToken(await new McpSettingsStore(_data).LoadAsync()));
    }

    [Fact]
    public async Task APortThatIsTakenIsReportedAndTheNextPortWorks()
    {
        using var occupied = new TcpListener(IPAddress.Loopback, 0);
        occupied.Start();
        int taken = ((IPEndPoint)occupied.LocalEndpoint).Port;
        await using var controller = Controller();
        await controller.InitializeAsync();
        await controller.ApplyAsync(configuration => configuration with { Enabled = true, Port = taken });
        Assert.False(controller.IsRunning);
        Assert.False(string.IsNullOrEmpty(controller.Error));
        await Assert.ThrowsAsync<ArgumentException>(() => controller.ApplyAsync(configuration => configuration with { Port = 80 }));
        await controller.ApplyAsync(configuration => configuration with { Port = FreePort() });
        Assert.True(controller.IsRunning, controller.Error);
        Assert.Null(controller.Error);
    }

    [Fact]
    public Task TheSettingsPageFollowsTheServerAndKeepsTheTokenOffTheScreen() => UiThread.RunAsync(SettingsPageFollowsTheServerAsync);

    /// <summary>
    /// Runs on one UI thread with the application's dispatcher, as the page does in the application. There the refresh
    /// that the controller posts after each change waits for that thread, so it never runs between two of the user's
    /// changes. With <see cref="InlineDispatcher"/> it ran on whichever pool thread finished the change, at the same time
    /// as the test's next assignment: a change made while the refresh was loading the page was dropped, and nothing
    /// started the server.
    /// </summary>
    private async Task SettingsPageFollowsTheServerAsync(IUiDispatcher dispatcher)
    {
        int port = FreePort();
        var desktop = new FakeDesktop();
        await using var controller = Controller();
        using var page = new McpSettingsViewModel(controller, desktop, new Dialogs(), desktop, dispatcher);
        await controller.InitializeAsync();
        Assert.Equal("Off", page.StatusText);
        Assert.False(page.IsEnabled);
        Assert.DoesNotContain(controller.Token, page.TokenText);
        Assert.DoesNotContain(controller.Token, page.SetupPreview);
        Assert.Contains(controller.Token, page.Setup);
        // Every client's text shows the hidden token as the same dots the token box shows, not as escape codes.
        for (int client = 0; client < page.Clients.Count; client++)
        {
            page.SelectedClient = client;
            Assert.Contains("Bearer " + page.TokenText, page.SetupPreview);
            Assert.DoesNotContain("\\u", page.SetupPreview);
            Assert.Contains("Bearer " + controller.Token, page.Setup);
        }
        page.SelectedClient = 0;
        Assert.Contains("hidden", page.SetupNote);

        page.Port = port;
        page.IsEnabled = true;
        await WaitAsync(() => page.IsRunning, () => State(page, controller));
        Assert.Equal("Running", page.StatusText);
        Assert.Equal($"http://127.0.0.1:{port}/mcp", page.Endpoint);
        Assert.Contains($"http://127.0.0.1:{port}/mcp", page.Setup);
        Assert.Empty(page.Providers);
        await page.ListToolsAsync();
        Assert.NotEmpty(page.Providers);
        ToolsPageSaysWhatEachToolDoesAndNeeds(page);

        page.CopySetupCommand.Execute(null);
        Assert.Contains(controller.Token, Assert.Single(desktop.Copied));
        page.ToggleTokenCommand.Execute(null);
        Assert.Equal(controller.Token, page.TokenText);
        Assert.Contains(controller.Token, page.SetupPreview);
        Assert.DoesNotContain("hidden", page.SetupNote);

        page.OpenTraceFolderCommand.Execute(null);
        Assert.Equal([Path.Combine(_data, "traces")], desktop.Revealed);

        page.IsEnabled = false;
        await WaitAsync(() => !page.IsRunning, () => State(page, controller));
        Assert.Equal("Off", page.StatusText);
    }

    private static void ToolsPageSaysWhatEachToolDoesAndNeeds(McpSettingsViewModel page)
    {
        var tools = page.Providers.SelectMany(provider => provider.Tools).ToList();
        Assert.All(tools, tool =>
        {
            Assert.NotEqual(tool.Name, tool.Title);
            Assert.NotEmpty(tool.Summary);
            Assert.StartsWith(tool.Summary, tool.Description);
        });
        Assert.Contains(tools, tool => tool is { AccessText: "Read", IsAllowed: true });
        Assert.Contains(tools, tool => tool is { AccessText: "Control the IDE", IsAllowed: true });
        Assert.Contains($"all {tools.Count} tools", page.ToolCountText);
        // Not offered until it is allowed, and the page says what would allow it.
        Assert.Equal("Needs Start programs", new McpToolItem("tool", "Tool", "", McpAccess.Launch, false).AccessText);

        page.ToolFilter = tools[0].Name;
        Assert.Contains(page.ShownProviders.SelectMany(provider => provider.Tools), tool => tool.Name == tools[0].Name);
        Assert.True(page.ShownProviders.Sum(provider => provider.Tools.Count) < tools.Count);
        page.ToolFilter = "no tool is called this";
        Assert.Empty(page.ShownProviders);
        Assert.True(page.HasNoMatch);
        page.ToolFilter = "";
        Assert.Equal(page.Providers, page.ShownProviders);
        // One list: each set's heading, then its tools.
        Assert.Equal(page.Providers.Count + tools.Count, page.ToolRows.Count);
        Assert.Equal([page.Providers[0], page.Providers[0].Tools[0]], page.ToolRows.Take(2));
    }

    [Theory]
    [InlineData("Lists the breakpoints. Pass file to narrow it.", "Lists the breakpoints.")]
    [InlineData("Opens a .nettrace file (e.g. One from here. Or there) for analysis. The rest.", "Opens a .nettrace file (e.g. One from here. Or there) for analysis.")]
    [InlineData("Reads it\nand more", "Reads it")]
    [InlineData("No full stop", "No full stop")]
    public void AToolIsSummedUpInItsFirstSentence(string description, string summary) =>
        Assert.Equal(summary, new McpToolItem("tool", "Tool", description, McpAccess.Read, true).Summary);

    /// <param name="state">What the page and the controller show when the wait gives up, so the failure names its cause:
    /// a change the page never passed on, a port another program took, or a server that is slow to start.</param>
    private static async Task WaitAsync(Func<bool> condition, Func<string> state)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition()) { if (DateTime.UtcNow >= deadline) Assert.Fail("The server did not reach the expected state in 30 s. " + state()); await Task.Delay(20); }
    }

    private static string State(McpSettingsViewModel page, McpServerController controller) =>
        $"Page: enabled {page.IsEnabled}, running {page.IsRunning}, port {page.Port}, status '{page.StatusText}', error '{page.Error}', message '{page.Message}'. " +
        $"Controller: enabled {controller.Configuration.Enabled}, running {controller.IsRunning}, port {controller.Configuration.Port}, error '{controller.Error}'.";

    private sealed class Dialogs : IUserDialogService
    {
        public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(true);
        public Task<SaveDecision> AskSaveAsync(string documentName) => Task.FromResult(SaveDecision.Cancel);
        public Task<string?> PromptAsync(string title, string message, string defaultValue = "") => Task.FromResult<string?>(null);
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
    }
}
