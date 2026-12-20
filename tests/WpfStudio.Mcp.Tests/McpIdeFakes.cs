using ModelContextProtocol;
using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>
/// An IDE with a small solution on disk and nothing behind it: every host the build, problems, tests, code, editor and
/// debugger tools talk to, answering with what a test put in and noting what it was asked.
/// </summary>
internal sealed class FakeIde : IStudioHost, IBuildHost, IProblemsHost, ITestsHost, ICodeHost, IEditorHost, IDebugHost, IDisposable
{
    public FakeIde()
    {
        Folder = Path.Combine(Path.GetTempPath(), "wpfstudio-mcp-ide-" + Guid.NewGuid().ToString("N"));
        ShopProject = Write("src/Shop/Shop.csproj", "<Project />");
        TestsProject = Write("tests/Shop.Tests/Shop.Tests.csproj", "<Project />");
        Cart = Write("src/Shop/Cart.cs", "namespace Shop;\npublic class Cart\n{\n    public int Total() => 0;\n}\n");
        View = Write("src/Shop/CartView.xaml", "<UserControl />");
        Notes = Write("notes.txt", "one\ntwo\nthree\nfour\nfive");
        Workspace = new("1.2.3", Path.Combine(Folder, "Shop.sln"), [new("Shop", ShopProject, "net10.0", null, true), new("Shop.Tests", TestsProject, "net10.0", null, false)], "traces");
        Tests = new([
            Test("Shop.Tests.CartTests", "Adds", StudioTestOutcome.Passed, 12),
            Test("Shop.Tests.CartTests", "Removes", StudioTestOutcome.Failed, 30, "Assert.Equal() Failure\nExpected: 1\nActual: 2", string.Join('\n', Enumerable.Range(1, 30).Select(i => $"   at Shop.Tests.CartTests.Frame{i}()"))),
            Test("Shop.Tests.OrderTests", "Adds", StudioTestOutcome.NotRun),
            Test("Shop.Tests.OrderTests+Nested", "Ships", StudioTestOutcome.Skipped),
        ], false, "1 failed · 1 passed · 1 skipped · 1 not run");
    }

    public string Folder { get; }
    public string ShopProject { get; }
    public string TestsProject { get; }
    public string Cart { get; }
    public string View { get; }
    public string Notes { get; }
    /// <summary>What the hosts were asked, in order.</summary>
    public List<string> Calls { get; } = [];

    public IMcpToolProvider[] Providers() =>
    [
        new StudioToolProvider(this), new BuildToolProvider(this, this), new ProblemsToolProvider(this, this), new TestsToolProvider(this),
        new CodeToolProvider(this, this), new EditorToolProvider(this, this), new DebugToolProvider(this, this),
    ];

    public string Write(string relative, string text)
    {
        string path = Path.GetFullPath(Path.Combine(Folder, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void Note(string call)
    {
        lock (Calls) Calls.Add(call);
    }

    public static WorkspaceDiagnostic Problem(string severity, string id, string message, string? path = null, int line = 0, int column = 0, string? projectPath = null) =>
        new(id, message, severity, path, line, column, 0, 0, projectPath, projectPath is null ? null : Path.GetFileNameWithoutExtension(projectPath));

    // ------------------------------------------------------------------ Workspace

    public StudioWorkspace Workspace { get; set; }
    public Task<StudioWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken) => Task.FromResult(Workspace);
    Task<IReadOnlyList<StudioSymbol>> IStudioHost.FindSymbolsAsync(string query, int limit, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StudioSymbol>>([]);
    public Task OpenFileAsync(string path, int? line, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task ShowTraceAsync(StudioTraceFocus focus, CancellationToken cancellationToken) => Task.CompletedTask;

    // ------------------------------------------------------------------ Build

    public BuildActivity Activity { get; set; } = new(false, null, "Debug", ["Debug", "Release"], null);

    public Func<BuildCall, IProgress<StudioProgress>, CancellationToken, Task<BuildReport>> Build { get; set; } = (call, _, _) =>
        Task.FromResult(new BuildReport(call.Action, call.ProjectPath ?? "Shop.sln", call.Configuration ?? "Debug", true, false, 0, TimeSpan.FromSeconds(1.234), DateTimeOffset.Now, []));

    /// <summary>The documents the fake editor holds unsaved; build, test and debug starts refuse over them unless saving is allowed.</summary>
    public List<string> Unsaved { get; } = [];

    Task<BuildReport> IBuildHost.RunAsync(BuildCall call, IProgress<StudioProgress> progress, CancellationToken cancellationToken)
    {
        Note($"build {call.Action} {call.ProjectPath} {call.Configuration}");
        DocumentSaving.Require(call.SaveDocuments, "build_run", Unsaved);
        return Build(call, progress, cancellationToken);
    }

    Task<bool> IBuildHost.CancelAsync(CancellationToken cancellationToken)
    {
        Note("build cancel");
        return Task.FromResult(Activity.Running);
    }

    Task<BuildActivity> IBuildHost.GetActivityAsync(CancellationToken cancellationToken) => Task.FromResult(Activity);

    // ------------------------------------------------------------------ Problems

    public StudioProblems Problems { get; set; } = new([], true, null, null);
    public StudioFileDiagnostics FileDiagnostics { get; set; } = new([], false, false, null);

    Task<StudioProblems> IProblemsHost.GetProblemsAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        Note($"problems wait {wait.TotalMilliseconds:0}");
        return Task.FromResult(Problems);
    }

    Task<StudioFileDiagnostics> IProblemsHost.AnalyzeFileAsync(string path, CancellationToken cancellationToken)
    {
        Note("analyze " + path);
        return Task.FromResult(FileDiagnostics);
    }

    // ------------------------------------------------------------------ Tests

    public StudioTestCatalog Tests { get; set; }
    public Func<IReadOnlyList<StudioTestChoice>, bool, IProgress<StudioProgress>, CancellationToken, Task<StudioTestRun>>? Run { get; set; }

    public StudioTest Test(string className, string method, StudioTestOutcome outcome, double ms = 0, string message = "", string stack = "", string output = "") =>
        new(TestsProject, className, method, Path.Combine(Folder, "tests", "Shop.Tests", className.Split('.', '+')[^1] + ".cs"), 10, outcome,
            outcome is StudioTestOutcome.NotRun or StudioTestOutcome.Running ? [] : [new("", outcome, TimeSpan.FromMilliseconds(ms), message, stack, output)]);

    Task<StudioTestCatalog> ITestsHost.GetTestsAsync(CancellationToken cancellationToken) => Task.FromResult(Tests);

    Task<StudioTestRun> ITestsHost.RunAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken cancellationToken)
    {
        DocumentSaving.Require(saveDocuments, "tests_run", Unsaved);
        Note("tests run " + string.Join(" | ", choices.Select(c => $"{(c.ProjectPath is null ? "*" : Path.GetFileNameWithoutExtension(c.ProjectPath))}:{c.ClassName ?? "*"}:{c.Method ?? "*"}")) + (failedOnly ? " failed only" : ""));
        return Run is null
            ? Task.FromResult(new StudioTestRun(true, "1 of 3 tests failed", TimeSpan.FromSeconds(2.5), [.. Tests.Tests.Where(t => t.Results.Count > 0)], []))
            : Run(choices, failedOnly, progress, cancellationToken);
    }

    Task<StudioTestRun> ITestsHost.RunRepeatedAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, int repeat, bool stopOnFailure, bool saveDocuments, IProgress<StudioProgress> progress,
        CancellationToken cancellationToken)
    {
        DocumentSaving.Require(saveDocuments, "tests_run", Unsaved);
        Note($"tests repeat {repeat}" + (stopOnFailure ? " until failure" : "") + " " + string.Join(" | ", choices.Select(c => $"{(c.ProjectPath is null ? "*" : Path.GetFileNameWithoutExtension(c.ProjectPath))}:{c.ClassName ?? "*"}:{c.Method ?? "*"}")));
        // Ten runs in which one test passed seven times and failed first in the third.
        var ran = Tests.Tests.Where(t => t.Results.Count > 0).ToArray();
        IReadOnlyList<StudioTestPassCount> counts = [.. ran.Select(t => t.Outcome == StudioTestOutcome.Failed
            ? new StudioTestPassCount(t.ProjectPath, t.ClassName, t.Method, "", repeat, repeat - 3, 3, 0, t.Results[0].Message, 3)
            : new StudioTestPassCount(t.ProjectPath, t.ClassName, t.Method, "", repeat, repeat, 0, 0, null, 0)).OrderBy(count => (double)count.Passed / count.Runs)];
        return Task.FromResult(new StudioTestRun(true, $"Flaky check: 1 test did not pass every time in {repeat} runs", TimeSpan.FromSeconds(9), ran, [], new(repeat, repeat, 3, counts)));
    }

    Task<bool> ITestsHost.CancelAsync(CancellationToken cancellationToken)
    {
        Note("tests cancel");
        return Task.FromResult(Tests.Running);
    }

    // ------------------------------------------------------------------ Code

    public List<SymbolSearchResult> Symbols { get; } = [];

    public SymbolSearchResult Symbol(string name, string kind, string? container, string path, int line, int column = 5)
    {
        var symbol = new SymbolSearchResult(name, kind, container, new(path, 0, name.Length, line, column));
        Symbols.Add(symbol);
        return symbol;
    }

    public IReadOnlyList<OutlineEntry> OutlineEntries { get; set; } = [];
    public DefinitionResult Definition { get; set; } = new([]);
    public SymbolReferenceResult References { get; set; } = new([], []);
    public IReadOnlyList<SourceLocation> Implementations { get; set; } = [];
    public QuickInfoResult? QuickInfo { get; set; }
    public CodeRename Rename { get; set; } = new([], [], false);
    public CodeFormat Format { get; set; } = new(true, true);

    Task<IReadOnlyList<SymbolSearchResult>> ICodeHost.FindSymbolsAsync(string name, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SymbolSearchResult>>([.. Symbols.Where(s => s.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).Take(limit)]);

    Task<IReadOnlyList<OutlineEntry>> ICodeHost.GetOutlineAsync(string path, CancellationToken cancellationToken)
    {
        Note("outline " + path);
        return Task.FromResult(OutlineEntries);
    }

    Task<DefinitionResult> ICodeHost.FindDefinitionAsync(CodePosition position, CancellationToken cancellationToken)
    {
        Note($"definition {position.Path}:{position.Line}:{position.Column}");
        return Task.FromResult(Definition);
    }

    Task<SymbolReferenceResult> ICodeHost.FindReferencesAsync(CodePosition position, CancellationToken cancellationToken)
    {
        Note($"references {position.Path}:{position.Line}:{position.Column}");
        return Task.FromResult(References);
    }

    Task<IReadOnlyList<SourceLocation>> ICodeHost.FindImplementationsAsync(CodePosition position, CancellationToken cancellationToken)
    {
        Note($"implementations {position.Path}:{position.Line}:{position.Column}");
        return Task.FromResult(Implementations);
    }

    Task<QuickInfoResult?> ICodeHost.GetSymbolInfoAsync(CodePosition position, CancellationToken cancellationToken)
    {
        Note($"info {position.Path}:{position.Line}:{position.Column}");
        return Task.FromResult(QuickInfo);
    }

    Task<CodeRename> ICodeHost.RenameAsync(CodePosition position, string newName, bool apply, bool saveDocuments, CancellationToken cancellationToken)
    {
        Note($"rename {position.Path}:{position.Line}:{position.Column} to {newName}{(apply ? " apply" : "")}{(saveDocuments ? " save" : "")}");
        return Task.FromResult(Rename with { Applied = apply });
    }

    Task<CodeFormat> ICodeHost.FormatAsync(string path, bool save, CancellationToken cancellationToken)
    {
        Note("format " + path + (save ? " save" : ""));
        return Task.FromResult(Format with { Saved = Format.Saved && save });
    }

    // ------------------------------------------------------------------ Editor

    public StudioEditorState Editor { get; set; } = new([], null, 1, 1, null);
    public Dictionary<string, StudioEditorText> Open { get; } = new(StringComparer.OrdinalIgnoreCase);
    public StudioSaveResult Saved { get; set; } = new([], []);

    Task<StudioEditorState> IEditorHost.GetStateAsync(CancellationToken cancellationToken) => Task.FromResult(Editor);
    Task<StudioEditorText?> IEditorHost.ReadAsync(string path, CancellationToken cancellationToken) => Task.FromResult(Open.GetValueOrDefault(path));

    Task<StudioSaveResult> IEditorHost.SaveAllAsync(CancellationToken cancellationToken)
    {
        Note("save all");
        return Task.FromResult(Saved);
    }

    // ------------------------------------------------------------------ Debugger

    public StudioDebugState Debug { get; set; } = new(DebugRunState.NotRunning, "Ready");
    /// <summary>What the debugger is in after the next continue, step, pause or start.</summary>
    public StudioDebugState? DebugNext { get; set; }
    public List<StudioBreakpoint> Breakpoints { get; } = [];
    public Dictionary<int, IReadOnlyList<StudioVariable>> Members { get; } = [];
    public Func<IProgress<StudioProgress>, CancellationToken, Task>? Start { get; set; }

    private Task Move(string call)
    {
        Note(call);
        if (Debug.State == DebugRunState.NotRunning && call != "debug start") throw new InvalidOperationException("No program is being debugged.");
        if (DebugNext is { } next) (Debug, DebugNext) = (next, null);
        return Task.CompletedTask;
    }

    Task<StudioDebugState> IDebugHost.GetStateAsync(int frame, int maxFrames, int maxLocals, CancellationToken cancellationToken)
    {
        Note($"debug state frame {frame} frames {maxFrames} locals {maxLocals}");
        if (Debug.Frames is { } frames && frame >= frames.Count) throw new InvalidOperationException($"The stack has {frames.Count} frames; there is no frame {frame}.");
        return Task.FromResult(Debug with { FrameIndex = frame, Frames = Debug.Frames?.Take(maxFrames).ToArray(), Locals = Debug.Locals?.Take(maxLocals).ToArray(), LocalsTruncated = Debug.Locals?.Count > maxLocals });
    }

    Task<IReadOnlyList<StudioVariable>> IDebugHost.GetVariablesAsync(int reference, int start, int count, CancellationToken cancellationToken) =>
        Members.TryGetValue(reference, out var members) ? Task.FromResult<IReadOnlyList<StudioVariable>>([.. members.Skip(start).Take(count)])
            : throw new InvalidOperationException("That reference is no longer valid: the program has run since. Read debug_state again.");

    Task<IReadOnlyList<StudioBreakpoint>> IDebugHost.GetBreakpointsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StudioBreakpoint>>([.. Breakpoints]);

    Task<BreakpointSet> IDebugHost.SetBreakpointAsync(BreakpointChange change, CancellationToken cancellationToken)
    {
        Note($"breakpoint {change.Path}:{change.Line} if {change.Condition} hits {change.HitCount} log {change.LogMessage} enabled {change.Enabled}");
        var existing = Breakpoints.FirstOrDefault(b => b.Path == change.Path && b.Line == change.Line);
        Breakpoints.RemoveAll(b => b.Path == change.Path && b.Line == change.Line);
        var set = change.AppliedTo(existing) with { Status = Debug.State == DebugRunState.NotRunning ? "Pending" : "Bound", BoundLine = change.Line + 1 };
        Breakpoints.Add(set);
        return Task.FromResult(new BreakpointSet(set, existing is not null));
    }

    Task<bool> IDebugHost.RemoveBreakpointAsync(string path, int line, CancellationToken cancellationToken) => Task.FromResult(Breakpoints.RemoveAll(b => b.Path == path && b.Line == line) > 0);
    Task IDebugHost.ContinueAsync(CancellationToken cancellationToken) => Move("debug continue");
    Task IDebugHost.StepAsync(DebugStepKind kind, CancellationToken cancellationToken) => Move("debug step " + kind);
    Task IDebugHost.PauseAsync(CancellationToken cancellationToken) => Move("debug pause");
    /// <summary>The session is attached to a process rather than started by the debugger.</summary>
    public bool Attached { get; set; }

    Task<DebugStopOutcome> IDebugHost.StopAsync(CancellationToken cancellationToken)
    {
        Note("debug stop");
        bool was = Debug.State != DebugRunState.NotRunning;
        Debug = new(DebugRunState.NotRunning, "Session ended");
        return Task.FromResult(!was ? DebugStopOutcome.NothingToStop : Attached ? DebugStopOutcome.Detached : DebugStopOutcome.Ended);
    }

    Task<StudioEvaluation> IDebugHost.EvaluateAsync(string expression, int frame, CancellationToken cancellationToken)
    {
        Note($"evaluate {expression} in frame {frame}");
        if (Debug.State != DebugRunState.Stopped) throw new InvalidOperationException("The program is not stopped, so nothing can be evaluated. debug_pause stops it.");
        return Task.FromResult(new StudioEvaluation(expression == "cart" ? "{Shop.Cart}" : "42", expression == "cart" ? "Shop.Cart" : "int", expression == "cart" ? 7 : 0));
    }

    async Task IDebugHost.StartAsync(bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken cancellationToken)
    {
        DocumentSaving.Require(saveDocuments, "debug_start", Unsaved);
        if (Debug.State != DebugRunState.NotRunning) throw new InvalidOperationException("A program is already being debugged. debug_stop ends it.");
        if (Start is not null) await Start(progress, cancellationToken);
        await Move("debug start");
    }

    Task IDebugHost.WaitForStopAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        Note($"debug wait {wait.TotalMilliseconds:0}");
        return Task.CompletedTask;
    }
}

/// <summary>Progress as it arrives, on the thread that brought it.</summary>
internal sealed class Reports : IProgress<ProgressNotificationValue>
{
    private readonly List<ProgressNotificationValue> _all = [];

    public void Report(ProgressNotificationValue value)
    {
        lock (_all) _all.Add(value);
    }

    public ProgressNotificationValue[] All
    {
        get
        {
            lock (_all) return [.. _all];
        }
    }

    public async Task<ProgressNotificationValue> FirstAsync(Func<ProgressNotificationValue, bool> wanted)
    {
        for (int attempt = 0; attempt < 600; attempt++)
        {
            if (All.FirstOrDefault(wanted) is { } found) return found;
            await Task.Delay(50);
        }
        throw new Xunit.Sdk.XunitException("No such progress arrived. Received: " + string.Join(" | ", All.Select(r => r.Message)));
    }
}
