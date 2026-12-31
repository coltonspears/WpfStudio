using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.Runtime.Tests;

/// <summary>
/// A terminal under an overlay. Its browser is a window that Windows would draw over it.
/// </summary>
public sealed class TerminalCoverTests
{
    private static readonly Color Background = Color.FromRgb(0x20, 0x60, 0xA0);

    [Fact]
    public Task ACoveredTerminalIsAPictureUntilItIsUncovered() => RunAsync(async (window, surface, token) =>
    {
        var browser = await StartedBrowserAsync(surface, token);

        // A page that has not drawn its text yet gives a picture without any.
        await UntilAsync(async () =>
        {
            TerminalSurface.SetIsCovered(window, false);
            await Task.Delay(200, token);
            TerminalSurface.SetIsCovered(window, true);
            await Task.Delay(400, token);

            return ColoursOf(surface).Length > 1;
        }, token);

        Assert.False(browser.IsVisible);
        Assert.Contains(Background, ColoursOf(surface));

        TerminalSurface.SetIsCovered(window, false);
        Assert.True(browser.IsVisible);
        Assert.Equal([default], ColoursOf(surface));
    });

    [Fact]
    public Task ATerminalThatStartsUnderAnOverlayIsReadyWhenItCloses() => RunAsync(async (window, surface, token) =>
    {
        TerminalSurface.SetIsCovered(window, true);
        var browser = await StartedBrowserAsync(surface, token);
        Assert.False(browser.IsVisible);
        Assert.Equal([Background], ColoursOf(surface));

        TerminalSurface.SetIsCovered(window, false);

        Assert.True(browser.IsVisible);
        await UntilAsync(async () => await AskAsync<int>(browser, "terminal.cols") > 60, token);
    });

    [Fact]
    public Task AnOverlayThatClosesAtOnceLeavesTheTerminal() => RunAsync(async (window, surface, token) =>
    {
        var browser = await StartedBrowserAsync(surface, token);

        TerminalSurface.SetIsCovered(window, true);
        TerminalSurface.SetIsCovered(window, false);
        await Task.Delay(500, token);

        Assert.True(browser.IsVisible);
        Assert.Equal([default], ColoursOf(surface));
    });

    private static async Task<WebView2> StartedBrowserAsync(TerminalSurface surface, CancellationToken token = default)
    {
        WebView2? browser = null;
        await UntilAsync(async () =>
        {
            browser = surface.Content as WebView2;

            return browser?.CoreWebView2 is not null
                && await AskAsync<string>(browser, "typeof received") == "object";
        }, token);

        return browser ?? throw new InvalidOperationException("The terminal has no browser.");
    }

    /// <summary>
    /// The colours of what WPF itself draws for the terminal: the browser's window is no part of that.
    /// </summary>
    private static Color[] ColoursOf(TerminalSurface surface)
    {
        surface.UpdateLayout();
        int width = (int)surface.ActualWidth;
        int height = (int)surface.ActualHeight;
        var picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(surface);
        uint[] pixels = new uint[width * height];
        picture.CopyPixels(pixels, width * sizeof(uint), 0);

        return
        [
            .. pixels
                .Distinct()
                .Select(pixel => Color.FromArgb((byte)(pixel >> 24), (byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel))
        ];
    }

    private static async Task<T> AskAsync<T>(WebView2 browser, string script) =>
        JsonSerializer.Deserialize<T>(await browser.ExecuteScriptAsync(script)) ?? throw new InvalidOperationException("No answer to: " + script);

    private static async Task UntilAsync(Func<Task<bool>> isSo, CancellationToken token = default)
    {
        while (!await isSo())
        {
            await Task.Delay(50, token);
        }
    }

    private static async Task RunAsync(Func<Window, TerminalSurface, CancellationToken, Task> test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var data = Directory.CreateTempSubdirectory("WpfStudio.Terminal.");
        var thread = new Thread(() => ShowWindow(data, test, completion))
        {
            IsBackground = true,
            Name = "Terminal cover test"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(150));
        }
        finally
        {
            await TerminalRenderingTests.RemoveAsync(data);
        }
    }

    private static void ShowWindow(DirectoryInfo data, Func<Window, TerminalSurface, CancellationToken, Task> test, TaskCompletionSource completion)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var window = new Window
        {
            Width = 900,
            Height = 300,
            Opacity = 0,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None
        };
        TerminalSurface.SetDataFolder(window, data.FullName);
        TerminalSurface.SetHost(window, new BlueHost());
        window.Loaded += async (_, _) =>
        {
            ConPtySession? session = null;
            try
            {
                // A guard against a hang, not a time budget.
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                session = new ConPtySession(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/Q", data.FullName);
                var surface = new TerminalSurface
                {
                    Session = session
                };
                window.Content = surface;
                await test(window, surface, timeout.Token);
                completion.TrySetResult();
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
            finally
            {
                if (session is not null)
                {
                    await session.DisposeAsync();
                }

                window.Close();
                dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            }
        };
        window.Show();
        Dispatcher.Run();
    }

    private sealed class BlueHost : ITerminalHost, IClipboardService
    {
        public event Action? LookChanged
        {
            add { }
            remove { }
        }

        public TerminalLook Look { get; } = new()
        {
            Colours = new TerminalColours
            {
                Background = Background.ToString(System.Globalization.CultureInfo.InvariantCulture).Replace("#FF", "#", StringComparison.Ordinal)
            }
        };

        public IClipboardService Clipboard => this;

        public IReadOnlyList<string> LinkFolders => [];

        public void OpenFile(string path, int line, int column)
        {
        }

        public void OpenPage(string address)
        {
        }

        public void Report(string message)
        {
        }

        public string? TryGetText() => null;

        public bool TrySetText(string text) => false;
    }
}
