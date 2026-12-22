using System.Diagnostics;
using System.Globalization;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Replays what the editor asks the language worker while somebody types and moves around in a large solution, and writes how
/// long each kind of request took as a Markdown table. It loads a whole solution and takes minutes, so it returns at once unless
/// <c>WPFSTUDIO_BENCH=1</c>; CI and an ordinary test run never measure anything.
/// </summary>
/// <remarks>
/// <para><c>WPFSTUDIO_BENCH_SOLUTION</c> names the solution (by default this repository's <c>WpfStudio.sln</c>; use a restored copy,
/// because the worker writes generated sources beside nothing but its own caches, and an edit here is never saved, but a copy keeps
/// before and after measurements on the same source). <c>WPFSTUDIO_BENCH_OUT</c> is where the table goes, and the results of
/// each request kind go beside it with <c>.results.json</c> appended, so that two runs can be compared for identical answers.
/// <c>WPFSTUDIO_BENCH_REPS</c> sets the repetitions (default 12).</para>
/// <para>The requests and their order follow the editor: every keystroke synchronizes the buffer and asks for completion (and
/// signature help inside a call); after a pause it asks for diagnostics, then colouring and hints, then reference counts.</para>
/// </remarks>
public sealed class LanguageLatencyBenchmark
{
    private static bool Enabled => Environment.GetEnvironmentVariable("WPFSTUDIO_BENCH") == "1";

    /// <summary><c>WPFSTUDIO_BENCH_ONLY</c> limits a run to some blocks (typing, navigation, xaml, errors, payload), for instance to profile one.</summary>
    private static bool Runs(string block) => Environment.GetEnvironmentVariable("WPFSTUDIO_BENCH_ONLY") is not { Length: > 0 } only
        || only.Split(',', StringSplitOptions.TrimEntries).Contains(block, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public async Task MeasureWhatTheEditorAsksWhileTyping()
    {
        if (!Enabled) return;
        var solution = Environment.GetEnvironmentVariable("WPFSTUDIO_BENCH_SOLUTION") is { Length: > 0 } configured ? Path.GetFullPath(configured) : FindRepositorySolution();
        var output = Environment.GetEnvironmentVariable("WPFSTUDIO_BENCH_OUT") is { Length: > 0 } target ? Path.GetFullPath(target)
            : Path.Combine(Path.GetTempPath(), "WpfStudio-language-latency.md");
        int reps = int.TryParse(Environment.GetEnvironmentVariable("WPFSTUDIO_BENCH_REPS"), out var parsed) && parsed > 0 ? parsed : 12;
        var root = Path.GetDirectoryName(solution)!;
        // The worker inherits these: a Windows desktop project evaluates elsewhere only with this set, and the saved model stays out of the user's folder.
        if (!OperatingSystem.IsWindows()) Environment.SetEnvironmentVariable("EnableWindowsTargeting", "true");
        var cache = Path.Combine(Path.GetTempPath(), "WpfStudio-bench-cache-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("WPFSTUDIO_WORKSPACE_CACHE", cache);

        var bench = new Bench();
        await using var client = new WorkspaceClient(disposeTimeout: TimeSpan.FromSeconds(30));
        bench.Client = client;
        bench.Progress = output + ".progress.log";
        var load = Stopwatch.StartNew();
        var snapshot = await client.LoadAsync(new LoadWorkspaceRequest(solution));
        load.Stop();
        bench.Worker = Process.GetProcessById(client.WorkerProcessId!.Value);
        File.AppendAllText(output + ".progress.log", $"{DateTime.Now:HH:mm:ss} worker {bench.Worker.Id} loaded\n");
        bench.Notes.Add($"Solution: {Path.GetFileName(solution)}, {snapshot.Projects.Count} projects, loaded from MSBuild in {load.Elapsed.TotalSeconds:0.0} s (not part of this measurement).");
        bench.Notes.Add($"Repetitions: {reps}. Processors: {Environment.ProcessorCount}. SDK: {snapshot.SdkVersion}. Worker settles before each block.");
        await bench.SettleAsync();

        var editor = new OpenFile(client, Path.Combine(root, "src", "WpfStudio.App", "ViewModels", "EditorViewModel.cs"));
        var large = new OpenFile(client, Path.Combine(root, "tests", "WpfStudio.App.Tests", "ShellSmokeTests.cs"));
        var small = new OpenFile(client, Path.Combine(root, "src", "WpfStudio.Workspace", "DeclarationVisibility.cs"));
        foreach (var file in new[] { editor, large, small }) await file.OpenAsync();
        await bench.SettleAsync();

        // C#: a line typed in a method body, with completion after each dot and while a name is typed, and signature help in a call.
        if (Runs("typing"))
        {
            await TypeCSharpAsync(bench, editor, "view model", "if (countsChanged) _codeLensDue = true;", "\n        var probe = Math.Clamp(State.Content.Length, 0, 10);", reps);
            await TypeCSharpAsync(bench, large, "2,260-line file", "var dialogs = new TestDialogs();", "\n        var probe = Math.Clamp(dialogs.ToString().Length, 0, 10);", reps);
            await TypeCSharpAsync(bench, small, "small file", "var remover = new PrivateMemberRemover();", "\n        var probe = Math.Clamp(before.FullSpan.Length, 0, 10);", reps);
        }

        // Navigation and actions at a fixed place, as the user moves around without typing.
        if (Runs("navigation"))
        {
            await PositionRequestsAsync(bench, editor, reps);
            await bench.SettleAsync();
            await SearchAsync(bench, reps);
            await bench.SettleAsync();
        }

        // XAML: a binding path and a resource key typed in the main window, and a setter value in the theme dictionary.
        if (Runs("xaml"))
        {
            var window = new OpenFile(client, Path.Combine(root, "src", "WpfStudio.App", "MainWindow.xaml"));
            var theme = new OpenFile(client, Path.Combine(root, "src", "WpfStudio.App", "Resources", "StudioTheme.xaml"));
            await window.OpenAsync();
            await theme.OpenAsync();
            await bench.SettleAsync();
            await TypeXamlAsync(bench, window, "MainWindow.xaml binding path", "{Binding Documents}", "{Binding ".Length, "Documents", reps);
            await TypeXamlAsync(bench, window, "MainWindow.xaml resource key", "{StaticResource BooleanToVisibility}", "{StaticResource ".Length, "BooleanToVisibility", reps);
            await TypeXamlAsync(bench, theme, "theme dictionary setter value", "<Setter Property=\"Background\" Value=\"Transparent\"/>", "<Setter Property=\"Background\" Value=\"".Length, "Transparent", reps);
            await XamlPositionRequestsAsync(bench, window, reps);
            await bench.SettleAsync();
            for (int rep = 0; rep < Math.Max(2, reps / 4); rep++)
                await bench.TimeAsync("Check XAML across projects (whole solution)", () => client.AnalyzeXamlProjectAsync(new XamlProjectAnalysisRequest(rep + 1,
                    [new XamlDocumentOverlay(window.Path, window.Text, window.Version), new XamlDocumentOverlay(theme.Path, theme.Text, theme.Version)])),
                    result => $"{result.Files.Count} files, {result.Files.Sum(file => file.Diagnostics.Count)} diagnostics, truncated {result.Truncated}");
            await bench.SettleAsync();
        }

        // Errors in files that are not open, after a declaration is added to and removed from a type nearly every project uses.
        if (Runs("errors")) await ProjectErrorsAsync(bench, new OpenFile(client, Path.Combine(root, "src", "WpfStudio.Contracts", "WorkspaceContracts.cs")), Math.Max(2, reps / 6));

        // The size of semantic colouring for a 5,000-line file, and the time to serialize it as the connection does.
        if (Runs("payload")) await LargePayloadAsync(bench, small, reps);

        await bench.WriteAsync(output);
        try
        {
            Directory.Delete(cache, recursive: true);
        }
        catch (IOException) { }
    }

    private static async Task TypeCSharpAsync(Bench bench, OpenFile file, string label, string anchor, string text, int reps)
    {
        var original = file.Text;
        int anchorAt = original.IndexOf(anchor, StringComparison.Ordinal);
        Assert.True(anchorAt >= 0, $"'{anchor}' is not in {file.Path}.");
        int insertAt = anchorAt + anchor.Length;
        for (int rep = 0; rep < reps; rep++)
        {
            await bench.SettleAsync();
            for (int length = 1; length <= text.Length; length++)
            {
                char last = text[length - 1];
                await file.SetAsync(original.Insert(insertAt, text[..length]), bench, $"Keystroke: synchronize buffer ({label})");
                int caret = insertAt + length;
                if (last == '.')
                {
                    var list = await bench.TimeAsync($"Completion after a dot ({label})", () => file.Client.GetCompletionsAsync(new(file.Path, caret, file.Version)),
                        result => string.Join(",", result.Items.Take(40).Select(item => item.DisplayText)), payload: true);
                    if (list.Items.FirstOrDefault() is { } first)
                        await bench.TimeAsync($"Completion resolve ({label})", () => file.Client.GetCompletionDetailsAsync(new(file.Path, file.Version, first.Id)), Canon);
                }
                else if (char.IsLetter(last) && length >= 2 && char.IsLetter(text[length - 2]) && (length < 3 || !char.IsLetter(text[length - 3])))
                    // The popup opens on the second letter of a name and then filters what it has.
                    await bench.TimeAsync($"Completion while typing a name ({label})", () => file.Client.GetCompletionsAsync(new(file.Path, caret, file.Version)),
                        result => string.Join(",", result.Items.Take(40).Select(item => item.DisplayText)));
                else if (last is '(' or ',')
                    await bench.TimeAsync($"Signature help ({label})", () => file.Client.GetSignatureHelpAsync(new(file.Path, caret, file.Version)), Canon);
            }
            await PauseAsync(bench, file, label);
            // Back to the original text, which the editor analyzes again after its own pause.
            await file.SetAsync(original, bench, null);
            await file.Client.UpdateDocumentAsync(new(file.Path, file.Text, file.Version));
        }
    }

    /// <summary>What the editor asks after a pause in typing: diagnostics, then colouring and hints, then reference counts.</summary>
    private static async Task PauseAsync(Bench bench, OpenFile file, string label)
    {
        await bench.TimeAsync($"Diagnostics after an edit ({label})", () => file.Client.UpdateDocumentAsync(new(file.Path, file.Text, file.Version)),
            result => string.Join("|", result.Diagnostics.Select(d => $"{d.Id}@{d.Line}:{d.Column}")));
        await bench.TimeAsync($"Semantic colouring and inline hints ({label})", () => file.Client.GetEditorDecorationsAsync(new(file.Path, file.Version)),
            result => $"{result.Spans.Count} spans, {result.Hints.Count} hints, {string.Join(",", result.Spans.Take(50).Select(span => $"{span.Start}:{span.Kind}"))}", payload: true);
        // The compilation of the whole project the diagnostics start runs on its own once typing pauses.
        await bench.SettleAsync($"Background work after a pause ({label})");
        await bench.TimeAsync($"CodeLens counts after an edit ({label})", () => file.Client.GetCodeLensAsync(new(file.Path, file.Version)),
            result => $"{result.Entries.Count} entries, counted {result.Counted}, " + string.Join(",", result.Entries.Select(entry => $"{entry.Name}={entry.References}/{entry.XamlReferences}")));
    }

    private static async Task PositionRequestsAsync(Bench bench, OpenFile file, int reps)
    {
        var text = file.Text;
        int Find(string value, int offset = 0)
        {
            int at = text.IndexOf(value, StringComparison.Ordinal);
            Assert.True(at >= 0, value);
            return at + offset;
        }
        int content = Find("State.Content", "State.".Length + 2);
        int analyze = Find("private Task StartAnalysisAsync", "private Task ".Length + 3);
        int dispose = Find("_disposed", 3);
        for (int rep = 0; rep < reps; rep++)
        {
            await bench.TimeAsync("Quick info on a member", () => file.Client.GetQuickInfoAsync(new(file.Path, content, file.Version)), Canon);
            await bench.TimeAsync("Go to definition", () => file.Client.FindDefinitionAsync(new(file.Path, content, file.Version)), Canon);
            await bench.TimeAsync("Find references (a private method)", () => file.Client.FindSymbolReferencesAsync(new(file.Path, analyze, file.Version)), Canon);
            await bench.TimeAsync("Find references (a widely used property)", () => file.Client.FindSymbolReferencesAsync(new(file.Path, content, file.Version)),
                result => $"{result.Locations.Count} locations, {result.Warnings.Count} warnings");
            await bench.TimeAsync("Find implementations", () => file.Client.FindImplementationsAsync(new(file.Path, dispose, file.Version)), Canon);
            await bench.TimeAsync("Code actions at the caret", () => file.Client.GetCodeActionsAsync(new(file.Path, content, 0, file.Version)),
                result => string.Join("|", result.Actions.Select(action => action.Title)));
            await bench.TimeAsync("Format document", () => file.Client.FormatDocumentAsync(new(file.Path, file.Version)), Canon);
            await bench.TimeAsync("Outline (folding and member list)", () => file.Client.GetOutlineAsync(new(file.Path, file.Text)), Canon, payload: true);
            await bench.TimeAsync("Extend selection", () => file.Client.GetSelectionRangesAsync(new(file.Path, file.Text, content, 0)), Canon);
        }
    }

    private static async Task SearchAsync(Bench bench, int reps)
    {
        for (int rep = 0; rep < reps; rep++)
            foreach (var query in new[] { "Editor", "WorkspaceEngine.Load", "xyzzy" })
                await bench.TimeAsync($"Go to symbol: \"{query}\"", () => ClientOf(bench).SearchSymbolsAsync(new(query)),
                    result => string.Join("|", result.Select(item => $"{item.Container}.{item.Name}")));
    }

    private static WorkspaceClient ClientOf(Bench bench) => bench.Client!;

    private static async Task TypeXamlAsync(Bench bench, OpenFile file, string label, string anchor, int valueOffset, string value, int reps)
    {
        var original = file.Text;
        int anchorAt = original.IndexOf(anchor, StringComparison.Ordinal);
        Assert.True(anchorAt >= 0, $"'{anchor}' is not in {file.Path}.");
        int start = anchorAt + valueOffset;
        var without = original.Remove(start, value.Length);
        for (int rep = 0; rep < reps; rep++)
        {
            await bench.SettleAsync();
            for (int length = 1; length <= value.Length; length++)
            {
                var text = without.Insert(start, value[..length]);
                // The XAML editor asks with the text itself; its buffer is synchronized after the pause.
                file.Text = text;
                file.Version++;
                await bench.TimeAsync($"XAML completion ({label})", () => file.Client.GetXamlCompletionsAsync(new(file.Path, text, start + length, file.Version)),
                    result => string.Join(",", (result.Completion?.Items ?? []).Take(40).Select(item => item.DisplayText)), payload: true);
            }
            await bench.TimeAsync($"XAML buffer synchronized after a pause ({label})", () => file.Client.UpdateDocumentAsync(new(file.Path, file.Text, file.Version, Analyze: false)), Canon);
            await bench.TimeAsync($"XAML diagnostics after an edit ({label})", () => file.Client.AnalyzeXamlAsync(new(file.Path, file.Text, file.Version)),
                result => string.Join("|", result.Diagnostics.Select(d => $"{d.Id}@{d.Line}:{d.Column}")));
        }
    }

    private static async Task XamlPositionRequestsAsync(Bench bench, OpenFile file, int reps)
    {
        var text = file.Text;
        int binding = text.IndexOf("{Binding Documents}", StringComparison.Ordinal) + "{Binding ".Length + 3;
        int resource = text.IndexOf("{StaticResource BooleanToVisibility}", StringComparison.Ordinal) + "{StaticResource ".Length + 3;
        for (int rep = 0; rep < reps; rep++)
        {
            await bench.TimeAsync("XAML hover on a binding path", () => file.Client.GetXamlHoverAsync(new(file.Path, text, binding, file.Version)), Canon);
            await bench.TimeAsync("XAML go to definition of a resource key", () => file.Client.GetXamlDefinitionAsync(new(file.Path, text, resource, file.Version)), Canon);
            await bench.TimeAsync("XAML go to definition of a binding path", () => file.Client.GetXamlDefinitionAsync(new(file.Path, text, binding, file.Version)), Canon);
            await bench.TimeAsync("XAML code actions at the caret", () => file.Client.GetXamlCodeActionsAsync(new(file.Path, text, binding, file.Version)),
                result => string.Join("|", result.Select(action => action.Title)));
            await bench.TimeAsync("XAML format document", () => file.Client.FormatXamlAsync(new(file.Path, text, file.Version)),
                result => string.Join("|", result.Documents.Select(document => document.Edits.Count)));
        }
    }

    private static async Task ProjectErrorsAsync(Bench bench, OpenFile file, int reps)
    {
        await file.OpenAsync();
        await bench.SettleAsync();
        var original = file.Text;
        for (int rep = 0; rep < reps; rep++)
        {
            foreach (var (text, what) in new[] { (original + "\npublic sealed record BenchmarkProbe(int Value);\n", "a type added"), (original, "the type removed") })
            {
                await file.SetAsync(text, bench, null);
                var clock = Stopwatch.StartNew();
                var cpu = bench.WorkerCpu();
                await bench.TimeAsync($"Diagnostics after a declaration changed in Contracts ({what})", () => file.Client.UpdateDocumentAsync(new(file.Path, file.Text, file.Version)),
                    result => string.Join("|", result.Diagnostics.Select(d => $"{d.Id}@{d.Line}:{d.Column}")));
                ProjectErrorsResult errors;
                // Until every project that depends on Contracts has been compiled again.
                while (true)
                {
                    errors = await file.Client.GetProjectErrorsAsync();
                    if (errors.PendingProjects == 0 && clock.Elapsed > TimeSpan.FromSeconds(2)) break;
                    if (clock.Elapsed > TimeSpan.FromMinutes(10))
                    {
                        bench.Notes.Add("Project errors did not finish within ten minutes.");
                        break;
                    }
                    await Task.Delay(100);
                }
                bench.Record("Errors in files that are not open, all dependents checked", clock.Elapsed.TotalMilliseconds, (bench.WorkerCpu() - cpu).TotalMilliseconds,
                    $"{errors.Total} errors");
                await bench.SettleAsync();
            }
        }
    }

    private static async Task LargePayloadAsync(Bench bench, OpenFile file, int reps)
    {
        var original = file.Text;
        // A file-scoped namespace allows no other, so the class goes in it.
        var builder = new StringBuilder(original);
        builder.Append("\ninternal static class GeneratedBenchmarkSource\n{\n");
        // Five lines a method, a thousand methods: names, calls, literals and var, as code that colouring and hints both have work in.
        for (int index = 0; index < 1000; index++)
            builder.Append(CultureInfo.InvariantCulture, $"    public static int Method{index}(string text, int count)\n    {{\n        var length = Math.Clamp(text.Length + count, 0, {index});\n        return string.Concat(text, \"{index}\").Length + length;\n    }}\n");
        builder.Append("}\n");
        await file.SetAsync(builder.ToString(), bench, null);
        await file.Client.UpdateDocumentAsync(new(file.Path, file.Text, file.Version));
        await bench.SettleAsync();
        for (int rep = 0; rep < reps; rep++)
        {
            var result = await bench.TimeAsync("Semantic colouring and inline hints (5,000-line file)", () => file.Client.GetEditorDecorationsAsync(new(file.Path, file.Version)),
                result => $"{result.Spans.Count} spans, {result.Hints.Count} hints", payload: true);
            var clock = Stopwatch.StartNew();
            var json = JsonConvert.SerializeObject(result);
            JsonConvert.DeserializeObject<EditorDecorationsResult>(json);
            bench.Record("Serialize and read back that reply (in the IDE process)", clock.Elapsed.TotalMilliseconds, 0, $"{json.Length / 1024.0:0} KB");
        }
        await file.SetAsync(original, bench, null);
        await file.Client.UpdateDocumentAsync(new(file.Path, file.Text, file.Version));
    }

    private static string Canon(object? value)
    {
        if (value is null) return "null";
        var token = JToken.FromObject(value);
        // Identifiers of entries are new for every request; what they identify is compared instead.
        foreach (var property in token.SelectTokens("$..Id").Select(item => item.Parent).OfType<JProperty>().ToArray()) property.Remove();
        foreach (var property in token.SelectTokens("$..ExpectedTextHash").Select(item => item.Parent).OfType<JProperty>().ToArray()) property.Remove();
        foreach (var property in token.SelectTokens("$..Version").Select(item => item.Parent).OfType<JProperty>().ToArray()) property.Remove();
        return token.ToString(Formatting.None);
    }

    private static string FindRepositorySolution()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "WpfStudio.sln"))) return Path.Combine(directory.FullName, "WpfStudio.sln");
        throw new InvalidOperationException("Set WPFSTUDIO_BENCH_SOLUTION to the solution to measure.");
    }

    /// <summary>A file as the editor holds it: its text and the version the worker last saw.</summary>
    private sealed class OpenFile(WorkspaceClient client, string path)
    {
        public WorkspaceClient Client => client;
        public string Path { get; } = path;
        public string Text { get; set; } = File.ReadAllText(path);
        public long Version { get; set; }

        public async Task OpenAsync()
        {
            Version++;
            Assert.True((await client.UpdateDocumentAsync(new(Path, Text, Version, Analyze: false))).Accepted, $"{Path} was not accepted.");
        }

        public async Task SetAsync(string text, Bench bench, string? kind)
        {
            Text = text;
            Version++;
            if (kind is null) await client.UpdateDocumentAsync(new(Path, Text, Version, Analyze: false));
            else await bench.TimeAsync(kind, () => client.UpdateDocumentAsync(new(Path, Text, Version, Analyze: false)), result => result.Accepted.ToString());
        }
    }

    private sealed class Bench
    {
        private readonly Dictionary<string, Series> _series = [];
        private readonly List<string> _order = [];
        public Process? Worker { get; set; }
        public WorkspaceClient? Client { get; set; }
        public List<string> Notes { get; } = [];

        public TimeSpan WorkerCpu()
        {
            Worker!.Refresh();
            return Worker.TotalProcessorTime;
        }

        public async Task<T> TimeAsync<T>(string kind, Func<Task<T>> call, Func<T, string> describe, bool payload = false)
        {
            var cpu = WorkerCpu();
            var clock = Stopwatch.StartNew();
            var result = await call();
            clock.Stop();
            Record(kind, clock.Elapsed.TotalMilliseconds, (WorkerCpu() - cpu).TotalMilliseconds, describe(result),
                payload ? Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(result)) : null);
            return result;
        }

        /// <summary>Where each new kind of request is announced as it starts, to follow a run that takes minutes.</summary>
        public string? Progress { get; set; }

        public void Record(string kind, double milliseconds, double cpu, string result, int? bytes = null)
        {
            if (!_series.TryGetValue(kind, out var series))
            {
                _series[kind] = series = new();
                _order.Add(kind);
                if (Progress is not null) File.AppendAllText(Progress, $"{DateTime.Now:HH:mm:ss} {kind}: {milliseconds:0} ms\n");
            }
            series.Milliseconds.Add(milliseconds);
            series.Cpu.Add(cpu);
            series.Last = result;
            if (bytes is { } size) series.Bytes = size;
        }

        /// <summary>
        /// Waits until the worker has used less than a tenth of a processor for half a second, as after a real pause, so that one
        /// block's background compilation does not land in the next block's numbers. With a kind, records how long that took.
        /// </summary>
        public async Task SettleAsync(string? kind = null)
        {
            var clock = Stopwatch.StartNew();
            var start = WorkerCpu();
            var previous = start;
            int quiet = 0;
            // The compilation a pause starts waits half a second before it begins.
            await Task.Delay(700);
            while (clock.Elapsed < TimeSpan.FromMinutes(3))
            {
                await Task.Delay(250);
                var now = WorkerCpu();
                if ((now - previous).TotalMilliseconds < 25)
                {
                    if (++quiet >= 2) break;
                }
                else quiet = 0;
                previous = now;
            }
            if (kind is not null) Record(kind, clock.Elapsed.TotalMilliseconds - 500, (previous - start).TotalMilliseconds, "");
        }

        public async Task WriteAsync(string path)
        {
            var table = new StringBuilder();
            table.AppendLine("| Request | n | cold ms | p50 ms | p95 ms | min–max ms | worker CPU p50 ms | reply KB |");
            table.AppendLine("|---|---:|---:|---:|---:|---|---:|---:|");
            foreach (var kind in _order)
            {
                var series = _series[kind];
                var warm = series.Milliseconds.Count > 1 ? series.Milliseconds.Skip(1).ToArray() : series.Milliseconds.ToArray();
                var cpu = series.Cpu.Count > 1 ? series.Cpu.Skip(1).ToArray() : series.Cpu.ToArray();
                table.AppendLine(CultureInfo.InvariantCulture,
                    $"| {kind} | {warm.Length} | {series.Milliseconds[0]:0} | {Percentile(warm, 0.5):0.0} | {Percentile(warm, 0.95):0.0} | {warm.Min():0.0}–{warm.Max():0.0} | {Percentile(cpu, 0.5):0} | {(series.Bytes is { } bytes ? (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) : "")} |");
            }
            table.AppendLine();
            foreach (var note in Notes) table.AppendLine("- " + note);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, table.ToString());
            await File.WriteAllTextAsync(path + ".results.json", JsonConvert.SerializeObject(_order.ToDictionary(kind => kind, kind => _series[kind].Last), Formatting.Indented));
        }

        private static double Percentile(double[] values, double fraction)
        {
            var sorted = values.Order().ToArray();
            if (sorted.Length == 0) return 0;
            var index = fraction * (sorted.Length - 1);
            int lower = (int)Math.Floor(index), upper = (int)Math.Ceiling(index);
            return sorted[lower] + (sorted[upper] - sorted[lower]) * (index - lower);
        }

        private sealed class Series
        {
            public List<double> Milliseconds { get; } = [];
            public List<double> Cpu { get; } = [];
            public string Last { get; set; } = "";
            public int? Bytes { get; set; }
        }
    }
}
