// Replays what the IDE asks of the language worker when a solution opens, through the real WorkspaceClient and worker, and
// reports when each step finished, measured from the start of the load. The output is counts, timings and compiler error codes,
// plus the worker's status messages and any errors under "note:", which can name projects or files. See README.md.
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Workspace;

if (Options.Parse(args) is not { } options)
{
    Console.Error.WriteLine(Options.Usage);
    return 2;
}
// Set before the worker starts, which inherits it and then sizes its thread pool and its own limits for these processors.
if (options.Processors is { } mask && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
    Process.GetCurrentProcess().ProcessorAffinity = mask;

using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
var timeline = new Timeline();
var perf = new PerfMonitor("client");
await using var client = new WorkspaceClient(options.Host, perf: perf);

var snapshot = await timeline.TimeAsync("load", null, () => client.LoadAsync(new(options.Solution, "Debug", UseCache: true), timeout.Token));
var session = new Session(client, timeline, timeout.Token);
await session.OpenAsync(snapshot, options.Tabs);
if (options.Later is { } later) session.OpenLater(later);
// As the shell does: a saved model that nothing has overtaken needs no refresh.
if (snapshot is { Cached: true, Verified: false } && options.Refresh) session.Refresh(options.Solution);
double quiet = await session.WhenQuietAsync();

string? workerReport = await client.GetWorkerPerformanceReportAsync(false, timeout.Token);
double workerSeconds = 0;
long workerPeak = 0;
if (client.WorkerProcessId is { } id)
{
    using var worker = Process.GetProcessById(id);
    workerSeconds = worker.TotalProcessorTime.TotalSeconds;
    workerPeak = worker.PeakWorkingSet64;
}

string start = snapshot switch
{
    { Verified: true } => "saved model, unchanged",
    { Cached: true } => "saved model, refreshed by MSBuild",
    _ => "full MSBuild load",
};
var result = session.Summarize(options.Label, start, snapshot, quiet, workerSeconds, workerPeak, perf);
Report.Write(result, timeline, snapshot);
if (options.Reports)
{
    Console.WriteLine(PerfReport.Format(perf, "Client"));
    Console.WriteLine(workerReport);
}
if (options.Output is { } output)
{
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    var everything = new
    {
        result,
        steps = timeline.Steps.OrderBy(step => step.EndMs),
        notes = timeline.Notes,
        clientReport = PerfReport.Format(perf, "Client"),
        workerReport,
    };
    await File.WriteAllTextAsync(output, JsonSerializer.Serialize(everything, new JsonSerializerOptions { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals }));
}
return 0;
