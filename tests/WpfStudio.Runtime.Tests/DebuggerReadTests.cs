using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.Runtime.Tests;

/// <summary>
/// The reads the IDE's tools for agents use: they finish with what the debugger reports, where the pane's rows fill in
/// after a selection and stop at 200 members.
/// </summary>
public sealed class DebuggerReadTests
{
    [Fact]
    public Task MembersPastTheFirst200AreReadByPage() => OnUiThreadAsync(async (model, adapter) =>
    {
        model.IsStopped = true;
        var page = await model.ReadVariablesAsync(ScriptedAdapter.Collection, 300, 60);
        Assert.Equal(Enumerable.Range(300, 60).Select(i => $"[{i}]"), page.Select(variable => variable.Name));
        var last = await model.ReadVariablesAsync(ScriptedAdapter.Collection, 420, 60);
        Assert.Equal(30, last.Count);
        Assert.Equal("[449]", last[^1].Name);
        Assert.DoesNotContain(last, variable => variable.Name.StartsWith("Next ", StringComparison.Ordinal));
    });

    [Fact]
    public Task TheStateHasEveryScopesLocalsOnceTheSlowestHasAnswered() => OnUiThreadAsync(async (model, adapter) =>
    {
        model.IsStopped = true;
        adapter.Hold(ScriptedAdapter.SlowScope);
        var reading = model.ReadStoppedStateAsync(1, 20, 60);
        var held = await adapter.NextHeldAsync();
        await Task.Delay(200);
        Assert.False(reading.IsCompleted);
        await adapter.AnswerAsync(held);
        var state = await reading;
        Assert.Equal(["Main", "Run", "Start"], state.Frames.Select(frame => frame.Name));
        Assert.Equal(["frame 20 a", "frame 20 b", "slow"], state.Locals.Select(variable => variable.Name));
        Assert.False(state.MoreLocals);
    });

    [Fact]
    public Task LocalsAreCutAtWhatWasAskedAndSaySo() => OnUiThreadAsync(async (model, adapter) =>
    {
        model.IsStopped = true;
        var state = await model.ReadStoppedStateAsync(0, 2, 1);
        Assert.Equal(["Main", "Run"], state.Frames.Select(frame => frame.Name));
        Assert.Equal(["frame 10 a"], state.Locals.Select(variable => variable.Name));
        Assert.True(state.MoreLocals);
    });

    [Fact]
    public Task AProgramThatRunsOnWhileItIsReadIsNotReportedAsStopped() => OnUiThreadAsync(async (model, adapter) =>
    {
        model.IsStopped = true;
        adapter.Hold(ScriptedAdapter.SlowScope);
        var reading = model.ReadStoppedStateAsync(1, 20, 60);
        var held = await adapter.NextHeldAsync();
        await adapter.SendEventAsync("continued");
        for (int i = 0; i < 100 && model.IsStopped; i++) await Task.Delay(20);
        await adapter.AnswerAsync(held);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reading);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ReadVariablesAsync(ScriptedAdapter.Collection, 0, 10));
    });

    private static Task OnUiThreadAsync(Func<DebuggerViewModel, ScriptedAdapter, Task> test)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    var session = new DebugSession();
                    await using var adapter = await ScriptedAdapter.AttachAsync(session);
                    await using var model = new DebuggerViewModel(session, new TestDispatcher(dispatcher), new NoDebugAdapter(), new WeakReferenceMessenger());
                    await test(model, adapter);
                    result.TrySetResult();
                }
                catch (Exception exception)
                {
                    result.TrySetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Debugger read regression" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private sealed class TestDispatcher(Dispatcher dispatcher) : IUiDispatcher
    {
        public void Post(Action action) => dispatcher.BeginInvoke(action);
        public Task InvokeAsync(Action action, CancellationToken cancellationToken = default) => dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).Task;
    }

    /// <summary>
    /// A program stopped in Main, called from Run and Start (frames 10, 20, 30). Each frame has two scopes: references
    /// frame + 1 and frame + 2, with two locals and one. Reference 99 is a collection of 450 elements.
    /// </summary>
    private sealed class ScriptedAdapter : IAsyncDisposable
    {
        public const int Collection = 99, SlowScope = 22;
        private readonly NamedPipeServerStream pipe;
        private readonly Channel<JsonElement> held = Channel.CreateUnbounded<JsonElement>();
        private readonly SemaphoreSlim writer = new(1, 1);
        private readonly Task loop;
        private int holding;

        private ScriptedAdapter(NamedPipeServerStream pipe)
        {
            this.pipe = pipe;
            loop = Task.Run(RunAsync);
        }

        public static async Task<ScriptedAdapter> AttachAsync(DebugSession session)
        {
            var name = "WpfStudio.DapTest." + Guid.NewGuid().ToString("N");
            var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await Task.WhenAll(server.WaitForConnectionAsync(), client.ConnectAsync());
            var transport = new DapTransport(client, client);
            // As launching does, so that the adapter's events reach the session and the model.
            transport.EventReceived += (Action<string, JsonElement>)Delegate.CreateDelegate(typeof(Action<string, JsonElement>), session, "OnEvent");
            transport.Start();
            typeof(DebugSession).GetField("transport", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(session, transport);
            return new ScriptedAdapter(server);
        }

        /// <summary>The next request for the variables of <paramref name="reference"/> waits for <see cref="AnswerAsync"/>.</summary>
        public void Hold(int reference) => Volatile.Write(ref holding, reference);

        public async Task<JsonElement> NextHeldAsync()
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await held.Reader.ReadAsync(deadline.Token);
        }

        public Task SendEventAsync(string name) => WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new { type = "event", @event = name, body = new { threadId = 1 } }));

        public Task AnswerAsync(JsonElement request)
        {
            var arguments = request.GetProperty("arguments");
            object body = request.GetProperty("command").GetString() switch
            {
                "stackTrace" => new { stackFrames = new[] { Frame(10, "Main"), Frame(20, "Run"), Frame(30, "Start") }.Take(arguments.GetProperty("levels").GetInt32()).ToArray() },
                "scopes" => new { scopes = new[] { new { name = "Locals", variablesReference = arguments.GetProperty("frameId").GetInt32() + 1 }, new { name = "More", variablesReference = arguments.GetProperty("frameId").GetInt32() + 2 } } },
                "variables" => new { variables = Variables(arguments.GetProperty("variablesReference").GetInt32(), arguments.GetProperty("start").GetInt32(), arguments.GetProperty("count").GetInt32()) },
                _ => new { },
            };
            return WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new { type = "response", request_seq = request.GetProperty("seq").GetInt32(), success = true, body }));
        }

        private static object Frame(int id, string name) => new { id, name, line = id };

        private static object[] Variables(int reference, int start, int count)
        {
            string[] names = reference == Collection ? [.. Enumerable.Range(0, 450).Select(i => $"[{i}]")]
                : reference == SlowScope ? ["slow"]
                : reference % 10 == 1 ? [$"frame {reference - 1} a", $"frame {reference - 1} b"] : [];
            return [.. names.Skip(start).Take(count).Select(name => new { name, value = "1", type = "int", variablesReference = 0 })];
        }

        private async Task WriteAsync(byte[] payload)
        {
            await writer.WaitAsync();
            try
            {
                await DapTransport.WriteFrameAsync(pipe, payload);
            }
            finally
            {
                writer.Release();
            }
        }

        private async Task RunAsync()
        {
            try
            {
                while (await DapTransport.ReadFrameAsync(pipe) is { } request)
                {
                    int hold = Volatile.Read(ref holding);
                    if (hold != 0 && request.GetProperty("command").GetString() == "variables"
                        && request.GetProperty("arguments").GetProperty("variablesReference").GetInt32() == hold)
                    {
                        Volatile.Write(ref holding, 0);
                        held.Writer.TryWrite(request);
                    }
                    else await AnswerAsync(request);
                }
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException) { }
        }

        public async ValueTask DisposeAsync()
        {
            await pipe.DisposeAsync();
            await loop;
        }
    }
}
