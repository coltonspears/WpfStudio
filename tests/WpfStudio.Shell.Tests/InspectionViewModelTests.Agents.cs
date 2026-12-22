using WpfStudio.App.Features.Inspection;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Shell.Tests;

/// <summary>Live XAML as the WPF tools for agents read it: what the pane holds, without disturbing what the user selected.</summary>
public sealed partial class InspectionViewModelTests
{
    [Fact]
    public async Task AgentsFindNoAppUntilOneIsConnected()
    {
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        Assert.Null(model.AppForAgent());
        Assert.Null(await model.TreeForAgentAsync(refresh: true, CancellationToken.None));
        Assert.Null(await model.InspectForAgentAsync("first", CancellationToken.None));
        Assert.Null(await model.BindingsForAgentAsync(refresh: true, CancellationToken.None));

        var session = new FakeSession();
        await model.AttachAsync(session);
        await model.DisconnectCommand.ExecuteAsync(null);
        Assert.Null(await model.TreeForAgentAsync(refresh: true, CancellationToken.None));
    }

    [Fact]
    public async Task AgentsReadAFreshTreeAndAnElementWithoutChangingTheSelection()
    {
        var session = new FakeSession();
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        await model.AttachAsync(session);
        model.SelectedNode = model.Tree[0];
        int reads = session.Reads;

        var tree = await model.TreeForAgentAsync(refresh: true, CancellationToken.None);
        Assert.NotNull(tree);
        Assert.Equal(reads + 1, session.Reads);
        Assert.Equal(["first", "second"], tree.Nodes.Select(n => n.Id));
        Assert.Equal((123, ".NET 10.0", false), (tree.App.ProcessId, tree.App.Runtime, tree.App.Paused));

        var requests = new List<InspectionNodeRequest>();
        session.Inspect = request =>
        {
            requests.Add(request);
            return Task.FromResult(Element(request, "For the agent"));
        };
        var element = await model.InspectForAgentAsync("second", CancellationToken.None);
        Assert.Equal("second", element!.Node.Id);
        Assert.Equal("For the agent", Assert.Single(element.Element.Properties).Value);
        // Read at the pane's revision, and the user's selection and its properties are left as they were.
        Assert.Equal(session.Reads, Assert.Single(requests).Revision);
        Assert.Equal("first", model.SelectedNode?.Node.Id);
        Assert.Equal("Hello", Assert.Single(model.Properties).Value);

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => model.InspectForAgentAsync("gone", CancellationToken.None));
        Assert.Contains("live_visual_tree", missing.Message);
    }

    [Fact]
    public async Task AgentsGetTheLastTreeOfAPausedAppAndCannotReadItsElements()
    {
        var session = new FakeSession();
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        await model.AttachAsync(session, debugging: true);
        model.SetDebuggerState(true);
        int reads = session.Reads;

        var tree = await model.TreeForAgentAsync(refresh: true, CancellationToken.None);
        Assert.True(tree!.App.Paused);
        Assert.Equal(2, tree.Nodes.Count);
        Assert.Equal(reads, session.Reads);
        Assert.Contains("paused in the debugger", (await Assert.ThrowsAsync<InvalidOperationException>(() => model.InspectForAgentAsync("first", CancellationToken.None))).Message);
    }

    [Fact]
    public async Task AgentsGetTheBindingTracesThePaneHolds()
    {
        var session = new FakeSession();
        var trace = new InspectionTrace(1, DateTimeOffset.Now, "System.Windows.Data Error: 40 : BindingExpression path error", 3);
        session.Snapshot = () => new InspectionTree(1, session.Nodes, [trace], Truncated: true);
        await using var model = new InspectionViewModel(new InlineDispatcher()) { AutoRefresh = false };
        await model.AttachAsync(session);

        var bindings = await model.BindingsForAgentAsync(refresh: false, CancellationToken.None);
        Assert.Equal(trace, Assert.Single(bindings!.Traces));
        Assert.True(bindings.ScanIncomplete);
        Assert.True((await model.TreeForAgentAsync(refresh: false, CancellationToken.None))!.Truncated);
    }
}
