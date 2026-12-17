using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Agents;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The build, problems, tests, editor and debugger tools reach the IDE through <see cref="IdeMcpHost"/>. These run that
/// path against the real shell, so that what an agent reads and changes is what the user sees.
/// </summary>
public sealed class AgentIdeShellTests
{
    private StudioMcpHost? _studio;

    private ShellTestContext Context() => new(configure: services =>
        services.AddSingleton(sp => _studio = new StudioMcpHost(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<IOptions<StudioPaths>>())));

    private IdeMcpHost Host(ShellTestContext context) => new(context.Dispatcher, _studio!);

    [Fact]
    public async Task BeforeTheShellExistsTheToolsSayTheIdeIsStillStarting()
    {
        var studio = new StudioMcpHost(new InlineDispatcher(), Options.Create(new StudioPaths { DataDirectory = Path.GetTempPath() }));
        IBuildHost host = new IdeMcpHost(new InlineDispatcher(), studio);
        Assert.Contains("still starting", (await Assert.ThrowsAsync<InvalidOperationException>(() => host.GetActivityAsync(default))).Message);
    }

    [Fact]
    public async Task TheEditorsUnsavedTextCaretAndSelectionAreWhatTheAgentReadsAndSaveAllWritesThem()
    {
        await using var context = Context();
        IEditorHost editor = Host(context);
        string file = await context.CreateFileAsync("Orders.cs", "class Orders\n{\n    void Hash() { }\n}\n");
        await context.Shell.OpenDocumentAsync(file);
        var document = context.Shell.ActiveDocument!;
        document.State.Content = "class Orders\n{\n    void Hash() { var x = 1; }\n}\n";
        document.ReportCaret(3, 17, 30);
        document.UpdateSelection(19, 9);

        var state = await editor.GetStateAsync(default);
        Assert.Equal(file, state.ActivePath);
        Assert.True(Assert.Single(state.Documents).Dirty);
        Assert.Equal((3, 17), (state.CaretLine, state.CaretColumn));
        Assert.Equal(new StudioSelection(3, 5, 3, 14, document.State.Content.Substring(19, 9)), state.Selection);
        var text = await editor.ReadAsync(file, default);
        Assert.Equal((document.State.Content, true), (text!.Text, text.Dirty));
        Assert.Null(await editor.ReadAsync(Path.Combine(context.Root, "Closed.cs"), default));

        var saved = await editor.SaveAllAsync(default);
        Assert.Equal([file], saved.Saved);
        Assert.Empty(saved.Unsaved);
        Assert.Equal(document.State.Content, await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task BreakpointsAnAgentSetsAreTheDebuggersOwnAndShowInTheEditor()
    {
        await using var context = Context();
        IDebugHost debug = Host(context);
        string file = await context.CreateFileAsync("Program.cs", "class Program\n{\n    static void Main() { }\n}\n");
        await context.Shell.OpenDocumentAsync(file);

        var set = await debug.SetBreakpointAsync(new(file, 3, Condition: "args.Length > 0", HitCount: ">=2"), default);
        Assert.False(set.AlreadyThere);
        Assert.Equal((file, 3, "args.Length > 0", ">=2", true), (set.Breakpoint.Path, set.Breakpoint.Line, set.Breakpoint.Condition, set.Breakpoint.HitCount, set.Breakpoint.Enabled));
        var breakpoint = Assert.Single(context.Shell.Debugger.Breakpoints);
        Assert.Equal(("args.Length > 0", ">=2", ""), (breakpoint.Condition, breakpoint.HitCondition, breakpoint.LogMessage));
        Assert.Equal([3], context.Shell.ActiveDocument!.BreakpointLines);

        // Setting it again changes only what is named, and says it was there.
        var again = await debug.SetBreakpointAsync(new(file, 3, LogMessage: "hit {args.Length}"), default);
        Assert.True(again.AlreadyThere);
        Assert.Same(breakpoint, Assert.Single(context.Shell.Debugger.Breakpoints));
        Assert.Equal((true, "args.Length > 0", ">=2", "hit {args.Length}"), (breakpoint.Enabled, breakpoint.Condition, breakpoint.HitCondition, breakpoint.LogMessage));
        await debug.SetBreakpointAsync(new(file, 3, Enabled: false, Condition: ""), default);
        Assert.Equal((false, "", ">=2", "hit {args.Length}"), (breakpoint.Enabled, breakpoint.Condition, breakpoint.HitCondition, breakpoint.LogMessage));
        Assert.Single(await debug.GetBreakpointsAsync(default));

        Assert.True(await debug.RemoveBreakpointAsync(file, 3, default));
        Assert.False(await debug.RemoveBreakpointAsync(file, 3, default));
        Assert.Empty(context.Shell.Debugger.Breakpoints);

        var state = await debug.GetStateAsync(0, 20, 60, default);
        Assert.Equal(DebugRunState.NotRunning, state.State);
        Assert.Contains("No program is being debugged", (await Assert.ThrowsAsync<InvalidOperationException>(() => debug.ContinueAsync(default))).Message);
    }

    [Fact]
    public async Task UnsavedEditsAreNotWrittenWhenSavingIsNotAllowed()
    {
        await using var context = Context();
        IDebugHost debug = Host(context);
        const string OnDisk = "class Program\n{\n    static void Main() { }\n}\n";
        string file = await context.CreateFileAsync("Program.cs", OnDisk);
        await context.Shell.OpenDocumentAsync(file);
        context.Shell.ActiveDocument!.State.Content = "class Program\n{\n    static void Main() { throw null; }\n}\n";

        string refused = (await Assert.ThrowsAsync<InvalidOperationException>(() => debug.StartAsync(false, new Progress<StudioProgress>(), default))).Message;
        Assert.Contains(file, refused);
        Assert.Contains(DocumentSaving.Setting, refused);
        Assert.Equal(OnDisk, await File.ReadAllTextAsync(file));
        Assert.True(context.Shell.ActiveDocument!.State.IsDirty);
    }

    [Fact]
    public async Task WithoutASolutionBuildingAndTestingSayWhatIsMissing()
    {
        await using var context = Context();
        var host = Host(context);
        var activity = await ((IBuildHost)host).GetActivityAsync(default);
        Assert.False(activity.Running);
        Assert.Equal(context.Shell.Configuration, activity.Configuration);
        Assert.Null(activity.Last);
        Assert.Contains("No solution", (await Assert.ThrowsAsync<InvalidOperationException>(() => ((IBuildHost)host).RunAsync(new(BuildAction.Build, null, null), new Progress<StudioProgress>(), default))).Message);
        Assert.Contains("No solution", (await Assert.ThrowsAsync<InvalidOperationException>(() => ((ITestsHost)host).RunAsync([new()], false, false, new Progress<StudioProgress>(), default))).Message);
        Assert.False(await ((IBuildHost)host).CancelAsync(default));
        var problems = await ((IProblemsHost)host).GetProblemsAsync(TimeSpan.Zero, default);
        Assert.True(problems.AnalysisComplete);
        Assert.Contains("No solution", (await Assert.ThrowsAsync<InvalidOperationException>(() => ((ICodeHost)host).FindSymbolsAsync("Orders", 10, default))).Message);
    }
}
