using CommunityToolkit.Mvvm.Input;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.Runtime.Tests;

/// <summary>What the lists of values keep while a program is stepped through. The scripted program is in the fake adapter, as "walk".</summary>
public sealed partial class DebuggerFlowTests
{
    [Fact]
    public Task ARowStaysOpenAndSaysWhatChangedWhileStepping() => WithAttachedModelAsync("walk", async model =>
    {
        await StopAsync(model, null, "total=1", "order={Order}");
        var order = Row(model, "order");
        order.IsExpanded = true;
        await Until(() => order.Children.Count == 2);
        var lines = order.Children[1];
        lines.IsExpanded = true;
        await Until(() => lines.Children is [{ Name: "Count" }]);
        Assert.Equal((0, 1, 2), (order.Depth, lines.Depth, lines.Children[0].Depth));
        Assert.All(model.Locals, row => Assert.False(row.IsChanged));

        await StopAsync(model, model.StepOverCommand, "found=True", "total=2", "order={Order}");
        Assert.True(Row(model, "total").IsChanged);
        // A name that was not there before has nothing to differ from.
        Assert.False(Row(model, "found").IsChanged);
        Assert.Same(order, Row(model, "order"));
        await Until(() => lines.Children[0].ReadAt == order.ReadAt);
        Assert.Equal(("1", false), (lines.Children[0].Value, lines.Children[0].IsChanged));

        await StopAsync(model, model.StepIntoCommand, "item=3");
        await StopAsync(model, model.StepOutCommand, "found=True", "total=2", "order={Order}");
        Assert.Same(order, Row(model, "order"));
        Assert.False(Row(model, "total").IsChanged);
        await Until(() => lines.Children is [{ Value: "3" }]);
        Assert.True(lines.Children[0].IsChanged);

        // Another call of the method has nothing to do with the values of the last one.
        await StopAsync(model, model.StepIntoCommand, "item=5");
        Assert.False(model.Locals[0].IsChanged);
    });

    [Fact]
    public Task LookingAtAnotherFrameChangesNoValue() => WithAttachedModelAsync("walk", async model =>
    {
        await StopAsync(model, null, "total=1", "order={Order}");
        await StopAsync(model, model.StepOverCommand, "found=True", "total=2", "order={Order}");
        await StopAsync(model, model.StepIntoCommand, "item=3");

        model.SelectedFrame = model.Frames[1];
        await UntilShown(model, "found=True", "total=2", "order={Order}");
        Assert.False(Row(model, "total").IsChanged);
        model.SelectedFrame = model.Frames[0];
        await UntilShown(model, "item=3");
        Assert.False(model.Locals[0].IsChanged);
    });

    [Fact]
    public Task AWatchSaysWhatChangedAndCanBeTakenOffTheList() => WithAttachedModelAsync("walk", async model =>
    {
        await StopAsync(model, null, "total=1", "order={Order}");
        await model.WatchValueCommand.ExecuteAsync(Row(model, "total"));
        var watch = model.Watches.Single(row => row.Name == "total");
        Assert.Equal(("1", false), (watch.Value, watch.IsChanged));

        await StopAsync(model, model.StepOverCommand, "found=True", "total=2", "order={Order}");
        await Until(() => watch.Value == "2");
        Assert.True(watch.IsChanged);

        await model.RemoveWatchCommand.ExecuteAsync(watch);
        Assert.DoesNotContain(model.Watches, row => row.Name == "total");
    });

    private static DebugVariableViewModel Row(DebuggerViewModel model, string name) => model.Locals.Single(row => row.Name == name);

    private static async Task StopAsync(DebuggerViewModel model, IAsyncRelayCommand? step, params string[] locals)
    {
        int before = model.Locals.Count == 0 ? -1 : model.Locals[0].ReadAt;
        if (step is not null) await step.ExecuteAsync(null);
        await Until(() => model.Locals.Count > 0 && model.Locals[0].ReadAt > before);
        await UntilShown(model, locals);
    }

    private static Task UntilShown(DebuggerViewModel model, params string[] locals) =>
        Until(() => model.Locals.Select(row => $"{row.Name}={row.Value}").SequenceEqual(locals));
}
