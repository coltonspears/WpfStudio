using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// What listeners hear about folders.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class SolutionEventsTests(UiThread ui)
{
    [Fact]
    public Task FoldersOpenAndClose() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var listener = new FolderListener();
        ErrorHandler.ThrowOnFailure(host.Service<SVsSolution, IVsSolution>().AdviseSolutionEvents(listener, out _));

        host.Messenger.Send(new IdeStateChangedMessage(new IdeState { Folder = @"C:\one" }));
        host.Messenger.Send(new IdeStateChangedMessage(new IdeState { Folder = @"C:\one", IsBuilding = true }));
        host.Messenger.Send(new IdeStateChangedMessage(new IdeState { Folder = @"C:\two" }));
        host.Messenger.Send(new IdeStateChangedMessage(new IdeState()));

        Assert.Equal([@"opened C:\one", @"closing C:\one", @"closed C:\one", @"opened C:\two", @"closing C:\two", @"closed C:\two"], listener.Seen);
    });
}
