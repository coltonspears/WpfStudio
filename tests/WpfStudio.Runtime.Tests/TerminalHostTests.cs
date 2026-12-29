using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.Runtime.Tests;

/// <summary>What a terminal does with the program it is in: its look, the clipboard and links. In the page as it ships.</summary>
public sealed class TerminalHostTests
{
    [Fact]
    public async Task TheLookTheClipboardAndLinksAreTheHosts()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var data = Directory.CreateTempSubdirectory("WpfStudio.Terminal.");
        var order = Path.Combine(data.FullName, "Order.cs");
        await File.WriteAllTextAsync(order, "class Order;");
        var thread = new Thread(() =>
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
            var host = new Host();
            TerminalSurface.SetDataFolder(window, data.FullName);
            TerminalSurface.SetHost(window, host);
            window.Loaded += async (_, _) =>
            {
                ConPtySession? session = null;
                try
                {
                    // A guard against a hang, not a time budget.
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                    session = new ConPtySession(Environment.GetEnvironmentVariable("COMSPEC")!, "/Q", data.FullName);
                    var surface = new TerminalSurface { Session = session };
                    window.Content = surface;
                    await UseAsync(surface, session, host, order, timeout.Token);
                    completion.TrySetResult();
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
                finally
                {
                    if (session is not null) await session.DisposeAsync();
                    window.Close();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            };
            window.Show();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "Terminal host test"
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

    private static async Task UseAsync(TerminalSurface surface, ConPtySession session, Host host, string order, CancellationToken token)
    {
        WebView2? browser = null;
        await UntilAsync(async () =>
        {
            browser = surface.Content as WebView2;
            return browser?.CoreWebView2 is not null && await browser.ExecuteScriptAsync("typeof received") == "\"object\"";
        });

        // The look is there from the first drawing on, and follows the host's.
        Assert.Equal("#101112", await AskAsync<string>("terminal.options.theme.background"));
        Assert.Equal("\"Consolas\", monospace", await AskAsync<string>("terminal.options.fontFamily"));
        host.Look = host.Look with
        {
            FontSize = 17,
            Colours = host.Look.Colours with { Background = "#FAFAFA" }
        };
        await UntilAsync(async () => await AskAsync<double>("terminal.options.fontSize") == 17);
        Assert.Equal("#FAFAFA", await AskAsync<string>("terminal.options.theme.background"));
        Assert.Equal("#FAFAFA", await AskAsync<string>("document.documentElement.style.getPropertyValue('--background')"));

        await session.WriteAsync("echo Order.cs(3,5) and Missing.cs(1) at https://example.com/a?b=c.\r", token);
        await UntilAsync(async () => (await AskAsync<string>(Transcript)).Contains("\nOrder.cs(3,5)", StringComparison.Ordinal));
        await AskAsync<string>($$"""
            (() => {
              const row = {{Transcript}}.split('\n').findIndex(line => line.startsWith('Order.cs(3,5)'));
              window.found = null;
              links.provideLinks(row + 1, found => { window.found = found; });
              return '';
            })()
            """);
        await UntilAsync(async () => await AskAsync<bool>("window.found !== null"));
        // Only what is there is a link.
        Assert.Equal(["Order.cs(3,5)", "https://example.com/a?b=c"], await AskAsync<string[]>("window.found.map(link => link.text)"));
        Assert.Equal("1 to 13", await AskAsync<string>("window.found[0].range.start.x + ' to ' + window.found[0].range.end.x"));
        await AskAsync<string>("window.found.forEach(link => link.activate({ ctrlKey: false })), ''");
        await AskAsync<string>("window.found.forEach(link => link.activate({ ctrlKey: true })), ''");
        await UntilAsync(() => Task.FromResult(host.Opened.Count == 2));
        Assert.Equal([$"{order}:3:5", "https://example.com/a?b=c"], host.Opened.Order(StringComparer.Ordinal));

        // A number that is no line is a program's own business.
        await AskAsync<string>("send({ type: 'open', path: window.found[0].text.split('(')[0], line: 99999999999999999999, column: 1 }), ''");
        await UntilAsync(() => Task.FromResult(host.Opened.Count == 3));
        Assert.Equal(order + ":1:1", host.Opened[^1]);

        // Ctrl+C is the program's until something is selected.
        const string copy = "handleKey({ type: 'keydown', ctrlKey: true, code: 'KeyC', preventDefault() { } })";
        Assert.True(await AskAsync<bool>(copy));
        await AskAsync<string>("terminal.selectAll(), ''");
        Assert.False(await AskAsync<bool>(copy));
        await UntilAsync(() => Task.FromResult(host.Text is not null));
        Assert.Contains("Order.cs(3,5) and Missing.cs(1)", host.Text, StringComparison.Ordinal);
        Assert.False(await AskAsync<bool>("terminal.hasSelection()"));

        host.Text = "echo PASTED\u001b_TEXT";
        Assert.False(await AskAsync<bool>("handleKey({ type: 'keydown', ctrlKey: true, code: 'KeyV', preventDefault() { } })"));
        await UntilAsync(async () => (await AskAsync<string>(Transcript)).Contains("PASTED_TEXT", StringComparison.Ordinal));

        async Task<T> AskAsync<T>(string script) => JsonSerializer.Deserialize<T>(await browser!.ExecuteScriptAsync(script))!;

        async Task UntilAsync(Func<Task<bool>> isSo)
        {
            while (!await isSo()) await Task.Delay(50, token);
        }
    }

    private const string Transcript = "Array.from({ length: terminal.buffer.active.length }, (_, row) => terminal.buffer.active.getLine(row).translateToString(true)).join('\\n')";

    private sealed class Host : ITerminalHost, IClipboardService
    {
        public List<string> Opened { get; } = [];
        public string? Text { get; set; }

        public TerminalLook Look
        {
            get;
            set
            {
                field = value;
                LookChanged?.Invoke();
            }
        } = new()
        {
            FontFamily = "Consolas",
            Colours = new() { Background = "#101112" }
        };

        public event Action? LookChanged;

        public IClipboardService Clipboard => this;
        public IReadOnlyList<string> LinkFolders => [];

        public void OpenFile(string path, int line, int column) => Opened.Add($"{path}:{line}:{column}");
        public void Report(string message) => Opened.Add(message);
        public void OpenPage(string address) => Opened.Add(address);
        public string? TryGetText() => Text;

        public bool TrySetText(string text)
        {
            Text = text;
            return true;
        }
    }
}
