// Replays the IDE's startup sequence against a solution through the real WorkspaceClient and worker, and reports when each
// step finished, measured from the start of the load. Output is counts and timings, plus the worker's status messages and any
// errors under "note:", which can name projects or files. See README.md.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Workspace;

string? solution = null, host = null, output = null, label = "run";
int tabs = 8;
bool refresh = true;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--solution": solution = Path.GetFullPath(args[++i]); break;
        case "--host": host = Path.GetFullPath(args[++i]); break;
        case "--out": output = Path.GetFullPath(args[++i]); break;
        case "--label": label = args[++i]; break;
        case "--tabs": tabs = int.Parse(args[++i]); break;
        case "--no-refresh": refresh = false; break;
        default: Console.Error.WriteLine("Unknown argument " + args[i]); return 2;
    }
}
if (solution is null || host is null)
{
    Console.Error.WriteLine("Usage: StartupBench --solution <sln|slnx|csproj> --host <WpfStudio.WorkspaceHost.dll or .exe> [--tabs 8] [--no-refresh] [--label name] [--out result.json]");
    return 2;
}

var clock = Stopwatch.StartNew();
var events = new ConcurrentQueue<Step>();
var notes = new ConcurrentQueue<string>();
double Now() => clock.Elapsed.TotalMilliseconds;
async Task<T> Time<T>(string name, Func<Task<T>> action, string? detail = null)
{
    double start = Now();
    try { return await action(); }
    finally { events.Enqueue(new(name, detail, start, Now())); }
}

var perf = new PerfMonitor("harness");
await using var client = new WorkspaceClient(host, perf: perf);
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
var token = timeout.Token;

var snapshot = await Time("load", () => client.LoadAsync(new(solution, "Debug", UseCache: true), token));
var issues = snapshot.Issues.Where(issue => issue.Severity == "Info").Select(issue => issue.Message).ToArray();
bool cached = snapshot.Cached;

// The tabs a developer would have open: XAML views with their code-behind and some other C# files, spread over the solution.
var projectOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
foreach (var project in snapshot.Projects)
    foreach (var file in project.Files) projectOf.TryAdd(file.Path, project.ProjectPath);
var xamlFiles = snapshot.Projects.SelectMany(p => p.Files).Where(f => f.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) && !f.IsGenerated)
    .Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
var csFiles = snapshot.Projects.SelectMany(p => p.Files).Where(f => f.Kind == "Compile" && !f.IsGenerated && f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
    && !f.Path.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase)).Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
var open = new List<Doc>();
int xamlTabs = tabs / 3, codeBehindTabs = tabs / 3, csTabs = tabs - xamlTabs - codeBehindTabs;
for (int i = 0; i < xamlTabs && xamlFiles.Length > 0; i++)
{
    string xaml = xamlFiles[(int)((long)xamlFiles.Length * (2 * i + 1) / (2 * xamlTabs))];
    open.Add(new($"xaml#{i}", xaml, await File.ReadAllTextAsync(xaml, token), projectOf.GetValueOrDefault(xaml)));
    if (i < codeBehindTabs && File.Exists(xaml + ".cs")) open.Add(new($"cs#behind{i}", xaml + ".cs", await File.ReadAllTextAsync(xaml + ".cs", token), projectOf.GetValueOrDefault(xaml)));
}
for (int i = 0; i < csTabs && csFiles.Length > 0; i++)
{
    string cs = csFiles[(int)((long)csFiles.Length * (2 * i + 1) / (2 * csTabs))];
    open.Add(new($"cs#{i}", cs, await File.ReadAllTextAsync(cs, token), projectOf.GetValueOrDefault(cs)));
}

// Error codes per pass, without messages or locations: enough to tell real errors from a model the worker loaded wrongly.
var errorCodes = new ConcurrentDictionary<(string Pass, string Id), int>();
async Task EditorAsync(Doc doc, string pass)
{
    try
    {
        if (doc.IsXaml)
        {
            await Time($"{pass}: xaml sync", () => client.UpdateDocumentAsync(new(doc.Path, doc.Text, 1, Analyze: false), token), doc.Label);
            var result = await Time($"{pass}: xaml analysis", () => client.AnalyzeXamlAsync(new(doc.Path, doc.Text, 1, doc.Project, []), token), doc.Label);
            if (result.Status is { } status) notes.Enqueue($"{pass} {doc.Label}: {status}");
        }
        else
        {
            var result = await Time($"{pass}: cs update+diagnostics", () => client.UpdateDocumentAsync(new(doc.Path, doc.Text, 1), token), doc.Label);
            if (result.Accepted)
                foreach (var error in result.Diagnostics.Where(d => d.Severity == "Error")) errorCodes.AddOrUpdate((pass, error.Id), 1, (_, count) => count + 1);
            await Time($"{pass}: cs decorations", () => client.GetEditorDecorationsAsync(new(doc.Path, 1), token), doc.Label);
        }
        events.Enqueue(new($"{pass}: editor ready", doc.Label, 0, Now()));
    }
    catch (Exception ex) when (ex is not OperationCanceledException) { notes.Enqueue($"{pass} {doc.Label}: {ex.GetType().Name} {ex.Message}"); }
}

async Task ScanAsync(string pass, long generation)
{
    for (int attempt = 0; attempt < 3; attempt++)
    {
        if (attempt > 0) await Task.Delay(500, token);
        foreach (var doc in open.Where(d => !d.IsXaml))
            await Time($"{pass}: scan sync", () => client.UpdateDocumentAsync(new(doc.Path, doc.Text, 1, Analyze: false), token), doc.Label);
        var disk = await Time($"{pass}: scan disk sweep", () => client.RefreshAllDiskDocumentsAsync(token));
        if (!disk.Accepted) { notes.Enqueue($"{pass} disk: {disk.Status}"); continue; }
        var overlays = open.Where(d => d.IsXaml).Select(d => new XamlDocumentOverlay(d.Path, d.Text, 1)).ToArray();
        var result = await Time($"{pass}: project xaml analysis", () => client.AnalyzeXamlProjectAsync(new(generation, overlays), token));
        if (result.Accepted)
        {
            events.Enqueue(new($"{pass}: project xaml done", $"{result.Files.Count} files, {result.Files.Count(f => f.State == "Analyzed")} analyzed", 0, Now()));
            return;
        }
        notes.Enqueue($"{pass} attempt {attempt}: {result.Status}");
    }
}

async Task RefreshAsync()
{
    await Time("background refresh (prepare+commit+replay)", () => client.RefreshAsync(new(solution, "Debug"), token));
    // The shell then syncs every open document, asks for project XAML analysis, and the editors analyze against the new model.
    foreach (var doc in open) await Time("after refresh: sync", () => client.UpdateDocumentAsync(new(doc.Path, doc.Text, 1, Analyze: false), token), doc.Label);
    await Task.WhenAll(open.Select(doc => EditorAsync(doc, "after refresh")).Append(ScanAsync("after refresh", 2)));
}

var work = open.Select(doc => EditorAsync(doc, "open")).Append(ScanAsync("startup", 1)).ToList();
if (cached && refresh) work.Add(RefreshAsync());
await Task.WhenAll(work);
double quiet = Now();

string? workerReport = await client.GetWorkerPerformanceReportAsync(false, token);
long? peak = null, working = null, privateBytes = null;
if (client.WorkerProcessId is { } pid)
{
    using var worker = Process.GetProcessById(pid);
    worker.Refresh();
    peak = worker.PeakWorkingSet64; working = worker.WorkingSet64; privateBytes = worker.PrivateMemorySize64;
}

var steps = events.ToArray();
var summary = steps.GroupBy(s => s.Name).Select(g => new
{
    Step = g.Key,
    Count = g.Count(),
    TotalMs = Math.Round(g.Sum(s => s.EndMs - s.StartMs)),
    MaxMs = Math.Round(g.Max(s => s.EndMs - s.StartMs)),
    LastDoneAtMs = Math.Round(g.Max(s => s.EndMs)),
}).OrderBy(s => s.LastDoneAtMs).ToArray();

Console.WriteLine($"== {label}: {(cached ? "cached start" : "full MSBuild load")}, {snapshot.Projects.Count} projects, {open.Count} tabs ({open.Count(d => d.IsXaml)} XAML), {xamlFiles.Length} XAML files");
foreach (var info in issues) Console.WriteLine("   " + info);
Console.WriteLine($"   {"step",-48} {"n",3} {"max ms",9} {"done at ms",11}");
foreach (var s in summary) Console.WriteLine($"   {s.Step,-48} {s.Count,3} {s.MaxMs,9} {s.LastDoneAtMs,11}");
Console.WriteLine($"   all quiet at {quiet:0} ms; worker peak RSS {peak / 1048576} MiB, now {working / 1048576} MiB, private {privateBytes / 1048576} MiB");
var errors = errorCodes.GroupBy(pair => pair.Key.Pass).ToDictionary(group => group.Key,
    group => new { Count = group.Sum(pair => pair.Value), Codes = group.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.Id, StringComparer.Ordinal).ToDictionary(pair => pair.Key.Id, pair => pair.Value) });
foreach (var pass in new[] { "open", "after refresh" }.Where(errors.ContainsKey))
    Console.WriteLine($"   errors in open C# ({pass}): {errors[pass].Count}: {string.Join(", ", errors[pass].Codes.Take(8).Select(code => $"{code.Key} x{code.Value}"))}");
if (errors.Count == 0) Console.WriteLine("   errors in open C#: none");
foreach (var note in notes.Distinct().Take(20)) Console.WriteLine("   note: " + note);
Console.WriteLine(workerReport);

if (output is not null)
{
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new
    {
        label, cached, projects = snapshot.Projects.Count, tabs = open.Count, xamlFiles = xamlFiles.Length, quietMs = quiet,
        workerPeakBytes = peak, workerWorkingSetBytes = working, workerPrivateBytes = privateBytes, errors, issues,
        summary, steps = steps.OrderBy(s => s.EndMs), notes = notes.Distinct(), workerReport,
        clientReport = PerfReport.Format(perf, "Client"),
    }, new JsonSerializerOptions { WriteIndented = true }), token);
}
return 0;

sealed record Doc(string Label, string Path, string Text, string? Project)
{
    public bool IsXaml => Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);
}
sealed record Step(string Name, string? Detail, double StartMs, double EndMs);
