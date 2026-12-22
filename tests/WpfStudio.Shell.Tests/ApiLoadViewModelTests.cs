using System.Net;
using System.Net.Sockets;
using System.Text;
using WpfStudio.Api.Load;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.App.Features.ApiLoad;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

/// <summary>Tools › API load run: the dropdowns, Start and Stop, the verdict, and what happens with no collection. Every server is one the test starts on the loopback interface.</summary>
public sealed class ApiLoadViewModelTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiLoadTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);
    private readonly List<ApiClientViewModel> _clients = [];

    private async Task<ApiLoadViewModel> LoadAsync(params ApiCollection[] collections)
    {
        var store = new ApiStore(Path.Combine(_root, "api"), PlainSecretProtector.Instance);
        foreach (var collection in collections) await store.SaveCollectionAsync(collection);
        var client = new ApiClientViewModel(store, _proxy, _dialogs, _dialogs, _desktop, _desktop);
        _clients.Add(client);
        var load = new ApiLoadViewModel(client, _desktop, _dialogs, Path.Combine(_root, "api-load"), () => Path.Combine(_root, "Shop.sln"));
        await load.OpenAsync();
        return load;
    }

    private static ApiCollection Shop(string address)
    {
        var collection = new ApiCollection { Name = "Shop", Variables = [new("baseUrl", address)], Requests = [new ApiRequest { Name = "Ping", Url = "{{baseUrl}}/ping" }] };
        collection.Folders.Add(new ApiFolder { Name = "Account", Requests = [new ApiRequest { Name = "Log in", Method = "POST", Url = "{{baseUrl}}/login" }] });
        return collection;
    }

    [Fact]
    public async Task TheDropdownsFillFromTheApiClientsCollections()
    {
        var load = await LoadAsync(Shop("http://127.0.0.1:1"));

        Assert.True(load.IsOpen);
        Assert.True(load.HasCollections);
        Assert.Equal("Shop", Assert.Single(load.Collections).Name);
        Assert.Same(load.Collections[0], load.SelectedCollection);
        Assert.Equal([ApiLoadRunner.EveryRequest, "POST  Account / Log in", "GET  Ping"], load.Requests.Select(choice => choice.Text));
        Assert.Null(load.SelectedRequest!.Value);
        Assert.Equal("No environment", load.SelectedEnvironment!.Name);
        Assert.Equal(["1 user", "5 users", "10 users", "25 users", "50 users", "100 users", "200 users"], load.UserChoices.Select(choice => choice.Text));
        Assert.Equal("No limit", load.Percentile95Choices[0].Text);
        Assert.Equal("No limit", load.ErrorRateChoices[0].Text);
        Assert.True(load.StartCommand.CanExecute(null));

        load.SelectedRequest = load.Requests[2];
        load.SelectedUsers = load.UserChoices[^1];
        load.SelectedStopAfter = load.StopAfterChoices[1];
        Assert.False(load.IsTimed);
        Assert.Equal((200, ApiLoadStopAfter.Iterations, 100), (load.Plan.VirtualUsers, load.Plan.StopAfter, load.Plan.Iterations));
    }

    [Fact]
    public async Task WithNoCollectionNothingCanBeSent()
    {
        var load = await LoadAsync();

        Assert.False(load.HasCollections);
        Assert.Null(load.SelectedCollection);
        Assert.False(load.StartCommand.CanExecute(null));
        await load.StartCommand.ExecuteAsync(null);
        Assert.Null(load.Display);
        Assert.False(load.IsRunning);
        Assert.False(Directory.Exists(Path.Combine(_root, "api-load")));
    }

    [Fact]
    public async Task StartDisablesTheFormAndStopEndsTheRun()
    {
        await using var server = new CountingServer();
        var load = await LoadAsync(Shop(server.Address));
        load.SelectedRequest = load.Requests.Single(choice => choice.Text.EndsWith("Ping", StringComparison.Ordinal));
        load.SelectedUsers = load.UserChoices[0];
        load.SelectedDuration = load.DurationChoices[^1];
        load.SelectedPause = load.PauseChoices[1];

        var run = load.StartCommand.ExecuteAsync(null);
        await WaitForAsync(() => server.Requests >= 2);

        Assert.True(load.IsRunning);
        Assert.False(load.CanEdit);
        Assert.False(load.StartCommand.CanExecute(null));
        Assert.True(load.StopCommand.CanExecute(null));
        Assert.False(load.CopySummaryCommand.CanExecute(null));
        await WaitForAsync(() => load.Display?.Snapshot.Totals.Completed > 0);

        load.StopCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(load.IsRunning);
        Assert.True(load.CanEdit);
        var final = load.Display!.Snapshot;
        Assert.True(final.Finished);
        Assert.True(final.Stopped);
        Assert.StartsWith("Stopped after ", load.Display.Progress, StringComparison.Ordinal);
        Assert.Equal("Stopped early, so it is kept but not compared.", load.Comparison);
        Assert.True(load.CopySummaryCommand.CanExecute(null));
    }

    [Fact]
    public async Task AFinishedRunShowsItsVerdictAndComparesWithTheLastOne()
    {
        await using var server = new CountingServer();
        var load = await LoadAsync(Shop(server.Address));
        load.SelectedRequest = load.Requests.Single(choice => choice.Text.EndsWith("Ping", StringComparison.Ordinal));
        load.SelectedUsers = load.UserChoices[0];
        load.SelectedStopAfter = load.StopAfterChoices[1];
        load.SelectedIterations = load.IterationChoices[0];
        load.SelectedPercentile95 = load.Percentile95Choices[^1];
        load.SelectedErrorRate = load.ErrorRateChoices[1];

        await load.StartCommand.ExecuteAsync(null);

        Assert.Null(load.Error);
        Assert.Equal(10, server.Requests);
        var display = load.Display!;
        Assert.True(display.HasVerdict);
        Assert.True(display.Passed);
        Assert.Equal("Passed", display.Verdict);
        Assert.Equal("10", display.Totals.Requests);
        Assert.Equal("0 %", display.Totals.Errors);
        Assert.EndsWith("no earlier run of this request with this load to compare with.", load.Comparison, StringComparison.Ordinal);

        await load.StartCommand.ExecuteAsync(null);
        Assert.Contains("the last run.", load.Comparison, StringComparison.Ordinal);
        Assert.DoesNotContain("no earlier run", load.Comparison, StringComparison.Ordinal);

        load.CopySummaryCommand.Execute(null);
        Assert.StartsWith("### Load run: Shop · Ping", Assert.Single(_desktop.Copied), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARequestThatCannotBeSentStopsTheRunBeforeItStarts()
    {
        var collection = new ApiCollection { Name = "Broken", Requests = [new ApiRequest { Name = "Nowhere", Url = "{{missing}}/x" }] };
        var load = await LoadAsync(collection);

        await load.StartCommand.ExecuteAsync(null);

        Assert.StartsWith("The load run did not start, and nothing was sent. Nowhere: ", load.Error, StringComparison.Ordinal);
        Assert.Null(load.Display);
        Assert.False(load.IsRunning);
    }

    [Fact]
    public async Task ClosingStopsARunningRun()
    {
        await using var server = new CountingServer();
        var load = await LoadAsync(Shop(server.Address));
        load.SelectedUsers = load.UserChoices[0];
        load.SelectedDuration = load.DurationChoices[^1];
        load.SelectedPause = load.PauseChoices[1];

        var run = load.StartCommand.ExecuteAsync(null);
        await WaitForAsync(() => server.Requests >= 1);
        load.CloseCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(load.IsOpen);
        Assert.False(load.IsRunning);
        Assert.True(load.Display!.Snapshot.Stopped);
    }

    /// <summary>Answers every request on the loopback interface with a small JSON body, one connection per request, and counts them on its own side.</summary>
    private sealed class CountingServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;
        private int _requests;

        public CountingServer()
        {
            _listener.Start();
            _loop = ServeAsync();
        }

        public int Requests => Volatile.Read(ref _requests);
        public string Address => "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;

        private async Task ServeAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    return;
                }
                using (client)
                {
                    try
                    {
                        var stream = client.GetStream();
                        var head = new StringBuilder();
                        var buffer = new byte[8192];
                        while (!head.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                        {
                            var read = await stream.ReadAsync(buffer, _stop.Token);
                            if (read == 0) break;
                            head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                        }
                        if (head.Length == 0) continue;
                        Interlocked.Increment(ref _requests);
                        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}"u8.ToArray(), _stop.Token);
                    }
                    catch (Exception exception) when (exception is IOException or OperationCanceledException or SocketException) { }
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            try
            {
                await _loop;
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException or IOException) { }
            _stop.Dispose();
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var waited = 0; !condition(); waited += 25)
        {
            if (waited > 10_000) throw new TimeoutException("The condition did not become true.");
            await Task.Delay(25);
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var client in _clients) await client.DisposeAsync();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
