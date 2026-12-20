using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Performance;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Core;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The workspace tools reach the IDE through <see cref="StudioMcpHost"/>. These run that path against the real shell, so
/// what an agent asks for is what the user sees happen.
/// </summary>
public sealed class AgentShellTests
{
    private readonly FakeTraceProfiler _profiler = new();
    private StudioMcpHost? _host;

    private ShellTestContext Context() => new(configure: services =>
    {
        services.AddSingleton<ISharedTraceProfiler>(_profiler);
        services.AddSingleton<ITraceProfiler>(_profiler);
        services.AddSingleton(sp => _host = new StudioMcpHost(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<IOptions<StudioPaths>>()));
    });

    [Fact]
    public async Task UntilTheShellExistsTheToolsSayTheIdeIsStillStarting()
    {
        var host = new StudioMcpHost(new InlineDispatcher(), Options.Create(new StudioPaths { DataDirectory = Path.GetTempPath() }));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.GetWorkspaceAsync(default));
        Assert.Contains("still starting", error.Message);
        error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.OpenFileAsync("Orders.cs", null, default));
        Assert.Contains("still starting", error.Message);
    }

    [Fact]
    public async Task WithNothingOpenTheWorkspaceSaysSoAndStillNamesTheTraceFolder()
    {
        await using var context = Context();
        var workspace = await _host!.GetWorkspaceAsync(default);
        Assert.Null(workspace.Path);
        Assert.Empty(workspace.Projects);
        Assert.Equal(Path.Combine(context.Root, "state", "traces"), workspace.TraceFolder);
        Assert.Contains("No solution or folder is open", workspace.Note);
        Assert.False(string.IsNullOrWhiteSpace(workspace.StudioVersion));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _host.FindSymbolsAsync("Orders", 10, default));
        Assert.Contains("No solution is open", error.Message);
    }

    [Fact]
    public async Task OpeningAFileShowsItInTheEditorAtTheLineAsked()
    {
        await using var context = Context();
        string file = await context.CreateFileAsync("Orders.cs", "class Orders\n{\n    void Hash() { }\n}\n");
        await _host!.OpenFileAsync(file, 3, default);
        var editor = context.Shell.ActiveDocument;
        Assert.NotNull(editor);
        Assert.Equal(file, editor.State.Path);
        Assert.Equal("class Orders\n{\n".Length, editor.State.CaretOffset);

        string other = await context.CreateFileAsync("Cart.cs", "class Cart { }\n");
        await _host.OpenFileAsync(other, null, default);
        Assert.Equal(other, context.Shell.ActiveDocument!.State.Path);
        Assert.Equal(2, context.Shell.Documents.Count);
    }

    [Fact]
    public async Task ShowingATraceBringsThePerformanceWorkbenchForwardOnTheViewAndTheMethod()
    {
        await using var context = Context();
        var requested = new List<string>();
        context.Shell.ToolRequested += requested.Add;
        var trace = _profiler.OpenElsewhere("agent.nettrace");

        await _host!.ShowTraceAsync(new(trace.SessionId, StudioTraceView.FlameGraph, "Orders.Hash", 250, 750), default);
        var model = context.Shell.PerformanceProfiler;
        Assert.Equal([Workbenches.Performance], requested);
        Assert.Equal(trace.SessionId, model.SelectedTrace!.SessionId);
        Assert.Equal(PerformanceProfilerViewModel.FlameView, model.SelectedView);
        Assert.Equal((250d, 750d), (model.RangeStartMs, model.RangeEndMs));
        Assert.Equal(FakeTraceProfiler.HashFrame, model.SelectedFrameId);

        model.ShowTimeline = false;
        await _host.ShowTraceAsync(new(trace.SessionId, StudioTraceView.Timeline), default);
        Assert.True(model.ShowTimeline);
        Assert.Equal(PerformanceProfilerViewModel.OverviewView, model.SelectedView);

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => _host.ShowTraceAsync(new("gone", StudioTraceView.Overview), default));
        Assert.Contains("no open trace 'gone'", missing.Message);
    }
}
