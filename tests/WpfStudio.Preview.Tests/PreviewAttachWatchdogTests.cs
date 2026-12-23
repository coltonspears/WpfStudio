using System.Diagnostics;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Preview.Tests;

/// <summary>
/// What the independent watchdog makes of a preview that answers late while its window is being attached. The collection
/// runs alone: one of these tests holds every pool thread of this process.
/// </summary>
[Collection("WPF preview")]
public sealed class PreviewAttachWatchdogTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("WpfStudio.AttachWatchdog.").FullName;
    private readonly PreviewClient _client = new(PreviewHostUnderTest.ExecutablePath);
    private readonly HostNativeTestBridge _bridge = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        // The host's window leaves the bridge with its process, so the process goes first.
        await _client.DisposeAsync();
        _bridge.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task AStandstillOfThisProcessIsNotTakenForASilentHost()
    {
        var session = await RenderAsync(onceJoined: true);
        int host = _client.ProcessId!.Value;
        var attaching = session.UpdateAsync(_bridge.Request(session.Surface, 0));
        await HeldAsync();
        // Long enough for the next heartbeat to be on its way, since they go out every 250 ms.
        await Task.Delay(500);

        // The host is let go at once and answers both requests. Nothing here is free to read that for five seconds, and the
        // heartbeat's three run out meanwhile.
        HoldThreadPool(TimeSpan.FromSeconds(5));
        Release();

        var attached = await attaching;
        Assert.True(attached.Success, attached.Status);
        Assert.True(session.IsAvailable);
        await session.DeactivateAsync();
        Assert.Equal(host, _client.ProcessId);
    }

    [Fact]
    public async Task AHostThatIsBusyBeforeItsWindowJoinsTheEditorIsLeftToFinish()
    {
        var session = await RenderAsync(onceJoined: false);
        int host = _client.ProcessId!.Value;
        var attaching = session.UpdateAsync(_bridge.Request(session.Surface, 0));
        await HeldAsync();
        Assert.Equal(0, _bridge.ChildFor(host));
        await Task.Delay(TimeSpan.FromSeconds(4.5));
        Release();

        var attached = await attaching;
        Assert.True(attached.Success, attached.Status);
        Assert.NotEqual(0, _bridge.ChildFor(host));
        await session.DeactivateAsync();
        Assert.Equal(host, _client.ProcessId);
    }

    [Fact]
    public async Task AHostThatHangsOnceItsWindowHasJoinedIsEndedPromptlyAndTheFailureSaysWhy()
    {
        var session = await RenderAsync(onceJoined: true);
        using var host = Process.GetProcessById(_client.ProcessId!.Value);
        _ = host.Handle;
        var attaching = session.UpdateAsync(_bridge.Request(session.Surface, 0));
        await HeldAsync();
        Assert.NotEqual(0, _bridge.ChildFor(host.Id));

        await host.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => attaching);
        Assert.Contains("did not answer a heartbeat for three seconds", failure.Message, StringComparison.Ordinal);
        Assert.False(session.IsAvailable);
        Assert.False(session.IsAttached);
        var late = await Assert.ThrowsAsync<InvalidOperationException>(() => session.UpdateAsync(_bridge.Request(session.Surface, 0)));
        Assert.Contains("did not answer a heartbeat for three seconds", late.Message, StringComparison.Ordinal);
    }

    private async Task<IPreviewInteractionSession> RenderAsync(bool onceJoined)
    {
        var rendered = await _client.RenderAsync(new("C:/preview/HeldAttach.xaml",
            $"<probe:HeldAttachControl xmlns:probe='clr-namespace:WpfStudio.Preview.Tests;assembly=WpfStudio.Preview.Tests' OnceJoined='{onceJoined}' Folder='{SecurityElement.Escape(_folder)}'/>",
            1, 400, 300, typeof(HeldAttachControl).Assembly.Location, AppContext.BaseDirectory));
        Assert.True(rendered.Success, string.Join("\n", rendered.Diagnostics.Select(diagnostic => diagnostic.Message)));
        return Assert.IsAssignableFrom<IPreviewInteractionSession>(_client.CreateInteractionSession(rendered.Surface!));
    }

    private async Task HeldAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!File.Exists(HeldAttachControl.HeldFile(_folder)))
            await Task.Delay(20, deadline.Token);
    }

    private void Release() => File.WriteAllText(HeldAttachControl.ReleaseFile(_folder), "");

    /// <summary>Keeps everything that is queued to this process's thread pool waiting, as a pool with too few threads does.</summary>
    private static void HoldThreadPool(TimeSpan time)
    {
        long until = Environment.TickCount64 + (long)time.TotalMilliseconds;
        // The pool adds a thread or two a second when none is free, and each of those finds another of these.
        int holders = ThreadPool.ThreadCount + 100;
        for (int i = 0; i < holders; i++)
            ThreadPool.UnsafeQueueUserWorkItem(_ => Thread.Sleep((int)Math.Max(0, until - Environment.TickCount64)), null);
    }
}

/// <summary>Holds the preview's thread in the middle of attaching its window, until a file says to go on. Only ever created in the isolated host.</summary>
public sealed class HeldAttachControl : TextBlock
{
    private const int ShowWindowMessage = 0x0018;
    private const int StyleChangedMessage = 0x007D;
    private bool _held;

    public HeldAttachControl() => Loaded += (_, _) => (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(Hold);

    /// <summary>Hold when the window is shown inside the editor's container; otherwise when it is made a child window, which comes before it joins one.</summary>
    public bool OnceJoined { get; set; }

    public string Folder { get; set; } = "";

    public static string HeldFile(string folder) => Path.Combine(folder, "held");

    public static string ReleaseFile(string folder) => Path.Combine(folder, "release");

    private nint Hold(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        bool reached = OnceJoined ? message == ShowWindowMessage && wParam != 0 : message == StyleChangedMessage;
        if (!reached || _held) return 0;
        _held = true;
        File.WriteAllText(HeldFile(Folder), "");
        while (!File.Exists(ReleaseFile(Folder)))
            Thread.Sleep(20);
        return 0;
    }
}
