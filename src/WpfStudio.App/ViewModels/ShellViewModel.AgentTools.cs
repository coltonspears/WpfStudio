using System.Diagnostics;
using System.IO;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Testing;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;
using WpfStudio.Runtime.Debugging;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The shell as the tools for building, testing, code, the editor and the debugger reach it. Each member does what the
/// user's own command does, through the same coordinators and panes, so that what an agent does shows up where the user
/// is looking: Output, Problems, Tests, the editor and the Debugger pane. Everything here runs on the UI thread.
/// </summary>
public sealed partial class ShellViewModel : IAgentIdeShell
{
    private const string NoWorkspaceForAgent = "No solution or folder is open in WpfStudio. Ask the user to open one, then try again.";
    private static readonly TimeSpan AgentPoll = TimeSpan.FromMilliseconds(250);
    private BuildReport? _agentLastBuild;

    private string BusyForAgent() => $"WpfStudio is busy ({Status}). One build, test run or launch runs at a time: wait for it to end (build_status says when), or call build_cancel.";

    // ------------------------------------------------------------------ Build

    async Task<BuildReport> IAgentIdeShell.BuildForAgentAsync(BuildCall call, IProgress<StudioProgress> progress, CancellationToken token)
    {
        if (Workspace is not { } workspace) throw new InvalidOperationException(NoWorkspaceForAgent);
        if (WorkspaceLifecycle.TryEnter(token) is not { } lease) throw new InvalidOperationException(BusyForAgent());
        var operation = call.Action switch { BuildAction.Rebuild => BuildOperation.Rebuild, BuildAction.Clean => BuildOperation.Clean, BuildAction.Restore => BuildOperation.Restore, _ => BuildOperation.Build };
        string path = call.ProjectPath ?? workspace.Path, configuration = call.Configuration ?? Configuration;
        var clock = Stopwatch.StartNew();
        BuildResult result;
        bool refreshModel;
        // As the Build command does: the Output pane in front, emptied, and every unsaved document written first.
        ToolRequested?.Invoke(Workbenches.Output); Output = "";
        try
        {
            if (!await DocumentSessions.SaveAllDocumentsAsync())
                throw new InvalidOperationException($"Nothing was built: a document could not be saved ({Status}). editor_state lists the documents with unsaved edits.");
            string label = call.ProjectPath is null ? operation.ToString() : $"{operation} {Path.GetFileNameWithoutExtension(path)}";
            Status = label + "…";
            progress.Report(new(label));
            // The selected framework belongs to the startup project; another project builds each of its frameworks.
            var framework = Path.GetExtension(path).Equals(".csproj", StringComparison.OrdinalIgnoreCase)
                && (call.ProjectPath is null || path.Equals(StartupProject?.ProjectPath, StringComparison.OrdinalIgnoreCase)) ? TargetFramework : null;
            using var output = BuildAndLaunch.CreateBuildProgress();
            result = await _build.RunAsync(new(path, operation, configuration, framework, LaunchProfile, SolutionPath: BuildAndLaunch.SolutionPathFor(path)),
                new Narrated(output, progress), lease.Token);
            output.Flush();
            Status = result.Cancelled ? "Cancelled" : result.ExitCode == 0 ? label + " succeeded" : label + $" failed (exit {result.ExitCode})";
            refreshModel = result.ExitCode == 0 && !result.Cancelled && operation is BuildOperation.Build or BuildOperation.Rebuild or BuildOperation.Restore;
        }
        catch (OperationCanceledException) { Status = "Cancelled"; throw; }
        finally { WorkspaceLifecycle.EndOperation(lease); }
        if (refreshModel) RefreshProjectModelAsync(status: null).Forget(ReportBackgroundFault);
        var diagnostics = result.Diagnostics.Count > 0 ? result.Diagnostics : [.. BuildAndLaunch.BuildDiagnostics];
        return _agentLastBuild = new(call.Action, path, configuration, result.ExitCode == 0 && !result.Cancelled, result.Cancelled, result.ExitCode, clock.Elapsed, DateTimeOffset.Now, diagnostics);
    }

    /// <summary>Passes the build's lines to the Output pane and, as narration, to the agent.</summary>
    private sealed class Narrated(IProgress<BuildOutputEvent> output, IProgress<StudioProgress> agent) : IProgress<BuildOutputEvent>
    {
        public void Report(BuildOutputEvent value)
        {
            output.Report(value);
            if (!string.IsNullOrWhiteSpace(value.Text)) agent.Report(new(value.Text.Trim()));
        }
    }

    bool IAgentIdeShell.CancelOperationForAgent()
    {
        if (!IsBusy) return false;
        CancelOperationCommand.Execute(null);
        return true;
    }

    BuildActivity IAgentIdeShell.BuildActivityForAgent() => new(IsBusy, IsBusy ? Status : null, Configuration, [.. Configurations], _agentLastBuild);

    // ------------------------------------------------------------------ Problems

    async Task<StudioProblems> IAgentIdeShell.ProblemsForAgentAsync(TimeSpan wait, CancellationToken token)
    {
        string? pending = null;
        if (Workspace is not null && _workspace.IsConnected)
        {
            var clock = Stopwatch.StartNew();
            // The agent edits files on disk. The worker reads them now rather than when a file watcher gets round to it.
            foreach (var editor in Documents.Where(editor => editor.IsCSharp && !editor.IsReadOnly).ToArray()) await editor.SyncAsync(token);
            RefreshDiskDocumentsResult? disk = await _workspace.RefreshAllDiskDocumentsAsync(token);
            // Idle twice in a row: the Problems list reads the worker's errors a moment after it announced them.
            for (int idle = 0; ;)
            {
                pending = await PendingAnalysisAsync(disk, token);
                idle = pending is null ? idle + 1 : 0;
                if (idle >= 2 || clock.Elapsed >= wait) break;
                await Task.Delay(AgentPoll, token);
                disk = null;
            }
        }
        else if (Workspace is not null) pending = "the language service is not running, so only XAML and build rows are listed";
        var build = BuildAndLaunch.BuildDiagnostics.Concat(Tasks.Diagnostics).ToHashSet();
        var problems = Diagnostics.Select(diagnostic => new StudioProblem(diagnostic,
            build.Contains(diagnostic) ? ProblemOrigin.Build
            : (diagnostic.Path?.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ?? false) || diagnostic.Id.StartsWith("XAML", StringComparison.OrdinalIgnoreCase) ? ProblemOrigin.Xaml
            : ProblemOrigin.Live)).ToArray();
        return new(problems, pending is null, pending, build.Count > 0 ? _agentLastBuild?.FinishedAt : null);
    }

    /// <summary>What analysis still has to do, in words, or null when it has caught up with every change it knows of.</summary>
    private async Task<string?> PendingAnalysisAsync(RefreshDiskDocumentsResult? disk, CancellationToken token)
    {
        if (disk is { PendingFiles: > 0 } || disk is { Accepted: false }) return "reading files changed on disk";
        var errors = await _workspace.GetProjectErrorsAsync(token);
        if (errors.PendingProjects > 0) return $"checking {errors.PendingProjects} {(errors.PendingProjects == 1 ? "project" : "projects")} for errors";
        if (ProjectErrors.Status.StartsWith("Checking", StringComparison.Ordinal)) return ProjectErrors.Status.TrimEnd('…').ToLowerInvariant();
        if (Documents.Any(editor => (editor.IsCSharp || editor.IsXaml) && !editor.IsReadOnly && !editor.HasAnalyzed)) return "analysing open documents";
        if (XamlAnalysis.IsRunning || XamlAnalysis.ProjectTypesPending) return "analysing XAML";
        return null;
    }

    async Task<StudioFileDiagnostics> IAgentIdeShell.AnalyzeFileForAgentAsync(string path, CancellationToken token)
    {
        if (OpenEditor(path) is { } editor && (editor.IsCSharp || editor.IsXaml))
        {
            if (!_workspace.IsConnected) throw new InvalidOperationException("The language service is not running, so the file cannot be analysed. It starts when a solution has loaded.");
            await editor.RefreshAnalysisAsync(token);
            // A XAML file the project analysis covers has its rows there rather than in its editor.
            var found = editor.Diagnostics.Concat(Diagnostics.Where(d => IsPath(d.Path, path) && !BuildAndLaunch.BuildDiagnostics.Contains(d))).Distinct().ToArray();
            return new(found, true, editor.State.IsDirty, editor.LanguageStatus.Length > 0 ? editor.LanguageStatus : null);
        }
        RequireLanguageServiceForAgent();
        if (!File.Exists(path)) throw new InvalidOperationException($"There is no file at {path}.");
        if (path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
        {
            var text = await File.ReadAllTextAsync(path, token);
            var result = await _workspace.AnalyzeXamlAsync(new(path, text, 0, ProjectOfFile(path)?.ProjectPath, SymbolXamlOverlays()), token);
            return new(result.Diagnostics, false, false, result.Accepted ? NullIfEmpty(result.Status) : result.Status ?? "The file could not be analysed.");
        }
        // A closed C# file has no buffer of its own in the worker; its compile errors are what the solution's analysis knows.
        await _workspace.RefreshDiskDocumentsAsync(new([path]), token);
        var errors = await _workspace.GetProjectErrorsAsync(token);
        string status = ProjectOfFile(path) is null ? "The file belongs to no loaded project, so nothing analyses it."
            : "The file is not open in the editor, so only its compile errors are listed, without warnings or suggestions" + (errors.PendingProjects > 0 ? ", and its project is still being checked: call again in a moment" : "")
              + ". studio_open_file opens it for a complete analysis.";
        return new([.. errors.Errors.Where(error => IsPath(error.Path, path))], false, false, status);
    }

    // ------------------------------------------------------------------ Tests

    async Task<StudioTestCatalog> IAgentIdeShell.TestsForAgentAsync(CancellationToken token)
    {
        var tests = await Tests.TestsForAgentAsync(token);
        return new(tests, Tests.IsRunning, Tests.Status);
    }

    async Task<StudioTestRun> IAgentIdeShell.RunTestsForAgentAsync(IReadOnlyList<StudioTestChoice> choices, bool failedOnly, IProgress<StudioProgress> progress, CancellationToken token)
    {
        if (Workspace is null) throw new InvalidOperationException(NoWorkspaceForAgent);
        if (IsBusy) throw new InvalidOperationException(BusyForAgent());
        var clock = Stopwatch.StartNew();
        // The shell's status says what is being built, the pane's what the tests did so far.
        void Narrate(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Status) && ReferenceEquals(sender, this)) progress.Report(new(Status));
            else if (e.PropertyName == nameof(Tests.Status) && ReferenceEquals(sender, Tests) && Tests.IsRunning) progress.Report(new(Tests.Status));
        }
        PropertyChanged += Narrate; Tests.PropertyChanged += Narrate;
        TestsViewModel.AgentRun run;
        try { run = await Tests.RunForAgentAsync(choices, failedOnly, token); }
        finally { PropertyChanged -= Narrate; Tests.PropertyChanged -= Narrate; }
        token.ThrowIfCancellationRequested();
        var buildErrors = run.Ran ? [] : BuildAndLaunch.BuildDiagnostics.Where(d => d.Severity.Equals("Error", StringComparison.OrdinalIgnoreCase)).ToArray();
        string status = run.Ran ? Status : buildErrors.Length > 0 ? "No test was run: the build failed." : $"No test was run: {Status}";
        return new(run.Ran && !Status.Equals("Test run cancelled", StringComparison.Ordinal), status, clock.Elapsed, run.Tests, buildErrors);
    }

    bool IAgentIdeShell.CancelTestsForAgent()
    {
        if (!IsBusy || (!Tests.IsRunning && !Status.StartsWith("Building", StringComparison.Ordinal))) return false;
        CancelOperationCommand.Execute(null);
        return true;
    }

    // ------------------------------------------------------------------ Code

    Task<IReadOnlyList<SymbolSearchResult>> IAgentIdeShell.FindSymbolsForAgentAsync(string name, int limit, CancellationToken token)
    {
        RequireLanguageServiceForAgent();
        return _workspace.SearchSymbolsAsync(new(name, limit), token);
    }

    async Task<IReadOnlyList<OutlineEntry>> IAgentIdeShell.OutlineForAgentAsync(string path, CancellationToken token)
    {
        RequireLanguageServiceForAgent();
        var (text, _, _) = await AgentBufferAsync(path, synchronize: false, token);
        return await _workspace.GetOutlineAsync(new(path, text), token);
    }

    async Task<DefinitionResult> IAgentIdeShell.DefinitionForAgentAsync(CodePosition position, CancellationToken token)
    {
        var (text, version, editor) = await AgentBufferAsync(position.Path, synchronize: true, token);
        int offset = OffsetForAgent(text, position);
        if (!IsXamlPath(position.Path)) return await _workspace.FindDefinitionAsync(new(position.Path, offset, version), token);
        var found = await _workspace.GetXamlDefinitionAsync(new(position.Path, text, offset, version, XamlProjectForAgent(position.Path, editor), SymbolXamlOverlays()), token);
        return new(found, found.Count == 0 ? "Nothing with a declaration in source is at that place." : null);
    }

    async Task<SymbolReferenceResult> IAgentIdeShell.ReferencesForAgentAsync(CodePosition position, CancellationToken token)
    {
        await SynchronizeForAgentAsync(token);
        var (text, version, editor) = await AgentBufferAsync(position.Path, synchronize: false, token);
        return await _workspace.FindSymbolReferencesAsync(new(position.Path, OffsetForAgent(text, position), version, text, XamlProjectForAgent(position.Path, editor), SymbolXamlOverlays()), token);
    }

    async Task<IReadOnlyList<SourceLocation>> IAgentIdeShell.ImplementationsForAgentAsync(CodePosition position, CancellationToken token)
    {
        if (IsXamlPath(position.Path)) throw new InvalidOperationException("code_implementations reads C# files. Point at the type or member in its C# source; code_definition gets there from XAML.");
        var (text, version, _) = await AgentBufferAsync(position.Path, synchronize: true, token);
        return await _workspace.FindImplementationsAsync(new(position.Path, OffsetForAgent(text, position), version), token);
    }

    async Task<QuickInfoResult?> IAgentIdeShell.SymbolInfoForAgentAsync(CodePosition position, CancellationToken token)
    {
        var (text, version, editor) = await AgentBufferAsync(position.Path, synchronize: true, token);
        int offset = OffsetForAgent(text, position);
        if (!IsXamlPath(position.Path)) return await _workspace.GetQuickInfoAsync(new(position.Path, offset, version), token);
        var hover = await _workspace.GetXamlHoverAsync(new(position.Path, text, offset, version, XamlProjectForAgent(position.Path, editor), SymbolXamlOverlays()), token);
        return hover is null ? null : new(version, hover.Start, hover.Length, [], [new("Description", [new("Text", hover.Text)])]);
    }

    /// <summary>
    /// Works out a rename and, when asked to apply it, shows the user the IDE's own change review for it, at the symbol.
    /// Files the rename changed that had no unsaved edits before are saved, so that the agent reads them from disk.
    /// </summary>
    async Task<CodeRename> IAgentIdeShell.RenameForAgentAsync(CodePosition position, string newName, bool apply, CancellationToken token)
    {
        RequireLanguageServiceForAgent();
        if (XamlAnalysis.ProjectReloadRequired)
        {
            ScheduleProjectModelRefresh();
            throw new InvalidOperationException("Project files changed on disk and the project model is being refreshed. A rename needs every file of the solution: call again in a moment.");
        }
        if (!apply)
        {
            await SynchronizeForAgentAsync(token);
            var (text, version, editor) = await AgentBufferAsync(position.Path, synchronize: false, token);
            var plan = await _workspace.RenameAsync(new(position.Path, OffsetForAgent(text, position), version, newName, text, XamlProjectForAgent(position.Path, editor), SymbolXamlOverlays()), token);
            return new([.. plan.Documents.Where(d => d.Edits.Count > 0 || d.Create).Select(d => new CodeFileEdit(d.Path, d.Edits.Count, d.Create))], plan.Warnings, false);
        }
        // The IDE's rename starts from the caret of the document in front, and its review is what the user accepts.
        await NavigateAsync(position.Path, position.Line, position.Column);
        if (ActiveDocument is not { } active || !IsPath(active.State.Path, position.Path)) throw new InvalidOperationException($"{Path.GetFileName(position.Path)} could not be opened in the editor. {Status}");
        if (active.IsReadOnly) throw new InvalidOperationException($"{active.FileName} is read-only in the editor, so it cannot be renamed from there.");
        await SynchronizeSymbolBuffersAsync(active);
        var state = active.State;
        var result = await _workspace.RenameAsync(new(state.Path, state.CaretOffset, state.Version, newName, state.Content, active.XamlProjectPath, SymbolXamlOverlays()), token);
        var targets = result.Documents.Where(d => d.Edits.Count > 0 || d.Create).ToArray();
        if (targets.Length == 0) return new([], result.Warnings, false);
        var before = targets.ToDictionary(d => d.Path, d => (Version: _store.Find(d.Path)?.Version, Dirty: _store.Find(d.Path)?.IsDirty ?? false), StringComparer.OrdinalIgnoreCase);
        await PreviewSymbolRenameAsync(active, result);
        var files = new List<CodeFileEdit>();
        bool applied = false;
        foreach (var target in targets)
        {
            var document = _store.Find(target.Path);
            var (version, dirty) = before[target.Path];
            bool changed = document is not null && (version is null ? document.IsDirty : document.Version != version);
            applied |= changed;
            bool saved = false;
            if (changed && !dirty)
            {
                if (OpenEditor(target.Path) is { } open) saved = await DocumentSessions.SaveDocumentAsync(open);
                else { await _store.SaveAsync(document!, cancellationToken: token); _store.Close(document!); saved = true; }
            }
            files.Add(new(target.Path, target.Edits.Count, target.Create, saved));
        }
        return new(files, result.Warnings, applied);
    }

    async Task<CodeFormat> IAgentIdeShell.FormatForAgentAsync(string path, CancellationToken token)
    {
        await OpenDocumentAsync(path);
        if (ActiveDocument is not { } editor || !IsPath(editor.State.Path, path)) throw new InvalidOperationException($"{Path.GetFileName(path)} could not be opened in the editor. {Status}");
        if (editor.IsReadOnly) throw new InvalidOperationException($"{editor.FileName} is read-only in the editor.");
        bool wasDirty = editor.State.IsDirty;
        string text = editor.State.Content;
        await FormatActiveDocumentAsync();
        token.ThrowIfCancellationRequested();
        bool changed = editor.State.Content != text;
        bool saved = !editor.State.IsDirty;
        if (changed && !wasDirty) saved = await DocumentSessions.SaveDocumentAsync(editor);
        return new(changed, saved);
    }

    /// <summary>Brings the worker up to date with the open buffers and with files changed on disk, as the IDE's own symbol commands do.</summary>
    private async Task SynchronizeForAgentAsync(CancellationToken token)
    {
        RequireLanguageServiceForAgent();
        var synchronized = await _workspace.ReconcileNameProjectionsAsync(OpenLanguageBuffers(), token);
        if (!synchronized.Accepted) throw new InvalidOperationException((synchronized.Status ?? "The editor's documents could not be given to the language service.") + " Try again in a moment.");
        await _workspace.RefreshAllDiskDocumentsAsync(token);
    }

    /// <summary>The text a position is in, as the worker has it: the editor's for an open file, the file on disk otherwise.</summary>
    private async Task<(string Text, long Version, EditorViewModel? Editor)> AgentBufferAsync(string path, bool synchronize, CancellationToken token)
    {
        RequireLanguageServiceForAgent();
        if (OpenEditor(path) is { } editor && (editor.IsCSharp || editor.IsXaml))
        {
            if (synchronize) await editor.SyncAsync(token);
            return (editor.State.Content, editor.State.Version, editor);
        }
        if (!File.Exists(path)) throw new InvalidOperationException($"There is no file at {path}.");
        // A closed file is version 0 in the worker, read from disk; this has it read again in case the agent just changed it.
        if (synchronize) await _workspace.RefreshDiskDocumentsAsync(new([path]), token);
        return (await File.ReadAllTextAsync(path, token), 0, null);
    }

    private static int OffsetForAgent(string text, CodePosition position)
    {
        int offset = 0;
        for (int line = 1; line < position.Line; line++)
        {
            int next = text.IndexOf('\n', offset);
            if (next < 0) throw new InvalidOperationException($"{Path.GetFileName(position.Path)} has {line} lines; there is no line {position.Line}.");
            offset = next + 1;
        }
        int end = text.IndexOf('\n', offset);
        int length = (end < 0 ? text.Length : end) - offset;
        if (length > 0 && text[offset + length - 1] == '\r') length--;
        if (position.Column - 1 > length) throw new InvalidOperationException($"Line {position.Line} of {Path.GetFileName(position.Path)} has {length} characters; column {position.Column} is past its end.");
        return offset + position.Column - 1;
    }

    private string? XamlProjectForAgent(string path, EditorViewModel? editor) => !IsXamlPath(path) ? null : editor?.XamlProjectPath ?? ProjectOfFile(path)?.ProjectPath;
    private WorkspaceProject? ProjectOfFile(string path) => Workspace?.Projects.FirstOrDefault(project => project.Files.Any(file => IsPath(file.Path, path)));
    private EditorViewModel? OpenEditor(string path) => Documents.FirstOrDefault(editor => IsPath(editor.State.Path, path));
    private static bool IsXamlPath(string path) => path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);
    private static bool IsPath(string? left, string right) => left is not null && string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private void RequireLanguageServiceForAgent()
    {
        if (Workspace is null) throw new InvalidOperationException(NoWorkspaceForAgent);
        if (!_workspace.IsConnected) throw new InvalidOperationException("The IDE's language service is not running. It starts when the solution has loaded; try again in a moment.");
    }

    // ------------------------------------------------------------------ Editor

    StudioEditorState IAgentIdeShell.EditorStateForAgent()
    {
        var documents = Documents.Select(editor => new StudioDocument(editor.State.Path, editor.State.IsDirty, editor.State.HasExternalChange)).ToArray();
        if (ActiveDocument is not { } active) return new(documents, null, 1, 1, null);
        StudioSelection? selection = null;
        if (active.SelectionLength > 0)
        {
            string text = active.State.Content;
            int start = Math.Clamp(active.SelectionStart, 0, text.Length), end = Math.Clamp(start + active.SelectionLength, 0, text.Length);
            var (startLine, startColumn) = LineAndColumn(text, start);
            var (endLine, endColumn) = LineAndColumn(text, end);
            selection = new(startLine, startColumn, endLine, endColumn, active.SelectedText);
        }
        return new(documents, active.State.Path, active.State.CaretLine, active.State.CaretColumn, selection);
    }

    private static (int Line, int Column) LineAndColumn(string text, int offset)
    {
        int lineStart = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1, line = 1;
        for (int i = text.IndexOf('\n'); i >= 0 && i < offset; i = text.IndexOf('\n', i + 1)) line++;
        return (line, offset - lineStart + 1);
    }

    StudioEditorText? IAgentIdeShell.EditorTextForAgent(string path) =>
        OpenEditor(path) is { } editor ? new(editor.State.Content, editor.State.IsDirty)
        // A rename can leave a changed file in memory without a tab; that text is the one the next save writes.
        : _store.Find(path) is { IsDirty: true } document ? new(document.Content, true) : null;

    async Task<StudioSaveResult> IAgentIdeShell.SaveAllForAgentAsync()
    {
        var dirty = Documents.Where(editor => editor.State.IsDirty).ToArray();
        await DocumentSessions.SaveAllDocumentsAsync();
        return new([.. dirty.Where(editor => !editor.State.IsDirty).Select(editor => editor.State.Path)], [.. Documents.Where(editor => editor.State.IsDirty).Select(editor => editor.State.Path)]);
    }

    // ------------------------------------------------------------------ Debugger

    async Task<StudioDebugState> IAgentIdeShell.DebugStateForAgentAsync(int frame, int maxFrames, int maxLocals, CancellationToken token)
    {
        var debugger = Debugger;
        string? error = NullIfEmpty(debugger.Error);
        if (!debugger.IsActive) return new(DebugRunState.NotRunning, debugger.Status, Error: error);
        if (!debugger.IsStopped) return new(DebugRunState.Running, debugger.Status, Error: error);
        await SelectFrameForAgentAsync(frame, token);
        const string Paused = "Paused · ";
        string? reason = debugger.Status.StartsWith(Paused, StringComparison.Ordinal) ? debugger.Status[Paused.Length..] : null;
        var frames = debugger.Frames.Take(maxFrames).Select((f, index) => new StudioFrame(index, f.Name, f.Path, f.Line)).ToArray();
        var locals = debugger.Locals.Take(maxLocals).Select(Variable).ToArray();
        return new(DebugRunState.Stopped, debugger.Status, reason, NullIfEmpty(debugger.ExceptionDetails), debugger.SelectedThread?.Id, debugger.SelectedThread?.Name,
            frames, frame, locals, debugger.Locals.Count > maxLocals, error);
    }

    /// <summary>Selects a frame of the stopped thread the way a click in the call stack does, and waits for its locals.</summary>
    private async Task SelectFrameForAgentAsync(int frame, CancellationToken token)
    {
        var debugger = Debugger;
        // The stack is read just after the stop, so it can still be on its way.
        for (var clock = Stopwatch.StartNew(); debugger.Frames.Count == 0 && debugger.IsStopped && clock.Elapsed < TimeSpan.FromSeconds(3);) await Task.Delay(50, token);
        if (frame == 0 && debugger.Frames.Count == 0) return;
        if (frame >= debugger.Frames.Count) throw new InvalidOperationException($"The stack has {debugger.Frames.Count} frames; there is no frame {frame}.");
        var wanted = debugger.Frames[frame];
        if (Equals(debugger.SelectedFrame, wanted)) return;
        bool refreshed = false;
        void Changed(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => refreshed = true;
        debugger.Locals.CollectionChanged += Changed;
        try
        {
            debugger.SelectedFrame = wanted;
            for (var clock = Stopwatch.StartNew(); !refreshed && clock.Elapsed < TimeSpan.FromSeconds(3);) await Task.Delay(50, token);
            // The first change empties the list; the rows follow at once.
            await Task.Delay(50, token);
        }
        finally { debugger.Locals.CollectionChanged -= Changed; }
    }

    async Task<IReadOnlyList<StudioVariable>> IAgentIdeShell.DebugVariablesForAgentAsync(int reference, int start, int count, CancellationToken token)
    {
        if (!Debugger.IsStopped) throw new InvalidOperationException("The program is not stopped, so its variables cannot be read. debug_pause stops it.");
        var variable = Find(Debugger.Locals, 0) ?? Find(Debugger.Watches, 0)
            ?? throw new InvalidOperationException("That reference is no longer valid: the program has run since, or it is not one debug_state or debug_variables returned. Read debug_state again.");
        // Opening the row is what reads its members, the same as in the Debugger pane.
        variable.IsExpanded = true;
        for (var clock = Stopwatch.StartNew(); IsPlaceholder(variable) && clock.Elapsed < TimeSpan.FromSeconds(5);) await Task.Delay(50, token);
        if (IsPlaceholder(variable)) throw new InvalidOperationException("The debugger did not answer with the members in time. Try again.");
        return [.. variable.Children.Skip(start).Take(count).Select(Variable)];

        DebugVariableViewModel? Find(IEnumerable<DebugVariableViewModel> rows, int depth) => depth > 8 ? null
            : rows.FirstOrDefault(row => row.Reference == reference) ?? rows.Select(row => Find(row.Children, depth + 1)).FirstOrDefault(found => found is not null);
        static bool IsPlaceholder(DebugVariableViewModel row) => row.Children is [{ Reference: 0, Name: "Expand to load" }];
    }

    private static StudioVariable Variable(DebugVariableViewModel row) => new(row.Name, row.Value, row.Type, row.Reference);

    IReadOnlyList<StudioBreakpoint> IAgentIdeShell.BreakpointsForAgent() => [.. Debugger.Breakpoints.Select(Breakpoint)];

    private static StudioBreakpoint Breakpoint(BreakpointViewModel b) => new(b.Path, b.Line, b.Enabled, b.Status, NullIfEmpty(b.Condition), NullIfEmpty(b.HitCondition), NullIfEmpty(b.LogMessage), b.BoundLine, b.HitCount);

    private BreakpointViewModel? BreakpointAt(string path, int line) => Debugger.Breakpoints.FirstOrDefault(b => b.Line == line && IsPath(b.Path, path));

    async Task<StudioBreakpoint> IAgentIdeShell.SetBreakpointForAgentAsync(StudioBreakpoint breakpoint)
    {
        if (BreakpointAt(breakpoint.Path, breakpoint.Line) is null) await Debugger.ToggleBreakpointAsync(breakpoint.Path, breakpoint.Line);
        var set = BreakpointAt(breakpoint.Path, breakpoint.Line) ?? throw new InvalidOperationException("The breakpoint could not be set. " + Debugger.Error);
        set.Condition = breakpoint.Condition ?? ""; set.HitCondition = breakpoint.HitCount ?? ""; set.LogMessage = breakpoint.LogMessage ?? ""; set.Enabled = breakpoint.Enabled;
        // Saves them and hands them to a running session, as the Debugger pane's Apply does.
        await Debugger.ApplyBreakpointsCommand.ExecuteAsync(null);
        return Breakpoint(set);
    }

    async Task<bool> IAgentIdeShell.RemoveBreakpointForAgentAsync(string path, int line)
    {
        if (BreakpointAt(path, line) is not { } existing) return false;
        await Debugger.ToggleBreakpointAsync(existing.Path, existing.Line);
        return true;
    }

    Task IAgentIdeShell.ContinueForAgentAsync() => RequireStopped("continue") ?? Debugger.ContinueCommand.ExecuteAsync(null);
    Task IAgentIdeShell.StepForAgentAsync(DebugStepKind kind) => RequireStopped("step") ?? (kind switch
    {
        DebugStepKind.Into => Debugger.StepIntoCommand, DebugStepKind.Out => Debugger.StepOutCommand, _ => Debugger.StepOverCommand,
    }).ExecuteAsync(null);

    Task IAgentIdeShell.PauseForAgentAsync()
    {
        if (!Debugger.IsActive) throw new InvalidOperationException("No program is being debugged.");
        return Debugger.IsStopped ? Task.CompletedTask : Debugger.PauseCommand.ExecuteAsync(null);
    }

    /// <summary>Null when the program is stopped; otherwise a refusal that says why it cannot <paramref name="what"/>.</summary>
    private Task? RequireStopped(string what) =>
        !Debugger.IsActive ? throw new InvalidOperationException($"No program is being debugged, so there is nothing to {what}.")
        : !Debugger.IsStopped ? throw new InvalidOperationException($"The program is running, so it cannot {what}. debug_pause stops it, or debug_state says when it stopped.")
        : null;

    async Task<bool> IAgentIdeShell.StopDebuggingForAgentAsync()
    {
        if (!Debugger.IsActive) return false;
        await Debugger.StopCommand.ExecuteAsync(null);
        return true;
    }

    async Task<StudioEvaluation> IAgentIdeShell.EvaluateForAgentAsync(string expression, int frame, CancellationToken token)
    {
        if (!Debugger.IsStopped) throw new InvalidOperationException("The program is not stopped, so nothing can be evaluated. debug_pause stops it.");
        await SelectFrameForAgentAsync(frame, token);
        string answer = await Debugger.EvaluateDataTipAsync(expression, token)
            ?? throw new InvalidOperationException($"'{expression}' could not be evaluated in frame {frame}: it is not valid C# there, or names something that is not in scope.");
        // The debugger writes it as the editor's hover shows it: expression = value  (type).
        string value = answer.StartsWith(expression + " = ", StringComparison.Ordinal) ? answer[(expression.Length + 3)..] : answer;
        int type = value.EndsWith(')') ? value.LastIndexOf("  (", StringComparison.Ordinal) : -1;
        return type < 0 ? new(value, null, 0) : new(value[..type], value[(type + 3)..^1], 0);
    }

    async Task IAgentIdeShell.StartDebuggingForAgentAsync(IProgress<StudioProgress> progress, CancellationToken token)
    {
        if (Debugger.IsActive) throw new InvalidOperationException("A program is already being debugged. debug_state shows where it is; debug_stop ends it.");
        if (IsBusy) throw new InvalidOperationException(BusyForAgent());
        if (StartupProject is not { } project) throw new InvalidOperationException("No startup project is chosen. Ask the user to pick one in the toolbar.");
        void Narrate(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(Status)) progress.Report(new(Status)); }
        PropertyChanged += Narrate;
        try { await BuildAndLaunch.DebugAsync(token); }
        finally { PropertyChanged -= Narrate; }
        token.ThrowIfCancellationRequested();
        if (!Debugger.IsActive) throw new InvalidOperationException($"{project.Name} was not started under the debugger: {Status}" + (Debugger.Error.Length > 0 ? " " + Debugger.Error : ""));
    }

    async Task IAgentIdeShell.WaitForDebugStopForAgentAsync(TimeSpan wait, CancellationToken token)
    {
        for (var clock = Stopwatch.StartNew(); Debugger.IsActive && !Debugger.IsStopped && clock.Elapsed < wait;) await Task.Delay(50, token);
    }
}
