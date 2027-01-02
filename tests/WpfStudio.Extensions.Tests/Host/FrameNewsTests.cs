using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Documents;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// What extensions hear about tabs and windows.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class FrameNewsTests(UiThread ui)
{
    [Fact]
    public Task TabsOfFilesComeAndGo() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs", "B.cs");
        var seen = new SeenFrames();
        var cookie = host.Service<SVsUIShell, IVsUIShell7>().AdviseWindowFrameEvents(seen);
        IIdeDocuments documents = host.Workspace;

        var first = await documents.OpenAsync(host.Workspace.PathOf("App", "A.cs"));
        await documents.OpenAsync(host.Workspace.PathOf("App", "B.cs"));
        await documents.CloseAsync(first ?? throw new InvalidOperationException("The file didn't open."), UnsavedText.Drop);
        host.Service<SVsUIShell, IVsUIShell7>().UnadviseWindowFrameEvents(cookie);
        await documents.OpenAsync(host.Workspace.PathOf("App", "A.cs"));

        Assert.Equal(
            [
                "created A.cs", "visible A.cs", "on screen A.cs", "active none > A.cs",
                "created B.cs", "visible B.cs", "off screen A.cs", "on screen B.cs", "active A.cs > B.cs",
                "hidden A.cs", "destroyed A.cs"
            ],
            seen.Calls);
    });

    [Fact]
    public Task WindowTellsWhenItIsShown() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var seen = new SeenFrames();
        host.Service<SVsUIShell, IVsUIShell7>().AdviseWindowFrameEvents(seen);
        var pane = host.Get<IContributionRegistry>().Panes.Single();
        await pane.Handler.CreateAsync(pane);
        var own = new SeenWindow();
        var frame = Assert.IsAssignableFrom<IVsWindowFrame2>(seen.Last);
        ErrorHandler.ThrowOnFailure(frame.Advise(own, out _));

        host.Messenger.Send(new PaneShownMessage(pane.Id, IsShown: true));
        host.Messenger.Send(new PaneShownMessage(pane.Id, IsShown: false));
        host.Messenger.Send(new PaneShownMessage("Extension:unknown", IsShown: true));

        Assert.Equal(["created Sample window", "visible Sample window", "on screen Sample window", "hidden Sample window", "off screen Sample window"], seen.Calls);
        Assert.Equal([__FRAMESHOW.FRAMESHOW_WinShown, __FRAMESHOW.FRAMESHOW_WinHidden], own.Changes);
    });

    [Fact]
    public Task ClosedFileHasNoEntryWhateverListens() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var events = host.Service<DTE, DTE>().Events;
        var closed = new List<string>();
        var ofWindows = events.get_WindowEvents();
        var ofDocuments = events.get_DocumentEvents();
        ofWindows.WindowClosing += window => closed.Add($"window {window.Caption}");
        ofDocuments.DocumentClosing += document => closed.Add($"document {document.Name}");
        IIdeDocuments documents = host.Workspace;

        var opened = await documents.OpenAsync(host.Workspace.PathOf("App", "A.cs"));
        await documents.CloseAsync(opened ?? throw new InvalidOperationException("The file didn't open."), UnsavedText.Drop);

        Assert.Equal(["document A.cs", "window A.cs"], closed.Order());
        Assert.Empty(host.Get<IRunningDocuments>().All);
    });

    private sealed class SeenWindow : IVsWindowFrameNotify
    {
        public List<__FRAMESHOW> Changes { get; } = [];

        public int OnShow(int fShow)
        {
            Changes.Add((__FRAMESHOW)fShow);

            return VSConstants.S_OK;
        }

        public int OnMove() => VSConstants.S_OK;

        public int OnSize() => VSConstants.S_OK;

        public int OnDockableChange(int fDockable) => VSConstants.S_OK;
    }

    private sealed class SeenFrames : IVsWindowFrameEvents
    {
        public List<string> Calls { get; } = [];

        public IVsWindowFrame? Last { get; private set; }

        public void OnFrameCreated(IVsWindowFrame frame)
        {
            Last = frame;
            Calls.Add($"created {NameOf(frame)}");
        }

        public void OnFrameDestroyed(IVsWindowFrame frame) => Calls.Add($"destroyed {NameOf(frame)}");

        public void OnFrameIsVisibleChanged(IVsWindowFrame frame, bool newIsVisible) => Calls.Add($"{(newIsVisible ? "visible" : "hidden")} {NameOf(frame)}");

        public void OnFrameIsOnScreenChanged(IVsWindowFrame frame, bool newIsOnScreen) => Calls.Add($"{(newIsOnScreen ? "on" : "off")} screen {NameOf(frame)}");

        public void OnActiveFrameChanged(IVsWindowFrame? oldFrame, IVsWindowFrame? newFrame) => Calls.Add($"active {NameOf(oldFrame)} > {NameOf(newFrame)}");

        private static string NameOf(IVsWindowFrame? frame) =>
            frame is not null && ErrorHandler.Succeeded(frame.GetProperty((int)__VSFPROPID.VSFPROPID_Caption, out var caption)) ? caption as string ?? "" : "none";
    }
}
