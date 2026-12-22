using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows.Threading;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

/// <summary>The collection runner with a data file: its preview, the columns the requests use, and results by row.</summary>
public sealed class ApiDataRunViewModelTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiDataRunTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);

    [Fact]
    public Task ADataFileIsPreviewedAndItsRowsReplaceTheIterations() => OnDispatcherAsync(async () =>
    {
        await using var client = await ClientAsync();
        var collection = await CollectionAsync(client, "https://api.example.com");
        collection.Requests.Add(new ApiRequest { Name = "Get user", Url = "{{baseUrl}}/users/{{id}}?region={{region}}", Headers = [new KeyValue("X-Trace", "{{traceId}}")] });
        client.RunCollectionCommand.Execute(client.Tree[0]);
        var runner = Assert.IsType<ApiRunnerViewModel>(client.Runner);
        await runner.Data.Restoring;
        Assert.True(runner.IterationsEnabled);
        Assert.False(runner.Data.HasFile);

        var lines = Enumerable.Range(1, 25).Select(row => $"{row},region-{row},note {row},200").Prepend("id,region,note,expectedStatus");
        var path = await WriteAsync("users.csv", string.Join("\r\n", lines));
        await runner.Data.LoadAsync(path);

        Assert.Equal("", runner.Data.Problem);
        Assert.True(runner.Data.HasFile);
        Assert.Equal(25, runner.Data.RowCount);
        // The first 20 rows are shown, and the note says there are more.
        Assert.Equal(ApiDataRunViewModel.PreviewRows, runner.Data.Preview.Count);
        Assert.Equal(1, runner.Data.Preview[0].Number);
        Assert.Equal(["1", "region-1", "note 1", "200"], runner.Data.Preview[0].Cells.Select(cell => cell.Text));
        Assert.Contains("20 of 25", runner.Data.PreviewNote, StringComparison.Ordinal);
        // A column is used when a request refers to it; expectedStatus is the run's own status check.
        Assert.Equal(["id:used", "region:used", "note:unused", "expectedStatus:status check"], runner.Data.Columns.Select(column => column.Name + ":" + column.Usage));
        Assert.Equal([true, true, false, true], runner.Data.Columns.Select(column => column.IsUsed));
        // traceId is in no column, no environment and not the collection: the run would send it as typed.
        Assert.Contains("{{traceId}}", runner.Data.MissingVariables, StringComparison.Ordinal);
        Assert.DoesNotContain("{{id}}", runner.Data.MissingVariables, StringComparison.Ordinal);
        Assert.DoesNotContain("{{baseUrl}}", runner.Data.MissingVariables, StringComparison.Ordinal);

        // The rows are the passes: the iterations box gives way to the rows chosen.
        Assert.False(runner.IterationsEnabled);
        Assert.Equal("Every row (25)", runner.Data.IterationsText);
        Assert.True(runner.RunCommand.CanExecute(null));
        runner.Data.FromRow = 3;
        runner.Data.ToRow = 5;
        Assert.Equal([2, 3, 4], runner.Data.SelectedRows);
        Assert.Equal("Rows 3 to 5 (3)", runner.Data.IterationsText);
        runner.Data.FromRow = 6;
        Assert.Empty(runner.Data.SelectedRows);
        Assert.Equal("No rows", runner.Data.IterationsText);
        Assert.False(runner.RunCommand.CanExecute(null));

        await runner.Data.ClearCommand.ExecuteAsync(null);
        Assert.True(runner.IterationsEnabled);
        Assert.Empty(runner.Data.Preview);
        Assert.Empty(runner.Data.Columns);
        Assert.Equal("", runner.Data.MissingVariables);
        Assert.True(runner.RunCommand.CanExecute(null));
    });

    [Fact]
    public Task AMalformedFileSaysWhereAndIsNotUsed() => OnDispatcherAsync(async () =>
    {
        await using var client = await ClientAsync();
        var collection = await CollectionAsync(client, "https://api.example.com");
        collection.Requests.Add(new ApiRequest { Name = "Get user", Url = "{{baseUrl}}/users/{{id}}" });
        client.RunCollectionCommand.Execute(client.Tree[0]);
        var runner = Assert.IsType<ApiRunnerViewModel>(client.Runner);
        await runner.Data.Restoring;

        var path = await WriteAsync("broken.csv", "id,name\n1,Ada\n2,\"Grace\n");
        await runner.Data.LoadAsync(path);

        Assert.False(runner.Data.HasFile);
        Assert.Contains("Line 3", runner.Data.Problem, StringComparison.Ordinal);
        Assert.Equal(path, runner.Data.FilePath);
        Assert.True(runner.IterationsEnabled);
        Assert.True(runner.Data.ClearCommand.CanExecute(null));
    });

    [Fact]
    public Task ARunWithADataFileListsItsResultsUnderEachRowAndRemembersTheFile() => OnDispatcherAsync(async () =>
    {
        await using var server = new JsonServer("""{"ok":true}""");
        await using var client = await ClientAsync();
        var collection = await CollectionAsync(client, server.Address);
        collection.Requests.Add(new ApiRequest { Name = "Get user", Url = "{{baseUrl}}/users/{{id}}" });
        collection.Requests.Add(new ApiRequest { Name = "List orders", Url = "{{baseUrl}}/orders?user={{id}}" });
        client.RunCollectionCommand.Execute(client.Tree[0]);
        var runner = Assert.IsType<ApiRunnerViewModel>(client.Runner);
        await runner.Data.Restoring;

        // The server always answers 200, so the row that expects 404 fails.
        var path = await WriteAsync("people.csv", "id,name,expectedStatus\r\n7,Ada,200\r\n8,Grace,404\r\n9,Linus,200\r\n");
        await runner.Data.LoadAsync(path);
        await runner.RunCommand.ExecuteAsync(null);

        var report = runner.Report!;
        Assert.Equal(6, report.Results.Count);
        Assert.Equal([0, 0, 1, 1, 2, 2], report.Results.Select(result => result.DataRowIndex ?? -1));
        Assert.Equal(2, report.Failed);
        Assert.Contains(server.Requests, request => request.StartsWith("GET /users/8 ", StringComparison.Ordinal));
        Assert.Contains(server.Requests, request => request.StartsWith("GET /orders?user=9 ", StringComparison.Ordinal));

        // A header per row, with its number and first two values, then that row's results.
        Assert.Equal(["row", "result", "result", "row", "result", "result", "row", "result", "result"],
            runner.ListedResults.Select(item => item is ApiDataRunGroupViewModel ? "row" : "result"));
        var groups = runner.ListedResults.OfType<ApiDataRunGroupViewModel>().ToArray();
        Assert.Equal(["Row 1  ·  7  ·  Ada", "Row 2  ·  8  ·  Grace", "Row 3  ·  9  ·  Linus"], groups.Select(group => group.Title));
        Assert.Equal(["2 requests passed", "2 of 2 failed", "2 requests passed"], groups.Select(group => group.Outcome));
        Assert.Equal(["Success", "ClientError", "Success"], groups.Select(group => group.Tone));
        Assert.Equal(6, runner.Results.Count);

        // The row that failed can be run again on its own.
        Assert.Equal([1], runner.Data.FailedRows);
        runner.Data.OnlyFailed = true;
        Assert.Equal([1], runner.Data.SelectedRows);
        Assert.Equal("The row that failed last time (1)", runner.Data.IterationsText);

        var csv = Path.Combine(_root, "results.csv");
        _dialogs.SavePaths.Enqueue(csv);
        await runner.ExportCsvCommand.ExecuteAsync(null);
        Assert.StartsWith("Row,id,name,expectedStatus,", await File.ReadAllTextAsync(csv), StringComparison.Ordinal);

        // The next time the runner opens for this collection, the file and the row that failed are back.
        runner.CloseCommand.Execute(null);
        client.RunCollectionCommand.Execute(client.Tree[0]);
        var reopened = Assert.IsType<ApiRunnerViewModel>(client.Runner);
        await reopened.Data.Restoring;
        Assert.Equal(path, reopened.Data.FilePath);
        Assert.Equal(3, reopened.Data.RowCount);
        Assert.Equal([1], reopened.Data.FailedRows);
        Assert.False(reopened.IterationsEnabled);
    });

    private async Task<ApiClientViewModel> ClientAsync()
    {
        var client = new ApiClientViewModel(new ApiStore(_root, PlainSecretProtector.Instance), _proxy, _dialogs, _dialogs, _desktop, _desktop);
        await client.InitializeAsync();
        return client;
    }

    private async Task<ApiCollection> CollectionAsync(ApiClientViewModel client, string baseUrl)
    {
        _dialogs.Prompts.Enqueue("People");
        await client.NewCollectionCommand.ExecuteAsync(null);
        var collection = Assert.Single(client.Collections);
        collection.Variables[0].Value = baseUrl;
        return collection;
    }

    private async Task<string> WriteAsync(string name, string text)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, name);
        await File.WriteAllTextAsync(path, text);
        return path;
    }

    /// <summary>On a dispatcher thread, as in the app, so the run's progress reaches the list in order.</summary>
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
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }

    /// <summary>Answers every request on the loopback interface with the same JSON, and keeps each request's head.</summary>
    private sealed class JsonServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;
        private readonly string _body;

        public JsonServer(string body)
        {
            _body = body;
            _listener.Start();
            // On the thread pool, so the loop does not wait for the test's dispatcher thread.
            _loop = Task.Run(ServeAsync);
        }

        public System.Collections.Concurrent.ConcurrentQueue<string> Requests { get; } = new();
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
                    var stream = client.GetStream();
                    var head = new StringBuilder();
                    var buffer = new byte[8192];
                    while (!head.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                    {
                        var read = await stream.ReadAsync(buffer);
                        if (read == 0) break;
                        head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                    }
                    Requests.Enqueue(head.ToString());
                    var response = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(_body)}\r\nConnection: close\r\n\r\n{_body}";
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(response));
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

    public Task DisposeAsync()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        return Task.CompletedTask;
    }
}
