using System.Net;
using System.Net.Sockets;
using System.Text;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

/// <summary>An agent's send through the API client: what the send itself made secret never reaches the agent.</summary>
public sealed class ApiClientAgentSendTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiClientAgentSendTests-" + Guid.NewGuid().ToString("N"));
    private readonly List<ApiClientViewModel> _clients = [];

    [Fact]
    public async Task AValueCapturedIntoASecretVariableIsNotReturnedToTheAgent()
    {
        var captured = "session-" + Guid.NewGuid().ToString("N")[..12];
        await using var server = new OneAnswerServer($$"""{"token":"{{captured}}"}""");
        var store = new ApiStore(_root, PlainSecretProtector.Instance);
        var request = new ApiRequest
        {
            Name = "Log in", Method = "GET", Url = server.Address + "/login",
            Captures = [new ResponseCapture { Variable = "session", Source = CaptureSource.JsonValue, Expression = "$.token", Secret = true }],
        };
        await store.SaveCollectionAsync(new ApiCollection { Name = "Shop", Requests = [request] });
        var dialogs = new FakeDialogs();
        var desktop = new FakeDesktop();
        var client = new ApiClientViewModel(store, new StudioWebProxy(ProxyConfiguration.Direct), dialogs, dialogs, desktop, desktop);
        _clients.Add(client);

        // No environment: the capture is stored in the collection's own variables, which the send had copied before it went out.
        var response = await client.SendForAgentAsync(request.Id, "", _ => null, CancellationToken.None);

        Assert.Equal(200, response.Status);
        Assert.Equal(["session"], response.Captured);
        Assert.DoesNotContain(captured, response.Body, StringComparison.Ordinal);
        Assert.Equal("""{"token":"{{session}}"}""", response.Body);
    }

    /// <summary>Answers every request on the loopback interface with the same JSON.</summary>
    private sealed class OneAnswerServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        public OneAnswerServer(string body)
        {
            _listener.Start();
            _loop = ServeAsync(body);
        }

        public string Address => "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;

        private async Task ServeAsync(string body)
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
                    var stream = client.GetStream();
                    var head = new StringBuilder();
                    var buffer = new byte[8192];
                    while (!head.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                    {
                        var read = await stream.ReadAsync(buffer);
                        if (read == 0) break;
                        head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                    }
                    var answer = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(answer));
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

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var client in _clients) await client.DisposeAsync();
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }
}
