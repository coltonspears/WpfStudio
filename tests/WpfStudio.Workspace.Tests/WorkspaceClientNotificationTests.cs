using System.Collections.Concurrent;
using System.Reflection;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Which accepted C# updates announce a model change, against a stand-in worker that can hold a request until it is cancelled.</summary>
public sealed class WorkspaceClientNotificationTests
{
    [Fact]
    public async Task AResendOfTheAcceptedTextCancelledInTheWorkerAnnouncesNothingButACancelledEditStillDoes()
    {
        await using var client = new WorkspaceClient();
        var worker = HeldWorker.Connect(client);
        string path = Path.GetFullPath("Model.cs");
        int models = 0;
        client.CSharpModelChanged += (_, changed) => { if (changed == path) Interlocked.Increment(ref models); };

        await client.UpdateDocumentAsync(new(path, "class Model { }", 1, Analyze: false));
        Assert.Equal(1, models);

        // An analysis or a XAML scan sends the unchanged text again and is superseded while the worker has it.
        await worker.CancelInWorkerAsync(client, new(path, "class Model { }", 1, Analyze: false));
        await client.UpdateDocumentAsync(new(path, "class Model { }", 1, Analyze: false));
        Assert.Equal(1, models);

        // An edit cancelled in the worker may have been committed there, so going back to the accepted text is announced.
        await worker.CancelInWorkerAsync(client, new(path, "class Model { int Value; }", 2, Analyze: false));
        await client.UpdateDocumentAsync(new(path, "class Model { }", 3, Analyze: false));
        Assert.Equal(2, models);
    }

    [Fact]
    public async Task AXamlResendCancelledInTheWorkerChangesNoFieldsButACancelledEditStillDoes()
    {
        await using var client = new WorkspaceClient();
        var worker = HeldWorker.Connect(client);
        string path = Path.GetFullPath("MainWindow.xaml");
        int fields = 0;
        client.NameProjectionChanged += (_, _) => Interlocked.Increment(ref fields);

        await client.UpdateDocumentAsync(new(path, "<Window x:Name=\"Root\" />", 1, Analyze: false));
        Assert.Equal(1, fields);

        // Each NameProjectionChanged makes every open C# editor drop its diagnostics and analyze again.
        await worker.CancelInWorkerAsync(client, new(path, "<Window x:Name=\"Root\" />", 1, Analyze: false));
        await client.UpdateDocumentAsync(new(path, "<Window x:Name=\"Root\" />", 1, Analyze: false));
        Assert.Equal(1, fields);

        await worker.CancelInWorkerAsync(client, new(path, "<Window x:Name=\"Other\" />", 2, Analyze: false));
        await client.UpdateDocumentAsync(new(path, "<Window x:Name=\"Root\" />", 3, Analyze: false));
        Assert.Equal(2, fields);
    }

    /// <summary>An analysis the stand-in worker has been asked for and answers when the test says so.</summary>
    public sealed class HeldAnalysis
    {
        private readonly TaskCompletionSource _received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<DocumentUpdateResult> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Received => _received.Task;

        public void Answer(DocumentUpdateResult result) => _answer.SetResult(result);

        public void Fail(Exception exception) => _answer.SetException(exception);

        internal Task<DocumentUpdateResult> Receive()
        {
            _received.SetResult();
            return _answer.Task;
        }
    }

    /// <summary>Answers every update, or holds the next one, as the worker does while it computes, until its caller gives up.</summary>
    public class HeldWorker : DispatchProxy
    {
        private readonly ConcurrentQueue<UpdateDocumentRequest> _updates = new();
        private TaskCompletionSource? _received;
        private HeldAnalysis? _analysis;

        /// <summary>Every text the worker was sent, in order.</summary>
        public UpdateDocumentRequest[] Updates => [.. _updates];

        /// <summary>Holds the next analysis; later ones are answered at once again.</summary>
        public HeldAnalysis HoldAnalysis()
        {
            var held = new HeldAnalysis();
            _analysis = held;
            return held;
        }

        public static HeldWorker Connect(WorkspaceClient client)
        {
            var rpc = Create<IWorkspaceRpc, HeldWorker>();
            var field = typeof(WorkspaceClient).GetField("_proxy", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("WorkspaceClient no longer keeps its worker connection in _proxy.");
            field.SetValue(client, rpc);
            return (HeldWorker)(object)rpc;
        }

        public async Task CancelInWorkerAsync(WorkspaceClient client, UpdateDocumentRequest request)
        {
            var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _received = received;
            using var cancel = new CancellationTokenSource();
            var update = client.UpdateDocumentAsync(request, cancel.Token);
            await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => update);
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method is { Name: nameof(IWorkspaceRpc.UpdateDocumentAsync) } && args?[0] is UpdateDocumentRequest request)
            {
                _updates.Enqueue(request);
                if (Interlocked.Exchange(ref _received, null) is { } received)
                {
                    received.TrySetResult();
                    return new TaskCompletionSource<DocumentUpdateResult>().Task; // Never answers: the caller's cancellation ends the wait.
                }
                return Task.FromResult(new DocumentUpdateResult(true, request.Version, []));
            }
            if (method is { Name: nameof(IWorkspaceRpc.AnalyzeDocumentAsync) } && args?[0] is DocumentRequest analyzed)
                return Interlocked.Exchange(ref _analysis, null)?.Receive() ?? Task.FromResult(new DocumentUpdateResult(true, analyzed.Version, []));
            if (method is { Name: nameof(IWorkspaceRpc.PrepareRefreshAsync) }) return Task.FromResult(true);
            if (method is { Name: nameof(IWorkspaceRpc.CommitRefreshAsync) } && args?[0] is LoadWorkspaceRequest load)
                return Task.FromResult(new WorkspaceSnapshot(load.Path, "", [], []));
            if (method?.Name.StartsWith("add_", StringComparison.Ordinal) == true || method?.Name.StartsWith("remove_", StringComparison.Ordinal) == true) return null;
            throw new NotSupportedException(method?.Name);
        }
    }
}
