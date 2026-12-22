using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.Features.Performance;
using WpfStudio.App.Features.Profiling;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Core;
using WpfStudio.Core.Debugging;
using WpfStudio.Database.Models;
using WpfStudio.Database.Services;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Shell.Tests;

/// <summary>Builds the application's own container, so a missing registration fails here rather than at the next launch.</summary>
public sealed class CompositionTests
{
    private static readonly ServiceProviderOptions Validated = new() { ValidateOnBuild = true, ValidateScopes = true };

    private static IServiceCollection Studio(string data)
    {
        var services = new ServiceCollection().AddWpfStudio(new InlineDispatcher());
        services.Configure<StudioPaths>(paths => paths.DataDirectory = data);
        return services;
    }

    [Fact]
    public async Task EveryRegistrationValidatesAndTheShellResolves()
    {
        var data = Directory.CreateTempSubdirectory("WpfStudio-Composition-").FullName;
        try
        {
            await using var provider = Studio(data).BuildServiceProvider(Validated);
            var shell = provider.GetRequiredService<ShellViewModel>();
            Assert.Same(provider.GetRequiredService<StudioFeatures>(), shell.Features);
            Assert.Same(provider.GetRequiredService<DesignerViewModel>(), shell.Designer);
            Assert.Same(provider.GetRequiredService<MemoryProfilerViewModel>(), shell.MemoryProfiler);
            Assert.Same(provider.GetRequiredService<PerformanceProfilerViewModel>(), shell.PerformanceProfiler);
            Assert.Same(provider.GetRequiredService<McpSettingsViewModel>(), shell.Agents);
            Assert.Same(provider.GetRequiredService<CodingAgentsViewModel>(), shell.CodingAgents);
            Assert.IsType<ConPtyAgentStarter>(provider.GetRequiredService<IAgentProcessStarter>());
            // The chat pane coding agents replaced is gone from the container, with its OpenRouter client.
            Assert.DoesNotContain(Studio(data), registration => (registration.ServiceType.FullName ?? "").Contains("ColtonGpt", StringComparison.OrdinalIgnoreCase)
                || (registration.ImplementationType?.FullName ?? "").Contains("OpenRouter", StringComparison.OrdinalIgnoreCase));
            // The MCP server is off until the user turns it on: building the application starts nothing and writes nothing.
            Assert.False(provider.GetRequiredService<McpServerController>().IsRunning);
            // One trace service behind the workbench and the agent tools, so each sees what the other records and opens.
            Assert.Same(provider.GetRequiredService<ISharedTraceProfiler>(), provider.GetRequiredService<ITraceProfiler>());
            Assert.Equal(data, shell.DataFolder);
        }
        finally
        {
            Directory.Delete(data, true);
        }
    }

    [Fact]
    public void AMissingRegistrationFailsWhenTheContainerIsBuilt()
    {
        var services = new ServiceCollection().AddWpfStudio(new InlineDispatcher());
        services.RemoveAll<IPreviewClient>();
        var failure = Assert.Throws<AggregateException>(() => services.BuildServiceProvider(Validated));
        Assert.Contains(nameof(IPreviewClient), failure.Message);
    }

    [Fact]
    public async Task ConfiguredPathsRedirectThePerUserFiles()
    {
        var data = Directory.CreateTempSubdirectory("WpfStudio-Composition-").FullName;
        try
        {
            await using var provider = Studio(data).BuildServiceProvider(Validated);
            await provider.GetRequiredService<SettingsStore>().SaveAsync(new());
            await provider.GetRequiredService<IConnectionProfileStore>().SaveAsync([]);
            await provider.GetRequiredService<IQueryRecoveryStore>().SaveAsync([new(Guid.NewGuid(), "Query", "SELECT 1;", "", null)]);
            await provider.GetRequiredService<McpSettingsStore>().SaveAsync(new());
            await provider.GetRequiredService<WpfStudio.Core.Agents.AgentSettingsStore>().SaveAsync(new());
            foreach (var file in new[] { "settings.json", "sql-connections.json", "sql-recovery.json", "mcp.json", "agents.json" }) Assert.True(File.Exists(Path.Combine(data, file)), file);
            await provider.GetRequiredService<WorkspaceStateStore<UserTaskItem>>().SaveAsync(Path.Combine(data, "App.sln"), [new("Item")]);
            await provider.GetRequiredService<WorkspaceStateStore<FileGroup>>().SaveAsync(Path.Combine(data, "App.sln"), [new("Group", [])]);
            foreach (var folder in new[] { "tasks", "file-groups" }) Assert.NotEmpty(Directory.GetFiles(Path.Combine(data, folder)));
            var installer = Assert.IsType<DebuggerInstaller>(provider.GetRequiredService<IDebugAdapterProvider>());
            Assert.StartsWith(data, installer.InstallDirectory);
        }
        finally
        {
            Directory.Delete(data, true);
        }
    }

    [Fact]
    public async Task EachWorkspaceGetsItsOwnSourceWatcher()
    {
        var watchers = new List<FakeSourceWatcher>();
        await using var context = new ShellTestContext(configure: services =>
            services.AddSingleton<KnownSourceWatcherFactory>((_, _, _, _, _) =>
            {
                var watcher = new FakeSourceWatcher();
                watchers.Add(watcher);
                return watcher;
            }));
        context.Shell.Workspace = new(Path.Combine(context.Root, "First.sln"), "10.0", [], []);
        context.Shell.Workspace = new(Path.Combine(context.Root, "Second.sln"), "10.0", [], []);
        Assert.Equal(2, watchers.Count);
        Assert.True(watchers[0].IsDisposed);
        Assert.False(watchers[1].IsDisposed);
    }

    [Fact]
    public async Task OpenFilesAreWatchedThroughTheRegisteredFactory()
    {
        var watcher = new FakeDocumentWatcher();
        await using var context = new ShellTestContext(configure: services => services.AddSingleton<OpenDocumentWatcherFactory>(_ => watcher));
        var file = await context.CreateFileAsync("Watched.cs", "class C { }");
        await context.Shell.OpenDocumentAsync(file);
        Assert.Contains(file, watcher.Paths);
    }

    private sealed class FakeSourceWatcher : IKnownSourceWatcher
    {
        public bool IsDisposed { get; private set; }
        public string? Status => null;
        public void Dispose() => IsDisposed = true;
    }

    private sealed class FakeDocumentWatcher : IOpenDocumentWatcher
    {
        public IReadOnlyList<string> Paths { get; private set; } = [];
        public void Watch(IEnumerable<string> paths) => Paths = paths.ToArray();
        public void Dispose() { }
    }
}
