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
    public async Task TheSettingsPageFollowsTheServerAndKeepsTheTokenOffTheScreen()
    {
        int port = FreePort();
        var desktop = new FakeDesktop();
        await using var controller = Controller();
        using var page = new McpSettingsViewModel(controller, desktop, new Dialogs(), desktop, new InlineDispatcher());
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
        await WaitAsync(() => page.IsRunning);
        Assert.Equal("Running", page.StatusText);
        Assert.Equal($"http://127.0.0.1:{port}/mcp", page.Endpoint);
        Assert.Contains($"http://127.0.0.1:{port}/mcp", page.Setup);
        Assert.NotEmpty(page.Providers);

        page.CopySetupCommand.Execute(null);
        Assert.Contains(controller.Token, Assert.Single(desktop.Copied));
        page.ToggleTokenCommand.Execute(null);
        Assert.Equal(controller.Token, page.TokenText);
        Assert.Contains(controller.Token, page.SetupPreview);
        Assert.DoesNotContain("hidden", page.SetupNote);

        page.OpenTraceFolderCommand.Execute(null);
        Assert.Equal([Path.Combine(_data, "traces")], desktop.Revealed);

        page.IsEnabled = false;
        await WaitAsync(() => !page.IsRunning);
        Assert.Equal("Off", page.StatusText);
    }

    [Fact]
    public async Task TheSettingsPageBuildsTheToolsOnlyToListThem()
    {
        var provider = new CountingProvider(new TracingToolProvider(_profiler));
        await using var controller = new McpServerController(new McpSettingsStore(_data), [provider], new McpActivityLog(), NullLoggerFactory.Instance, Options.Create(new StudioPaths { DataDirectory = _data }));
        var desktop = new FakeDesktop();
        using var page = new McpSettingsViewModel(controller, desktop, new Dialogs(), desktop, new InlineDispatcher());
        await controller.InitializeAsync();
        // Every start makes the page and loads its settings. Neither builds a tool: that waits for the list to be read.
        Assert.Equal(0, provider.Built);
        var listed = page.Providers;
        Assert.Equal(1, provider.Built);
        Assert.Same(listed, page.Providers);
        Assert.Equal(1, provider.Built);
        Assert.True(Assert.Single(listed).ToolCount > 0);

        // Other permissions make a different list: the page announces it, and the next read builds it.
        var changed = new List<string?>();
        page.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        page.AllowControl = false;
        await WaitAsync(() => changed.Contains(nameof(McpSettingsViewModel.Providers)));
        Assert.True(Assert.Single(page.Providers).ToolCount < Assert.Single(listed).ToolCount);
    }

    private sealed class CountingProvider(IMcpToolProvider inner) : IMcpToolProvider
    {
        public int Built { get; private set; }
        public string Id => inner.Id;
        public string Title => inner.Title;
        public string Summary => inner.Summary;
        public string? Instructions => inner.Instructions;
        public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) { Built++; return inner.CreateTools(options); }
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition()) { Assert.True(DateTime.UtcNow < deadline, "The server did not reach the expected state in 30 s."); await Task.Delay(20); }
    }

    private sealed class Dialogs : IUserDialogService
    {
        public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(true);
        public Task<SaveDecision> AskSaveAsync(string documentName) => Task.FromResult(SaveDecision.Cancel);
        public Task<string?> PromptAsync(string title, string message, string defaultValue = "") => Task.FromResult<string?>(null);
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
    }
}
