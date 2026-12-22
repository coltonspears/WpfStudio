using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using WpfStudio.Core.Search;
using WpfStudio.Workspace;

namespace WpfStudio.PerfPass;

/// <summary>
/// Drives a <see cref="WorkspaceEngine"/> in this process through the requests the editor sends, on the synthetic solution.
/// In process, not through the worker's pipe, so that allocations can be counted; the language latency benchmark in the
/// Workspace tests measures the same requests through the pipe.
/// </summary>
internal sealed class PerfPassEngine(PerfPassRecorder recorder, string solution, int reps, Func<string, bool> runs)
{
    private readonly string _root = Path.GetDirectoryName(solution)!;
    private readonly Dictionary<string, (string Text, long Version)> _open = new(StringComparer.Ordinal);

    public static async Task RegisterAsync(string solution) => await ToolchainResolver.RegisterAsync(solution, CancellationToken.None).ConfigureAwait(false);

    /// <summary>Not inlined: MSBuild's assemblies must not be loaded before the SDK is registered.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public async Task RunAsync()
    {
        var process = Process.GetCurrentProcess();
        using var engine = new WorkspaceEngine();
        var load = Stopwatch.StartNew();
        long allocated = GC.GetTotalAllocatedBytes();
        var snapshot = await engine.LoadAsync(new LoadWorkspaceRequest(solution), CancellationToken.None).ConfigureAwait(false);
        recorder.Add("Load: solution until the project model is published", load.Elapsed.TotalMilliseconds, GC.GetTotalAllocatedBytes() - allocated);
        recorder.Notes.Add($"Projects {snapshot.Projects.Count}, files {snapshot.Projects.Sum(p => p.Files.Count)}, issues {snapshot.Issues.Count}: "
            + string.Join(" | ", snapshot.Issues.Take(3).Select(i => i.Message)));

        var service = Path.Combine(_root, PerfPassSolution.Domain(3), "Services", PerfPassSolution.Service(3, 10) + ".cs");
        var large = Path.Combine(_root, "Shared.Core", "Large", "GeneratedCatalog.cs");
        var viewModel = Path.Combine(_root, PerfPassSolution.Ui(5), "ViewModels", "View03ViewModel.cs");
        await OpenAsync(engine, service);
        // The first document is usable when a request about it is answered.
        int caret = _open[service].Text.IndexOf("names.Add(item.Name);", StringComparison.Ordinal) + "names.Add(item.".Length;
        await recorder.TimeAsync("Load: first completion after the load (first document usable)", () => engine.GetCompletionsAsync(new(service, caret, _open[service].Version), CancellationToken.None),
            result => $"{result.Items.Count} items");
        var everything = Stopwatch.StartNew();
        allocated = GC.GetTotalAllocatedBytes();
        // Everything is loaded when every project's errors have been checked once, which compiles each project.
        ProjectErrorsResult errors;
        do
        {
            errors = await engine.GetProjectErrorsAsync(CancellationToken.None).ConfigureAwait(false);
            if (errors.PendingProjects > 0) await Task.Delay(100).ConfigureAwait(false);
        }
        while (errors.PendingProjects > 0 && everything.Elapsed < TimeSpan.FromMinutes(10));
        recorder.Add("Load: until every project is compiled and checked", load.Elapsed.TotalMilliseconds, GC.GetTotalAllocatedBytes() - allocated);
        recorder.Result("Load: until every project is compiled and checked", $"{errors.Total} errors, pending {errors.PendingProjects}");
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        process.Refresh();
        recorder.Notes.Add(string.Format(CultureInfo.InvariantCulture, "Memory after load: managed heap {0:0} MB, working set {1:0} MB",
            GC.GetTotalMemory(false) / 1048576.0, process.WorkingSet64 / 1048576.0));
        await SettleAsync();
        // Time to attach a profiler (dotnet-trace collect -p) to the measured part only: a profiler started with the process
        // also suspends the SDK commands the load starts.
        if (int.TryParse(Environment.GetEnvironmentVariable("PERFPASS_PAUSE_SECONDS"), CultureInfo.InvariantCulture, out var pause))
        {
            Console.WriteLine($"Loaded; process {Environment.ProcessId} waits {pause} s.");
            await Task.Delay(TimeSpan.FromSeconds(pause)).ConfigureAwait(false);
        }

        if (runs("csharp")) await CSharpAsync(engine, service, large, viewModel);
        if (runs("symbols")) await SymbolsAsync(engine);
        if (runs("refs")) await ReferencesAsync(engine, service);
        if (runs("find")) await FindInFilesAsync();
        if (runs("xaml")) await XamlAsync(engine);
        if (runs("typing")) await TypingAsync(engine, large);
    }

    /// <summary>Typing a line into a method body of the 8,000-line file, one update per character, as the editor sends them.</summary>
    private async Task TypingAsync(WorkspaceEngine engine, string large)
    {
        if (!_open.ContainsKey(large)) await OpenAsync(engine, large);
        await SettleAsync();
        var original = _open[large].Text;
        const string marker = "Entry 500.";
        int anchor = original.IndexOf("var name = item.Name.Trim();", original.IndexOf(marker, StringComparison.Ordinal), StringComparison.Ordinal) + "var name = item.Name.Trim();".Length;
        const string typed = "\n        var probe = string.Join(\",\", name, \"/* text */\"); // note";
        for (int rep = 0; rep < reps; rep++)
        {
            for (int length = 1; length <= typed.Length; length++)
            {
                var text = original.Insert(anchor, typed[..length]);
                await recorder.TimeAsync("C#: typing in a method of the 8,000-line file, per keystroke", () => SetAsync(engine, large, text, analyze: false),
                    result => result.Accepted + " " + result.DeclarationsChanged);
            }
            await SetAsync(engine, large, original, analyze: false);
            await SettleAsync();
        }
    }

    private async Task OpenAsync(WorkspaceEngine engine, string path)
    {
        var text = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        _open[path] = (text, 1);
        var result = await engine.UpdateDocumentAsync(new(path, text, 1, Analyze: false), CancellationToken.None).ConfigureAwait(false);
        if (!result.Accepted) throw new InvalidOperationException($"{path} was not accepted.");
    }

    private async Task<DocumentUpdateResult> SetAsync(WorkspaceEngine engine, string path, string text, bool analyze)
    {
        var (_, version) = _open[path];
        _open[path] = (text, version + 1);
        return await engine.UpdateDocumentAsync(new(path, text, version + 1, analyze), CancellationToken.None).ConfigureAwait(false);
    }

    private async Task CSharpAsync(WorkspaceEngine engine, string service, string large, string viewModel)
    {
        var open = Stopwatch.StartNew();
        await OpenAsync(engine, viewModel);
        recorder.Add("Open a document (buffer synchronized)", open.Elapsed.TotalMilliseconds, 0);
        await OpenAsync(engine, large);
        await SettleAsync();
        var original = _open[service].Text;
        int anchor = original.IndexOf("names.Add(item.Name);", StringComparison.Ordinal) + "names.Add(item.Name);".Length;
        const string typed = "\n            var probe = string.Join(\",\", item.Name.Trim());";
        for (int rep = 0; rep < reps; rep++)
        {
            for (int length = 1; length <= typed.Length; length++)
            {
                var text = original.Insert(anchor, typed[..length]);
                await recorder.TimeAsync("C#: keystroke, buffer synchronized", () => SetAsync(engine, service, text, analyze: false));
                char last = typed[length - 1];
                int caret = anchor + length;
                if (last == '.')
                    await recorder.TimeAsync("C#: completion after a dot", () => engine.GetCompletionsAsync(new(service, caret, _open[service].Version), CancellationToken.None),
                        result => string.Join(",", result.Items.Take(20).Select(item => item.DisplayText)));
                else if (last is '(' or ',')
                    await recorder.TimeAsync("C#: signature help", () => engine.GetSignatureHelpAsync(new(service, caret, _open[service].Version), CancellationToken.None),
                        result => $"{result.Signatures.Count} signatures");
            }
            var final = _open[service];
            await recorder.TimeAsync("C#: diagnostics after an edit", () => engine.UpdateDocumentAsync(new(service, final.Text, final.Version), CancellationToken.None),
                result => $"{result.Diagnostics.Count} diagnostics, " + SortedDigest(result.Diagnostics.Select(d => $"{d.Id}@{d.Line}:{d.Column}")));
            await SetAsync(engine, service, original, analyze: false);
            await SettleAsync();
        }

        int name = _open[service].Text.IndexOf("item.Name", StringComparison.Ordinal) + "item.".Length + 1;
        var largeText = _open[large].Text;
        int largeName = largeText.IndexOf("item.Name.Trim()", StringComparison.Ordinal) + "item.".Length + 1;
        for (int rep = 0; rep < reps; rep++)
        {
            await recorder.TimeAsync("C#: Quick Info", () => engine.GetQuickInfoAsync(new(service, name, _open[service].Version), CancellationToken.None), r => r is null ? "none" : string.Join(" ", r.Sections.Select(s => s.ToString())));
            await recorder.TimeAsync("C#: keystroke in a 8,000-line file, buffer synchronized", async () =>
            {
                var result = await SetAsync(engine, large, largeText.Insert(largeName, " "), analyze: false).ConfigureAwait(false);
                await SetAsync(engine, large, largeText, analyze: false).ConfigureAwait(false);
                return result;
            });
            await recorder.TimeAsync("C#: semantic colours and hints, 8,000-line file", () => engine.GetEditorDecorationsAsync(new(large, _open[large].Version), CancellationToken.None),
                r => $"{r.Spans.Count} spans, {r.Hints.Count} hints, " + Digest(r.Spans.Select(x => $"{x.Start}:{x.Length}:{x.Kind}").Concat(r.Hints.Select(h => $"{h.Position}:{h.Text}"))));
            await recorder.TimeAsync("C#: CodeLens, 8,000-line file", () => engine.GetCodeLensAsync(new(large, _open[large].Version), CancellationToken.None),
                r => $"{r.Entries.Count} entries, counted {r.Counted}");
            await recorder.TimeAsync("C#: outline of the 8,000-line file", () => engine.GetOutlineAsync(new(large, largeText), CancellationToken.None), r => $"{r.Count} entries");
        }
        await SettleAsync();
    }

    private async Task SymbolsAsync(WorkspaceEngine engine)
    {
        // Go to symbol as typed, one request per keystroke.
        foreach (var word in new[] { "Model042", "Domain03Service010", "Describe999", "Summary", "zzzq" })
            for (int rep = 0; rep < reps; rep++)
                for (int length = 1; length <= word.Length; length++)
                {
                    var query = word[..length];
                    await recorder.TimeAsync($"Go to symbol per keystroke (\"{word}\", {word.Length} requests)", () => engine.SearchSymbolsAsync(new(query), CancellationToken.None),
                        result => $"{result.Count} results, " + Digest(result.Select(item => $"{item.Container}.{item.Name}@{item.Location.Path}:{item.Location.Start}:{item.Location.LineText}")));
                }
        await SettleAsync();
    }

    private async Task ReferencesAsync(WorkspaceEngine engine, string service)
    {
        int name = _open[service].Text.IndexOf("item.Name", StringComparison.Ordinal) + "item.".Length + 1;
        int field = _open[service].Text.IndexOf("_repository =", StringComparison.Ordinal) + 2;
        int local = _open[service].Text.IndexOf("var names =", StringComparison.Ordinal) + "var ".Length + 1;
        // What each of them does first: compare every closed C# file with the disk.
        for (int rep = 0; rep <= reps; rep++)
            await recorder.TimeAsync("Verify every closed C# file against the disk", () => engine.RefreshAllDiskDocumentsAsync(CancellationToken.None),
                r => $"accepted {r.Accepted}, changed {r.Changed}, {r.RefreshedFiles} files");
        for (int rep = 0; rep < Math.Max(3, reps / 2); rep++)
        {
            await recorder.TimeAsync("Find references: EntityBase.Name", () => engine.FindSymbolReferencesAsync(new(service, name, _open[service].Version), CancellationToken.None),
                result => $"{result.Locations.Count} locations, {result.Warnings.Count} warnings, " + SortedDigest(result.Locations.Select(l => $"{l.Path}:{l.Start}:{l.Length}:{l.Line}:{l.Column}:{l.LineText}").Concat(result.Warnings)));
            // With more than 512 XAML files the worker refuses a rename that XAML may use; the refusal is what the user meets.
            await recorder.TimeAsync("Rename preview: EntityBase.Name", () => RenameAsync(engine, service, name, "DisplayName"), result => result);
            await recorder.TimeAsync("Rename preview: a private field", () => RenameAsync(engine, service, field, "_items"), result => result);
            await recorder.TimeAsync("Rename preview: a local variable", () => RenameAsync(engine, service, local, "found"), result => result);
        }
        await SettleAsync();
    }

    private async Task FindInFilesAsync()
    {
        // Find in workspace: the same search the Find pane runs over every file of the solution.
        var files = Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)).ToList();
        foreach (var (label, pattern, literal) in new[] { ("Name", new Regex("Name", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "Name"),
                     ("\\bTotal\\(\\)", new Regex(@"\bTotal\(\)", RegexOptions.CultureInvariant), "Total()") })
            for (int rep = 0; rep < reps; rep++)
                await recorder.TimeAsync($"Find in workspace: {label} ({files.Count} files)", () => TextSearch.SearchAsync(files, new Dictionary<string, string>(), pattern, 20_000, _ => { },
                    CancellationToken.None, literal, matchCase: false), summary => $"{summary.Matches} matches in {summary.Lines} lines, limit {summary.LimitReached}");
    }

    private async Task<string> RenameAsync(WorkspaceEngine engine, string path, int position, string newName)
    {
        try
        {
            var result = await engine.RenameAsync(new(path, position, _open[path].Version, newName), CancellationToken.None).ConfigureAwait(false);
            return $"{result.Documents.Count} files, " + SortedDigest(result.Documents.SelectMany(d => d.Edits.Select(e => $"{d.Path}:{e.Start}:{e.Length}:{e.NewText}")).Concat(result.Warnings));
        }
        catch (InvalidOperationException exception)
        {
            return "refused: " + exception.Message[..Math.Min(120, exception.Message.Length)];
        }
    }

    private async Task XamlAsync(WorkspaceEngine engine)
    {
        var view = Path.Combine(_root, PerfPassSolution.Ui(2), "Views", "View04.xaml");
        var largeView = Path.Combine(_root, PerfPassSolution.Ui(0), "Views", "View00.xaml");
        var text = await File.ReadAllTextAsync(view).ConfigureAwait(false);
        var largeText = await File.ReadAllTextAsync(largeView).ConfigureAwait(false);
        await engine.UpdateDocumentAsync(new(view, text, 1, Analyze: false), CancellationToken.None).ConfigureAwait(false);
        await engine.UpdateDocumentAsync(new(largeView, largeText, 1, Analyze: false), CancellationToken.None).ConfigureAwait(false);
        await SettleAsync();

        // Whole-solution XAML check (the index build), then again after one file changed.
        for (int rep = 0; rep < Math.Max(3, reps / 2); rep++)
        {
            await recorder.TimeAsync("XAML: check every project's XAML", () => engine.AnalyzeXamlProjectAsync(new(rep * 2 + 1, [new(view, text, 1)]), CancellationToken.None),
                r => $"{r.Files.Count} files, {r.Files.Sum(f => f.Diagnostics.Count)} diagnostics, truncated {r.Truncated}, " + Digest(r.Files.Select(f => $"{f.Path}|{f.State}|{f.Status}|" + string.Join(",", f.Diagnostics.Select(d => $"{d.Id}@{d.Line}:{d.Column}:{d.Message}")))));
            var edited = text.Replace("Text=\"{Binding Title}\"", "Text=\"{Binding Name}\"", StringComparison.Ordinal);
            await recorder.TimeAsync("XAML: check every project's XAML after one file changed", () => engine.AnalyzeXamlProjectAsync(new(rep * 2 + 2, [new(view, edited, 2 + rep)]), CancellationToken.None),
                r => $"{r.Files.Count} files, {r.Files.Sum(f => f.Diagnostics.Count)} diagnostics, " + Digest(r.Files.Select(f => $"{f.Path}|{f.State}|{f.Status}|" + string.Join(",", f.Diagnostics.Select(d => $"{d.Id}@{d.Line}:{d.Column}:{d.Message}")))));
        }
        await SettleAsync();

        int binding = text.IndexOf("{Binding Selected.Description}", StringComparison.Ordinal) + "{Binding Selected.".Length;
        int resource = text.IndexOf("{StaticResource Ui02AccentBrush}", StringComparison.Ordinal) + "{StaticResource ".Length + 3;
        int largeBinding = largeText.LastIndexOf("{Binding Selected.Description}", StringComparison.Ordinal) + "{Binding Selected.".Length;
        for (int rep = 0; rep < reps; rep++)
        {
            var typed = text.Remove(binding, "Description".Length).Insert(binding, "Desc");
            await recorder.TimeAsync("XAML: completion in a binding path", () => engine.GetXamlCompletionsAsync(new(view, typed, binding + 4, 100 + rep), CancellationToken.None),
                r => string.Join(",", (r.Completion?.Items ?? []).Take(20).Select(i => i.DisplayText)));
            var largeTyped = largeText.Remove(largeBinding, "Description".Length).Insert(largeBinding, "Desc");
            await recorder.TimeAsync("XAML: completion in a binding path, 1,100-line view", () => engine.GetXamlCompletionsAsync(new(largeView, largeTyped, largeBinding + 4, 100 + rep), CancellationToken.None),
                r => string.Join(",", (r.Completion?.Items ?? []).Take(20).Select(i => i.DisplayText)));
            await recorder.TimeAsync("XAML: binding source (go to definition of a binding path)", () => engine.GetXamlDefinitionAsync(new(view, text, binding + 3, 1), CancellationToken.None),
                r => string.Join("|", r.Select(l => $"{Path.GetFileName(l.Path)}:{l.Line}")));
            await recorder.TimeAsync("XAML: hover on a binding path", () => engine.GetXamlHoverAsync(new(view, text, binding + 3, 1), CancellationToken.None), r => r?.ToString() ?? "none");
            await recorder.TimeAsync("XAML: go to definition of a resource key", () => engine.GetXamlDefinitionAsync(new(view, text, resource, 1), CancellationToken.None),
                r => string.Join("|", r.Select(l => $"{Path.GetFileName(l.Path)}:{l.Line}")));
            await recorder.TimeAsync("XAML: diagnostics after an edit", () => engine.AnalyzeXamlAsync(new(view, typed, 200 + rep), CancellationToken.None),
                r => string.Join("|", r.Diagnostics.Select(d => $"{d.Id}@{d.Line}:{d.Column}")));
            await recorder.TimeAsync("XAML: diagnostics after an edit, 1,100-line view", () => engine.AnalyzeXamlAsync(new(largeView, largeTyped, 200 + rep), CancellationToken.None),
                r => $"{r.Diagnostics.Count} diagnostics, " + Digest(r.Diagnostics.Select(d => $"{d.Id}@{d.Line}:{d.Column}:{d.Message}")));
        }
    }

    /// <summary>A short hash of every item, in order, so that two builds' answers can be compared exactly.</summary>
    private static string Digest(IEnumerable<string> items) =>
        "sha " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", items))))[..16];

    /// <summary>The same, for answers whose order Roslyn does not fix (references, diagnostics from analyzers).</summary>
    private static string SortedDigest(IEnumerable<string> items) => Digest(items.Order(StringComparer.Ordinal));

    /// <summary>Waits until this process has used less than a fifth of a processor for half a second, or 30 s have passed.</summary>
    private static async Task SettleAsync()
    {
        var process = Process.GetCurrentProcess();
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(30))
        {
            process.Refresh();
            var before = process.TotalProcessorTime;
            await Task.Delay(500).ConfigureAwait(false);
            process.Refresh();
            if ((process.TotalProcessorTime - before).TotalMilliseconds < 100) return;
        }
    }
}
