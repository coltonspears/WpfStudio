using System.IO.Pipes;
using StreamJsonRpc;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Profiling;
using WpfStudio.Profiling.Tracing;

var index = Array.IndexOf(args, "--pipe");
if (index < 0 || index + 1 >= args.Length)
{
    Console.Error.WriteLine("Usage: WpfStudio.ProfilingHost --pipe <name> [--mode memory|trace]");
    return 2;
}
var modeIndex = Array.IndexOf(args, "--mode");
var mode = modeIndex >= 0 && modeIndex + 1 < args.Length ? args[modeIndex + 1] : "memory";
if (mode is not ("memory" or "trace"))
{
    Console.Error.WriteLine($"Unknown mode '{mode}'. Use memory or trace.");
    return 2;
}
try
{
    using var pipe = new NamedPipeServerStream(args[index + 1], PipeDirection.InOut, 1,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    using var connectionTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    await pipe.WaitForConnectionAsync(connectionTimeout.Token);
    // System.Text.Json serializes the large analysis results several times faster than the default Newtonsoft formatter.
    // The client must use the same formatter.
    using var rpc = new JsonRpc(new HeaderDelimitedMessageHandler(pipe, pipe, new SystemTextJsonFormatter()));
    // Expose the contract only: the engine's Dispose and other public members must not be callable over the pipe.
    if (mode == "trace")
    {
        // One worker serves every recording and open trace of the application. When the pipe closes, disposing the
        // engine ends its recordings; the processes they recorded keep running.
        await using var engine = new TraceProfilerEngine();
        rpc.AddLocalRpcTarget<ITraceProfiler>(engine, null);
        rpc.StartListening();
        await WhenDisconnected(rpc);
    }
    else
    {
        await using var engine = new MemoryProfilerEngine();
        rpc.AddLocalRpcTarget<IMemoryProfilerRpc>(engine, null);
        rpc.StartListening();
        await rpc.Completion;
    }
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex);
    return 1;
}

// A lost client must still let the engine stop its recordings, so a broken pipe ends the wait the same way a closed one does.
static async Task WhenDisconnected(JsonRpc rpc)
{
    try
    {
        await rpc.Completion;
    }
    catch (Exception ex) when (ex is IOException or ObjectDisposedException or ConnectionLostException or OperationCanceledException) { }
}
