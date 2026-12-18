using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Agents;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The quick action, coverage, search, task, package, Git and API client tools reach the IDE through <see cref="WorkspaceToolsMcpHost"/>.
/// These run that path against the real shell.
/// </summary>
public sealed class AgentWorkspaceShellTests
{
    private StudioMcpHost? _studio;

    private ShellTestContext Context() => new(configure: services =>
        services.AddSingleton(sp => _studio = new StudioMcpHost(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<IOptions<StudioPaths>>())));

    private WorkspaceToolsMcpHost Host(ShellTestContext context) => new(context.Dispatcher, _studio!);

    [Fact]
    public async Task BeforeTheShellExistsTheToolsSayTheIdeIsStillStarting()
    {
        var studio = new StudioMcpHost(new InlineDispatcher(), Options.Create(new StudioPaths { DataDirectory = Path.GetTempPath() }));
        var host = new WorkspaceToolsMcpHost(new InlineDispatcher(), studio);
        Assert.Contains("still starting", (await Assert.ThrowsAsync<InvalidOperationException>(() => ((ISearchHost)host).SearchAsync(new("x", false, false, false, null, null), default))).Message);
        Assert.Contains("still starting", (await Assert.ThrowsAsync<InvalidOperationException>(() => ((IGitHost)host).GetStatusAsync(default))).Message);
    }

    [Fact]
    public async Task WithoutAWorkspaceEachToolSaysSoAndNothingIsTouched()
    {
        await using var context = Context();
        var host = Host(context);
        string file = await context.CreateFileAsync("Orders.cs", "class Orders { }\n");
        context.Shell.SearchQuery = "kept";

        foreach (var call in new Func<Task>[]
        {
            () => ((ICodeActionsHost)host).GetCodeActionsAsync(new(file, 1, 1, 1, 1), default),
            () => ((ISearchHost)host).SearchAsync(new("Orders", false, false, false, null, null), default),
            () => ((IPackagesHost)host).GetPackagesAsync(false, default),
            () => ((IGitHost)host).GetStatusAsync(default),
            () => ((ICoverageHost)host).RunAsync([new()], false, new Progress<StudioProgress>(), default),
        })
            Assert.Contains("No solution or folder is open", (await Assert.ThrowsAsync<InvalidOperationException>(call)).Message);
        Assert.Equal("kept", context.Shell.SearchQuery);
        Assert.Empty(context.Shell.SearchResults);
        Assert.Null(await ((ICoverageHost)host).GetCoverageAsync(default));
    }

    [Fact]
    public async Task TheApiClientsSavedRequestsAreListedAndAnUnknownOneIsRefused()
    {
        await using var context = Context();
        IApiClientHost host = Host(context);
        var catalog = await host.GetRequestsAsync(default);
        Assert.Empty(catalog.Requests);
        Assert.Null(catalog.Active);
        Assert.Contains("No saved request has the id", (await Assert.ThrowsAsync<InvalidOperationException>(() => host.SendAsync("nope", null, _ => null, default))).Message);
    }

    [Fact]
    public async Task PersonalTasksAreListedWithoutAWorkspace()
    {
        await using var context = Context();
        ITaskRunnerHost host = Host(context);
        var personal = WpfStudio.Core.Tasks.TaskCatalog.PersonalFile(context.Shell.DataFolder);
        Directory.CreateDirectory(Path.GetDirectoryName(personal)!);
        await File.WriteAllTextAsync(personal, """{ "tasks": [ { "label": "greet", "command": "echo hi", "detail": "Says hi", "group": "test" }, { "label": "secret", "command": "echo", "hide": true } ] }""");

        var catalog = await host.GetTasksAsync(default);
        var greet = Assert.Single(catalog.Tasks, task => task.Label == "greet");
        Assert.Equal(("echo hi", "Says hi", "test", "personal", StudioTaskState.Idle), (greet.Command, greet.Detail, greet.Group, greet.Source, greet.State));
        Assert.True(Assert.Single(catalog.Tasks, task => task.Label == "secret").Hidden);
        var idle = await host.GetTaskAsync("greet", 20, default);
        Assert.Empty(idle.Output);
        Assert.False(await host.StopAsync("greet", default));
        Assert.Contains("No task is labeled", (await Assert.ThrowsAsync<InvalidOperationException>(() => host.GetTaskAsync("nope", 20, default))).Message);
    }
}
