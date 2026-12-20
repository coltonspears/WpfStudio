using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.Runtime.Tests;

/// <summary>"Break at function" suggests method names as a name is typed, and keeps any name typed.</summary>
public sealed class DebuggerFunctionSuggestionTests
{
    private const string Missing = @"Z:\no-such-folder\netcoredbg.exe";

    private static DebuggerViewModel Create() =>
        new(new DebugSession { AdapterPath = Missing }, new Inline(), new NoDebugAdapter(), new WeakReferenceMessenger()) { FunctionSearchDelay = TimeSpan.Zero };

    [Fact]
    public async Task TypedTextIsSearchedAndAPickedNameIsNotSearchedAgain()
    {
        await using var model = Create();
        var queries = new List<string>();
        model.FunctionNameSource = (query, _) =>
        {
            queries.Add(query);
            return Task.FromResult<IReadOnlyList<string>>(["Order.Save", "Order.SaveAll"]);
        };

        model.FunctionBreakpointName = "S";
        Assert.Empty(queries);
        Assert.Empty(model.FunctionNameSuggestions);

        model.FunctionBreakpointName = "Sav";
        Assert.Equal(["Sav"], queries);
        Assert.Equal(["Order.Save", "Order.SaveAll"], model.FunctionNameSuggestions);

        model.FunctionBreakpointName = "Order.Save";
        Assert.Equal(["Sav"], queries);
        Assert.Equal(["Order.Save", "Order.SaveAll"], model.FunctionNameSuggestions);

        model.FunctionBreakpointName = "";
        Assert.Empty(model.FunctionNameSuggestions);
        // A name nothing matches stays as typed; it can still be added.
        Assert.Equal("", model.FunctionBreakpointName);
    }

    [Fact]
    public async Task AnOlderSearchThatFinishesLateIsIgnored()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        await using var model = Create();
        var pending = new Dictionary<string, TaskCompletionSource<IReadOnlyList<string>>>();
        var cancelled = new List<string>();
        model.FunctionNameSource = (query, token) =>
        {
            var answer = new TaskCompletionSource<IReadOnlyList<string>>();
            pending[query] = answer;
            token.Register(() => cancelled.Add(query));
            return answer.Task;
        };

        model.FunctionBreakpointName = "Lo";
        model.FunctionBreakpointName = "Load";
        Assert.Equal(["Lo"], cancelled);

        // Without a synchronization context each answer is handled inside SetResult, so the order is the one written here.
        pending["Load"].SetResult(["Loader.Load"]);
        Assert.Equal(["Loader.Load"], model.FunctionNameSuggestions);
        pending["Lo"].SetResult(["Logger.Log"]);
        Assert.Equal(["Loader.Load"], model.FunctionNameSuggestions);
    }

    [Fact]
    public async Task ASearchThatFailsSuggestsNothing()
    {
        await using var model = Create();
        model.FunctionNameSource = (_, _) => Task.FromException<IReadOnlyList<string>>(new InvalidOperationException("No workspace is open."));

        model.FunctionBreakpointName = "Save";

        Assert.Empty(model.FunctionNameSuggestions);
        Assert.Equal("", model.Error);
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
