using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Shell.Tests;

public sealed class ExtensionPaneTests
{
    [Fact]
    public async Task PaneShownAgainWhileItOpensIsMadeOnce()
    {
        var handler = new SlowHandler();
        var pane = new ExtensionPaneViewModel("Extension:1", "Results", new WeakReferenceMessenger());
        pane.Connect(new ContributedPane("Extension:1", "Results", "Test", PaneSide.Right, handler));

        pane.IsShown = true;
        pane.IsShown = false;
        pane.IsShown = true;
        handler.Content.SetResult("content");
        await pane.FillAsync();

        Assert.Equal("content", pane.Content);
        Assert.Equal(1, handler.Asked);
    }

    private sealed class SlowHandler : IPaneHandler
    {
        public TaskCompletionSource<object> Content { get; } = new();

        public int Asked { get; private set; }

        public Task<object> CreateAsync(ContributedPane pane, CancellationToken cancellationToken = default)
        {
            Asked++;

            return Content.Task;
        }
    }
}
