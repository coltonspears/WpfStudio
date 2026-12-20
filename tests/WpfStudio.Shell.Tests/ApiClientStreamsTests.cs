using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows.Threading;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

/// <summary>A request's kept responses, its live stream and the requests found in code, as the API client shows them.</summary>
public sealed class ApiClientStreamsTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiClientStreamsTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);
    private ApiClientViewModel? _client;

    private async Task<ApiClientViewModel> ClientAsync()
    {
        _client = new ApiClientViewModel(new ApiStore(_root, PlainSecretProtector.Instance), _proxy, _dialogs, _dialogs, _desktop, _desktop);
        await _client.InitializeAsync();
        return _client;
    }

    [Fact]
    public async Task AWebSocketAddressConnectsInsteadOfSending()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;

        tab.UrlText = "https://api.example.com/items";
        Assert.Equal(("Send", false), (tab.SendLabel, tab.IsWebSocket));
        tab.UrlText = "wss://api.example.com/live";
        Assert.Equal(("Connect", true), (tab.SendLabel, tab.IsWebSocket));
        Assert.False(tab.Stream.CanSend);
    }

    [Fact]
    public async Task EarlierResponsesShowWithoutASendAndADraftSaysWhereTheyAreKept()
    {
        var client = await ClientAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        Assert.False(tab.ShowResponsePanel);

        tab.ShowHistoryCommand.Execute(null);

        Assert.Equal(ApiRequestTabViewModel.HistorySection, tab.ResponseSection);
        Assert.True(tab.ShowResponsePanel);
        Assert.True(tab.History.IsDraft);
        Assert.False(tab.History.HasEntries);
        Assert.Contains("Save it to a collection", tab.History.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindingRequestsInCodeNeedsASolution()
    {
        var client = await ClientAsync();
        Assert.False(client.CodeSearch.CanSearch);

        await client.CodeSearch.FindCommand.ExecuteAsync(null);

        Assert.False(client.CodeSearch.HasResults);
        Assert.StartsWith("Open a solution", client.CodeSearch.Summary, StringComparison.Ordinal);
    }

    // The dispatcher thread is held while the server sends everything and closes, so the stream's start reaches the UI
    // after its events were read and after the sender finished: the order a fast, short stream gives on a busy UI thread.
    [Fact]
    public Task EventsThatArriveBeforeTheUiLearnsOfTheStreamAreAllShown() => OnDispatcherAsync(async () =>
    {
        await using var server = new RawServer(Head + "data: 1\n\ndata: 2\n\nevent: done\ndata: 3\n\n");
        var (client, tab) = await EventTabAsync(server);

        var sending = tab.SendCommand.ExecuteAsync(null);
        // Blocking waits, not awaits: an await would let the dispatcher run the stream's start before its events arrive.
        Assert.True(server.Served.Wait(TimeSpan.FromSeconds(30)));
        // Time for the sender to read what was written and see the connection close. Should it need longer, the
        // stream's start is simply shown before its last events, and what is checked below holds in that order too.
        Thread.Sleep(500);
        await sending;

        Assert.Equal(["1", "2", "3"], tab.Stream.Entries.Select(entry => entry.Data));
        Assert.False(tab.Stream.IsLive);
        Assert.StartsWith("The server ended the stream.", tab.Stream.StateText, StringComparison.Ordinal);
        Assert.Equal(ApiRequestTabViewModel.StreamSection, tab.ResponseSection);
        Assert.StartsWith("200", tab.Response!.StatusText, StringComparison.Ordinal);
        await client.DisposeAsync();
    });

    [Fact]
    public Task AStreamThatIsCutOffEndsAndKeepsItsEvents() => OnDispatcherAsync(async () =>
    {
        // Chunked, and the connection closes before the last chunk.
        await using var server = new RawServer("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n9\r\ndata: 1\n\n\r\n");
        var (client, tab) = await EventTabAsync(server);

        await tab.SendCommand.ExecuteAsync(null);

        Assert.Equal("1", Assert.Single(tab.Stream.Entries).Data);
        Assert.False(tab.Stream.IsLive);
        Assert.StartsWith("The connection was lost: ", tab.Stream.StateText, StringComparison.Ordinal);
        Assert.False(tab.Response!.HasError);
        Assert.Equal(ApiRequestTabViewModel.StreamSection, tab.ResponseSection);
        Assert.StartsWith("The connection was lost: ", client.Status, StringComparison.Ordinal);
        await client.DisposeAsync();
    });

    [Fact]
    public Task StopEndsAStreamTheServerKeepsOpen() => OnDispatcherAsync(async () =>
    {
        await using var server = new RawServer(Head + "data: 1\n\n", holdOpen: true);
        var (client, tab) = await EventTabAsync(server);

        var sending = tab.SendCommand.ExecuteAsync(null);
        await WaitForAsync(() => tab.Stream.Entries.Count == 1);
        Assert.True(tab.Stream.IsLive);
        tab.Stream.StopCommand.Execute(null);
        await sending.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(tab.Stream.IsLive);
        Assert.Equal("Stopped.", tab.Stream.StateText);
        Assert.Equal("1", Assert.Single(tab.Stream.Entries).Data);
        await client.DisposeAsync();
    });

    private const string Head = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n";

    private async Task<(ApiClientViewModel Client, ApiRequestTabViewModel Tab)> EventTabAsync(RawServer server)
    {
        var client = new ApiClientViewModel(new ApiStore(_root, PlainSecretProtector.Instance), _proxy, _dialogs, _dialogs, _desktop, _desktop);
        await client.InitializeAsync();
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab!;
        tab.UrlText = server.Address + "/events";
        return (client, tab);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var waited = 0; !condition(); waited += 25)
        {
            if (waited > 10_000) throw new TimeoutException("The condition did not become true.");
            await Task.Delay(25);
        }
    }

    private static Task OnDispatcherAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await action();
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    /// <summary>Answers one request with the text given, then closes the connection, or keeps it open until disposed.</summary>
    private sealed class RawServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly TaskCompletionSource _served = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task _loop;

        public RawServer(string response, bool holdOpen = false)
        {
            _listener.Start();
            // On the thread pool: started on the test's dispatcher thread, the loop would continue there after each
            // await, and a test that holds that thread would never be answered.
            _loop = Task.Run(() => ServeAsync(response, holdOpen));
        }

        public string Address => "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;
        /// <summary>Done once the whole answer was written.</summary>
        public Task Served => _served.Task;

        private async Task ServeAsync(string response, bool holdOpen)
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                var stream = client.GetStream();
                var head = new StringBuilder();
                var buffer = new byte[8192];
                while (!head.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    var read = await stream.ReadAsync(buffer, _stop.Token);
                    if (read == 0) return;
                    head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }
                await stream.WriteAsync(Encoding.UTF8.GetBytes(response), _stop.Token);
                await stream.FlushAsync(_stop.Token);
                _served.TrySetResult();
                if (holdOpen) await Task.Delay(Timeout.Infinite, _stop.Token);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException or IOException) { }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            await _loop;
            _stop.Dispose();
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_client is not null) await _client.DisposeAsync();
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }
}
