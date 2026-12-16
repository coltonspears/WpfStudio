using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Profiling.Tracing;

// TEMPORARY, removed before this branch is merged.
//   record <program> <data folder> <output folder> [seconds after the start is reported]
//     Starts the program under WpfStudio's trace profiler with WPFSTUDIO_DATA_DIRECTORY set, waits for its
//     performance log to report "shell initialized", stops recording and closes the program. Prints the trace's path.
//   export <trace> <output.gz> [end ms]
//     Writes frames, stacks, samples and events of the trace as gzipped text.
var invariant = CultureInfo.InvariantCulture;
if (args is ["record", var program, var data, var output, ..])
{
    double settle = args.Length > 4 ? double.Parse(args[4], invariant) : 2;
    await using var engine = new TraceProfilerEngine();
    var environment = new Dictionary<string, string> { ["WPFSTUDIO_DATA_DIRECTORY"] = data };
    var options = new TraceRecordingOptions(SampleCpu: true, Allocations: false, Spans: false, Providers: ["WpfStudio:0xFFFFFFFFFFFFFFFF:5"], BufferMegabytes: 1024);
    var status = await engine.StartRecordingAsync(new(output, Launch: new(program, Environment: environment), Options: options));
    Console.WriteLine($"recording {status.ProcessName} ({status.ProcessId}) into {status.Path}");
    string log = Path.Combine(data, "Logs", "performance.log");
    var deadline = DateTime.UtcNow.AddSeconds(180);
    bool reported = false;
    while (DateTime.UtcNow < deadline && !reported)
    {
        await Task.Delay(200);
        try { reported = File.Exists(log) && ReadShared(log).Contains("shell initialized", StringComparison.Ordinal); }
        catch (IOException) { }
    }
    Console.WriteLine(reported ? "the start was reported" : "the start was NOT reported in time");
    await Task.Delay(TimeSpan.FromSeconds(settle));
    var summary = await engine.StopRecordingAsync(status.RecordingId);
    Console.WriteLine($"trace: {summary.Source}");
    Console.WriteLine($"duration {summary.DurationMs:N0} ms, {summary.SampleCount:N0} samples every {summary.SampleIntervalMs:N2} ms, {summary.EventCount:N0} events, {summary.LostEvents:N0} lost, complete {summary.IsComplete}, runtime {summary.Runtime}");
    foreach (string limit in summary.Limits) Console.WriteLine("limit: " + limit);
    try
    {
        using var process = Process.GetProcessById(status.ProcessId);
        if (!process.CloseMainWindow() || !process.WaitForExit(30000)) process.Kill(true);
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
    if (File.Exists(log)) Console.WriteLine(ReadShared(log));
    return reported ? 0 : 1;
}
if (args is ["export", var trace, var target, ..])
{
    double end = args.Length > 3 ? double.Parse(args[3], invariant) : double.MaxValue;
    var model = TraceFileReader.Read(trace, CancellationToken.None);
    using var file = File.Create(target);
    using var zip = new GZipStream(file, CompressionLevel.SmallestSize);
    using var writer = new StreamWriter(zip, new UTF8Encoding(false)) { NewLine = "\n" };
    writer.WriteLine($"#trace\t{model.ProcessName}\t{model.ProcessId}\t{model.Runtime}\t{model.ProcessorCount}\t{model.StartedAt:O}\t{model.DurationMs.ToString("F1", invariant)}\t{model.SampleIntervalMs.ToString("F3", invariant)}\t{model.EventCount}\t{model.LostEvents}\t{model.IsComplete}");
    // Only the stacks and frames that samples and events before the end refer to.
    var nodeIds = new Dictionary<int, int> { [0] = 0 };
    var frameIds = new Dictionary<int, int>();
    var nodes = new List<(int Parent, int Frame)> { (-1, -1) };
    var frames = new List<int>();
    int Node(int node)
    {
        if (node <= 0) return 0;
        if (nodeIds.TryGetValue(node, out int id)) return id;
        int parent = Node(model.Stacks.Parent(node));
        int frame = model.Stacks.Frame(node);
        if (!frameIds.TryGetValue(frame, out int frameId)) { frameId = frames.Count; frameIds[frame] = frameId; frames.Add(frame); }
        id = nodes.Count;
        nodes.Add((parent, frameId));
        nodeIds[node] = id;
        return id;
    }
    var samples = new StringBuilder();
    int kept = 0;
    for (int i = 0; i < model.SampleCount; i++)
    {
        if (model.SampleTime[i] > end) break;
        // A thread with nothing to do says nothing about the start; its samples are most of the trace.
        if (model.SampleState[i] == (byte)TraceThreadState.Idle && model.Threads[model.SampleThread[i]].Kind != "UI" && model.Threads[model.SampleThread[i]].Kind != "Main") continue;
        samples.Append(((long)Math.Round(model.SampleTime[i] * 1000)).ToString(invariant)).Append('\t').Append(model.SampleThread[i]).Append('\t').Append(Node(model.SampleStack[i])).Append('\t')
            .Append(model.SampleState[i]).Append('\t').Append(((int)Math.Round(model.SampleWeight[i] * 1000)).ToString(invariant)).Append('\n');
        kept++;
    }
    var events = new StringBuilder();
    foreach (var item in model.Events)
    {
        if (item.TimeMs > end || item.Kind == TraceEventKind.Allocation) continue;
        events.Append((int)item.Kind).Append('\t').Append(item.TimeMs.ToString("F3", invariant)).Append('\t').Append(item.DurationMs.ToString("F3", invariant)).Append('\t').Append(item.ThreadId).Append('\t')
            .Append(Node(item.Stack)).Append('\t').Append(Clean(item.Title)).Append('\t').Append(Clean(item.Detail)).Append('\t').Append(Clean(string.Join("; ", item.Properties.Select(p => p.Name + "=" + p.Value)))).Append('\n');
    }
    writer.WriteLine("#threads");
    for (int i = 0; i < model.Threads.Length; i++)
    {
        var thread = model.Threads[i];
        writer.WriteLine($"{i}\t{thread.Id}\t{Clean(thread.Name)}\t{thread.Kind}\t{thread.Samples}\t{thread.FirstMs.ToString("F1", invariant)}\t{thread.LastMs.ToString("F1", invariant)}\t{string.Join(",", thread.StateMs.Select(ms => ms.ToString("F0", invariant)))}");
    }
    writer.WriteLine("#frames");
    foreach (int frame in frames) writer.WriteLine($"{Clean(model.Frames[frame].Method)}\t{Clean(model.Frames[frame].Module)}\t{(model.Frames[frame].IsUserCode ? 1 : 0)}");
    writer.WriteLine("#nodes");
    for (int i = 1; i < nodes.Count; i++) writer.WriteLine($"{nodes[i].Parent}\t{nodes[i].Frame}");
    writer.WriteLine("#samples");
    writer.Write(samples);
    writer.WriteLine("#events");
    writer.Write(events);
    writer.Flush();
    Console.WriteLine($"exported {kept:N0} of {model.SampleCount:N0} samples, {frames.Count:N0} frames, {nodes.Count:N0} stack nodes, {model.Events.Length:N0} events of {model.DurationMs:N0} ms");
    foreach (var thread in model.Threads.OrderByDescending(t => t.ActiveMs + t.BlockedMs).Take(12))
        Console.WriteLine($"  thread {thread.Id} {thread.Kind} '{thread.Name}': active {thread.ActiveMs:N0} ms, blocked {thread.BlockedMs:N0} ms, {thread.Samples:N0} samples, {thread.FirstMs:N0}..{thread.LastMs:N0} ms");
    return 0;
}
Console.Error.WriteLine("usage: record <program> <data folder> <output folder> [settle seconds] | export <trace> <output.gz> [end ms]");
return 2;

static string Clean(string? text) => (text ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
static string ReadShared(string path)
{
    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    using var reader = new StreamReader(stream);
    return reader.ReadToEnd();
}
