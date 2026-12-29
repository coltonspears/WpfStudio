using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.Runtime.Tests;

/// <summary>The commands of the Breakpoints tab, which take the rows that are selected.</summary>
public sealed class BreakpointListTests
{
    [Fact]
    public async Task SeveralBreakpointsAreToggledAndRemovedTogether()
    {
        await using var model = new DebuggerViewModel(new DebugSession(), new Inline(), new NoDebugAdapter(), new WeakReferenceMessenger());
        BreakpointViewModel first = new() { Path = @"C:\src\Orders.cs", Line = 4 }, second = new() { Path = @"C:\src\Orders.cs", Line = 9, Enabled = false }, third = new() { Path = @"C:\src\Shop.cs", Line = 1 };
        foreach (var breakpoint in new[] { first, second, third }) model.Breakpoints.Add(breakpoint);
        Assert.Equal("Orders.cs:9", second.Place);

        // One that is off turns all of them on, as a check box for several does.
        await model.ToggleBreakpointsCommand.ExecuteAsync(new List<object> { first, second });
        Assert.All(model.Breakpoints, breakpoint => Assert.True(breakpoint.Enabled));
        await model.ToggleBreakpointsCommand.ExecuteAsync(new List<object> { first, second });
        Assert.Equal([false, false, true], model.Breakpoints.Select(breakpoint => breakpoint.Enabled));

        await model.RemoveBreakpointCommand.ExecuteAsync(new List<object> { first, third });
        Assert.Equal([second], model.Breakpoints);

        // Without a list, the one that is selected, and nothing when none is.
        await model.RemoveBreakpointCommand.ExecuteAsync(null);
        Assert.Equal([second], model.Breakpoints);
        model.SelectedBreakpoint = second;
        await model.RemoveBreakpointCommand.ExecuteAsync(null);
        Assert.Empty(model.Breakpoints);
    }

    private sealed class Inline : IUiDispatcher
    {
        public void Post(Action action) => action();

        public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
        {
            action();
            return Task.CompletedTask;
        }
    }
}
