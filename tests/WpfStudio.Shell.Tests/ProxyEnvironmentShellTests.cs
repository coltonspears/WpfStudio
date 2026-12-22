using Microsoft.Extensions.DependencyInjection;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Services;
using WpfStudio.Core;
using WpfStudio.Core.Net;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.Shell.Tests;

/// <summary>Settings › Network's proxy reaching the terminals and coding agent sessions WpfStudio starts.</summary>
public sealed class ProxyEnvironmentShellTests
{
    private const string Proxy = "http://proxy.corp.example.com:3128";

    private static async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(25);
        Assert.True(condition());
    }

    [Fact]
    public void TheTickIsSavedAndRestoredAndOffPassesNothing()
    {
        var network = new NetworkPreferences(new StudioWebProxy(), PlainSecretProtector.Instance);
        Assert.True(network.PassProxyToTerminals);
        Assert.True(new NetworkSettings().PassProxyToTerminals);
        network.Mode = ProxyMode.Manual;
        network.Address = "proxy.corp.example.com:3128";
        network.Bypass = "*.corp.example.com; 10.*";

        var variables = network.ProxyVariables();
        Assert.Equal((Proxy, Proxy), (variables[ProxyEnvironment.HttpProxy], variables[ProxyEnvironment.HttpsProxy]));
        Assert.Equal(".corp.example.com,localhost,127.0.0.1,::1", variables[ProxyEnvironment.NoProxy]);
        // The page names the entry a terminal cannot be given.
        Assert.Contains("10.*", network.TerminalProxyNotes, StringComparison.Ordinal);

        var changes = 0;
        network.Changed += () => changes++;
        network.PassProxyToTerminals = false;
        Assert.Equal(1, changes);
        Assert.Empty(network.ProxyVariables());
        Assert.Equal("", network.TerminalProxyNotes);
        // WpfStudio's own requests still go through the proxy.
        Assert.Contains("proxy.corp.example.com", network.Summary, StringComparison.Ordinal);

        var saved = network.ToSettings();
        Assert.False(saved.PassProxyToTerminals);
        var restored = new NetworkPreferences(new StudioWebProxy(), PlainSecretProtector.Instance);
        restored.Load(saved);
        Assert.False(restored.PassProxyToTerminals);
        Assert.Empty(restored.ProxyVariables());
        restored.Load(saved with { PassProxyToTerminals = true });
        Assert.Equal(Proxy, restored.ProxyVariables()[ProxyEnvironment.HttpProxy]);
    }

    [Fact]
    public async Task TheShellSavesTheTick()
    {
        await using var test = new ShellTestContext();
        await test.Shell.InitializeAsync([]);
        test.Shell.Network.PassProxyToTerminals = false;
        await test.Shell.TryCloseAsync();
        var settings = await new SettingsStore(Path.Combine(test.Root, "state")).LoadAsync();
        Assert.False(settings.Network.PassProxyToTerminals);
    }

    [Fact]
    public async Task EachAgentSessionGetsTheProxyAsSettingsHaveItWhenItStarts()
    {
        var starter = new CodingAgentsViewModelTests.FakeAgentStarter();
        await using var context = new ShellTestContext(configure: services => services.AddSingleton<IAgentProcessStarter>(starter));
        var network = context.Shell.Network;
        network.Mode = ProxyMode.Manual;
        network.Address = "proxy.corp.example.com:3128";
        network.BypassLocalAddresses = false;
        var agents = context.Shell.CodingAgents;
        await agents.InitializeAsync();
        var program = await context.CreateFileAsync(Path.Combine("bin", "proxy-agent.exe"), "");
        agents.NewAgentName = "Proxy agent";
        agents.NewAgentCommand = program;
        agents.AddAgentCommand.Execute(null);
        var item = agents.Agents.Last();
        await WaitAsync(() => item.IsDetected);
        agents.DefaultAgent = item;

        await agents.NewSessionCommand.ExecuteAsync(null);
        var first = Assert.Single(starter.Started).Launch.Environment;
        Assert.Equal((Proxy, Proxy), (first[ProxyEnvironment.HttpProxy], first[ProxyEnvironment.HttpsProxy]));
        // Nothing skips the proxy, and the tools are not running, so NO_PROXY is set empty over any WpfStudio was started with.
        Assert.Equal("", first[ProxyEnvironment.NoProxy]);

        // A change in Settings applies to the next session, without a restart.
        network.Address = "other-proxy:8080";
        await agents.NewSessionCommand.ExecuteAsync(null);
        Assert.Equal("http://other-proxy:8080", starter.Started[1].Launch.Environment[ProxyEnvironment.HttpProxy]);

        network.PassProxyToTerminals = false;
        await agents.NewSessionCommand.ExecuteAsync(null);
        Assert.Empty(starter.Started[2].Launch.Environment);
        await agents.DisposeAsync();
    }

    [Fact]
    public async Task ATaskInTheTerminalGetsTheProxyUnderItsOwnVariables()
    {
        await using var context = new ShellTestContext();
        var network = context.Shell.Network;
        network.Mode = ProxyMode.Manual;
        network.Address = "proxy.corp.example.com:3128";
        var terminal = context.Services.GetRequiredService<TerminalViewModel>();
        var cmd = Environment.GetEnvironmentVariable("COMSPEC") ?? Path.Combine(Environment.SystemDirectory, "cmd.exe");
        // Exit code 0 only when HTTP_PROXY came from Settings and the task's own NO_PROXY won over the one from Settings.
        var check = $"/d /s /c \"if \"%HTTP_PROXY%\"==\"{Proxy}\" (if \"%NO_PROXY%\"==\"task-own\" (exit /b 0) else (exit /b 8)) else (exit /b 9)\"";
        var start = new TerminalTaskStart("proxy", "Task: proxy", cmd, check, context.Root, new Dictionary<string, string> { ["NO_PROXY"] = "task-own" });

        var tab = await terminal.StartTaskAsync(start);

        Assert.NotNull(tab);
        Assert.Equal(0, await tab.Session.Exited.WaitAsync(TimeSpan.FromMinutes(2)));
        await terminal.CloseAsync(tab);
    }
}
