using System.Collections.Concurrent;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Inspection;

namespace WpfStudio.Inspection.Tests;

public sealed class UiTestRecordInspectionTests
{
    [Theory]
    [InlineData("net8.0-windows")]
    [InlineData("net9.0-windows")]
    [InlineData("net10.0-windows")]
    public async Task RecordsClicksChoicesAndWindowsAsStepsButNotThePickingInputAndDescribesAnElementForACheck(string framework)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var session = new InspectionSession();
        await using var app = new FixtureApplication(framework);
        var notified = new ConcurrentQueue<UiTestRecordStepNotification>();
        session.UiTestStepsRecorded += notified.Enqueue;
        app.Start(InspectionAgentUnderTest.CreateEnvironment(new Dictionary<string, string>(), session));
        session.ExpectProcess(app.ProcessId);
        InspectionAgentUnderTest.AssertLoadedAgent(await app.WaitForReadyAsync(timeout.Token));
        var hello = await session.WaitForConnectionAsync(timeout.Token);
        Assert.Contains(UiTestRecordProtocol.Capability, hello.Capabilities);

        var started = await session.StartUiTestRecordingAsync(new(), timeout.Token);
        Assert.True(started.IsRecording, started.Status);
        Assert.True(started.Recording > 0);
        await app.SendAsync("uitest-open", timeout.Token);
        await app.SendAsync("uitest-click-save", timeout.Token);
        // The steps reach the IDE while the recording runs, not only when it stops.
        var sent = await NotifiedAsync(notified, started.Recording, 2, timeout.Token);

        // A click that picks an element is the IDE's, not the user's: it never becomes a step.
        await session.SnapshotAsync(cancellationToken: timeout.Token);
        var armed = await session.SetPickingAsync(new(true), timeout.Token);
        Assert.True(armed.IsActive, armed.Status);
        await app.SendAsync("uitest-press-status", timeout.Token);
        var picked = await session.SnapshotAsync(cancellationToken: timeout.Token);
        Assert.False(picked.Pick!.IsActive);
        Assert.Equal(Node(picked, "RecorderStatus").Id, picked.Pick.NodeId);

        await app.SendAsync("uitest-press-status", timeout.Token);
        await app.SendAsync("uitest-click-cancel", timeout.Token);
        await app.SendAsync("uitest-choose-theme", timeout.Token);
        await app.SendAsync("uitest-agree", timeout.Token);
        var stopped = await session.StopUiTestRecordingAsync(new(), timeout.Token);

        Assert.False(stopped.IsRecording);
        Assert.Equal(started.Recording, stopped.Recording);
        var steps = stopped.Steps!;
        Assert.Equal(steps.Count, stopped.StepCount);
        Assert.Equal(Enumerable.Range(1, steps.Count).Select(value => (long)value), steps.Select(step => step.Sequence));
        Assert.All(sent, step => Assert.Contains(steps, value => value.Sequence == step.Sequence && value.Kind == step.Kind));
        var opened = Assert.Single(steps, step => step.Kind == UiTestRecordKinds.WindowOpened && step.Window?.Title == "Recorder fixture");
        Assert.Equal("UiTestRecordWindow", opened.Window!.AutomationId);

        var actions = steps.Where(step => step.Kind is not (UiTestRecordKinds.WindowOpened or UiTestRecordKinds.WindowClosed)).ToList();
        Assert.Equal([UiTestRecordKinds.Click, UiTestRecordKinds.Click, UiTestRecordKinds.Click, UiTestRecordKinds.Select, UiTestRecordKinds.Toggle],
            actions.Select(step => step.Kind));
        AssertTarget(actions[0], UiTestRecordLocatorKinds.Name, "RecorderSave", UiTestRecordStrengths.Strong, "Button");
        Assert.EndsWith(".Button", actions[0].ElementType, StringComparison.Ordinal);
        Assert.Equal("Recorder fixture", actions[0].Window?.Title);
        AssertTarget(actions[1], UiTestRecordLocatorKinds.Name, "RecorderStatus", UiTestRecordStrengths.Strong, "Text");
        AssertTarget(actions[2], UiTestRecordLocatorKinds.Text, "Cancel", UiTestRecordStrengths.Weak, "Button");
        AssertTarget(actions[3], UiTestRecordLocatorKinds.Name, "RecorderThemes", UiTestRecordStrengths.Strong, "List");
        Assert.Equal("Dark", actions[3].Value);
        Assert.Equal(1, actions[3].Index);
        Assert.True(actions[3].ItemByText);
        AssertTarget(actions[4], UiTestRecordLocatorKinds.AutomationId, "AgreeCheck", UiTestRecordStrengths.Strong, "CheckBox");
        Assert.Equal("true", actions[4].Value);

        var again = await session.StopUiTestRecordingAsync(new(), timeout.Token);
        Assert.False(again.IsRecording);
        Assert.Empty(again.Steps ?? []);

        var tree = await session.SnapshotAsync(cancellationToken: timeout.Token);
        var themes = await session.DescribeUiTestElementAsync(new(Node(tree, "RecorderThemes").Id), timeout.Token);
        Assert.True(themes.Available, themes.Status);
        Assert.Equal("Dark", themes.Text);
        Assert.Equal(3, themes.ItemCount);
        Assert.True(themes.IsEnabled);
        Assert.False(themes.IsToggle);
        Assert.Equal("RecorderThemes", themes.Target!.Value);
        var agree = await session.DescribeUiTestElementAsync(new(Node(tree, "RecorderAgree").Id), timeout.Token);
        Assert.True(agree.Available, agree.Status);
        Assert.True(agree.IsToggle);
        Assert.True(agree.IsChecked);
        Assert.Equal("AgreeCheck", agree.Target!.Value);
        Assert.False((await session.DescribeUiTestElementAsync(new("no-such-node"), timeout.Token)).Available);
        Assert.False(app.HasExited);
    }

    private static InspectionNode Node(InspectionTree tree, string name) => Assert.Single(tree.Nodes, node => node.Name == name);

    private static void AssertTarget(UiTestRecordStep step, string kind, string value, string strength, string controlType)
    {
        Assert.Equal(kind, step.Target.Kind);
        Assert.Equal(value, step.Target.Value);
        Assert.Equal(strength, step.Target.Strength);
        Assert.Equal(controlType, step.Target.ControlType);
    }

    /// <summary>The steps of the recording the IDE was sent, once there are at least <paramref name="count"/>.</summary>
    private static async Task<List<UiTestRecordStep>> NotifiedAsync(ConcurrentQueue<UiTestRecordStepNotification> notified, long recording, int count,
        CancellationToken token)
    {
        while (true)
        {
            var steps = notified.Where(value => value.Recording == recording).SelectMany(value => value.Steps).ToList();
            if (steps.Count >= count) return steps;
            await Task.Delay(20, token);
        }
    }
}
