using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.Runtime.Tests;

/// <summary>The call stack's rows. 'S' is a call with source and 'x' one without; brackets hold what is one row.</summary>
public sealed class ExternalFramesTests
{
    [Theory]
    [InlineData("SSS", "SSS")]
    [InlineData("SxxxS", "S[xxx]S")]
    [InlineData("SxSxx", "SxS[xx]")]
    // Stopped in a library: that call stays, the ones it came through do not.
    [InlineData("xxxSxx", "x[xx]S[xx]")]
    [InlineData("xxxx", "xxxx")]
    [InlineData("", "")]
    public void CallsWithoutSourceAreOneRow(string stack, string rows)
    {
        DebugFrame[] frames = [.. stack.Select((kind, index) => new DebugFrame(index, kind.ToString(), kind == 'S' ? @"C:\a.cs" : null, kind == 'S' ? index + 1 : 0))];
        Assert.Equal(rows, string.Concat(ExternalFrames.Group(frames).Select(row => row switch
        {
            DebugFrame frame => frame.Name,
            ExternalFrames external => $"[{string.Concat(external.Frames.Select(frame => frame.Name))}]",
            _ => "?"
        })));
    }

    [Fact]
    public async Task ExternalCodeOpensInPlaceAndForAFrameChosenElsewhere()
    {
        await using var model = new DebuggerViewModel(new DebugSession(), new Inline(), new NoDebugAdapter(), new WeakReferenceMessenger());
        DebugFrame click = new(1, "Click", @"C:\a.cs", 5), raise = new(2, "RaiseEvent", null, 0), invoke = new(3, "Invoke", null, 0), main = new(4, "Main", @"C:\a.cs", 1);
        foreach (var frame in new[] { click, raise, invoke, main }) model.Frames.Add(frame);
        model.ShowExternalCode = true;
        Assert.Equal(4, model.StackRows.Count);
        model.ShowExternalCode = false;
        Assert.Equal(3, model.StackRows.Count);

        // Its row can be selected without leaving the frame that is shown.
        model.SelectedFrame = main;
        var external = Assert.IsType<ExternalFrames>(model.StackRows[1]);
        model.SelectedStackRow = external;
        Assert.Same(main, model.SelectedFrame);
        model.ShowExternalFramesCommand.Execute(external);
        Assert.Equal([click, raise, invoke, main], model.StackRows);
        model.SelectedStackRow = raise;
        Assert.Same(raise, model.SelectedFrame);

        // Chosen in the overlay of all threads, or by an agent.
        model.ShowExternalCode = true;
        model.SelectedFrame = click;
        model.ShowExternalCode = false;
        Assert.Equal(3, model.StackRows.Count);
        model.SelectedFrame = invoke;
        Assert.Equal(4, model.StackRows.Count);
        Assert.Same(invoke, model.SelectedStackRow);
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
