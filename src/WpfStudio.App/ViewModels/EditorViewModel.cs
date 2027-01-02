using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Extensions.Editors;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.Controls.Editor;
using WpfStudio.Bridge.Code;
using WpfStudio.CodeAssist;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;
using WpfStudio.Core.Threading;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Services;
using WpfStudio.Workspace.Testing;
using WpfStudio.Workspace;
using XamlOutline = WpfStudio.Workspace.Xaml.XamlOutline;

namespace WpfStudio.App.ViewModels;

/// <summary>The new name for a symbol, and whether to show every change before making it.</summary>
public sealed record RenameAnswer(string Name, bool Review);
public enum EditorAction { SafeDelete, CopyWebLink, OpenWebLink, CopyPathWithLine, CopyQualifiedName, LineHistory, Definition, TypeDefinition, Implementation, References, RunTest, DebugTest, Rename, Format, OrganizeUsings, UseVar, UseExplicitType, ToggleBreakpoint, BreakpointSettings, BreakpointCondition, BreakpointHitCount, BreakpointLogMessage, AddWatch, PinValue, DisableBreakpoint, ShowBreakpoints, SwitchRelated, InsertProperty, InsertCommand, InsertSnippet, SendToAgent, OpenDesigner, Callers, RunToCursor }
public sealed record BreakpointMarker(int Line, bool Enabled, bool Bound, string Condition, string Status, string HitCondition = "", string LogMessage = "")
{
    public bool IsTracepoint => LogMessage.Length > 0;
}
public sealed record EditorSelection(int CaretOffset, int Start, int Length);
public sealed record XamlQuickFix(XamlCodeAction Action, IAsyncRelayCommand<XamlCodeAction?> ApplyCommand)
{
    public string Title => Action.Title;
}
/// <summary>A Roslyn code fix or refactoring offered by Ctrl+. in a C# editor.</summary>
public sealed record CSharpQuickAction(CodeActionEntry Action, IAsyncRelayCommand<CodeActionEntry?> ApplyCommand)
{
    public string Title => Action.Title;
    public bool IsFix => Action.Kind == "Fix";
}

public sealed partial class EditorViewModel : ObservableObject, IDocumentTab, IDisposable
{
    private readonly WorkspaceClient _workspace;
    private readonly XamlCompletionService _xaml;
    private readonly IUiDispatcher _dispatcher;
    private readonly XamlResourceContext? _resources;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SerialDebouncedWork _analysisWork;
    private readonly SerialDebouncedWork _codeLensWork;
    private CancellationTokenSource? _quickFixRequest;
    private long _quickFixRevision;
    private long _quickFixResourceGeneration;
    private long _quickFixContextRevision;
    private long _selectionRevision;
    private long _semanticRevision;
    private bool _disposed;
    private readonly Action<string> _report;
    public EditorViewModel(DocumentState state, WorkspaceClient workspace, XamlCompletionService xaml, IUiDispatcher dispatcher, Action<string> report,
        XamlResourceContext? resources = null)
    {
        State = state; _workspace = workspace; _xaml = xaml; _dispatcher = dispatcher; _report = report; _resources = resources;
        _analysisWork = new(_lifetime.Token);
        _codeLensWork = new(_lifetime.Token);
        _gitChanges = new(_lifetime.Token);
        _gitBlame = new(_lifetime.Token);
        state.ContentChanged += ContentChanged;
        state.PropertyChanged += StatePropertyChanged;
        if (State.Extension == ".xaml")
        {
            _workspace.SemanticStateChanged += SemanticStateChanged;
            if (_resources is not null) _resources.Changed += SemanticStateChanged;
        }
        // XAML synchronization can change generated fields while this C# buffer
        // stays unchanged. Keep this separate from the XAML semantic event:
        // notifying the authoring XAML editor would cancel its own analysis.
        else if (State.Extension == ".cs")
        {
            _workspace.NameProjectionChanged += SemanticStateChanged;
            _workspace.CSharpModelChanged += CSharpModelChanged;
            _workspace.CSharpBodyChanged += CSharpBodyChanged;
            _workspace.ProjectDiagnosticsChanged += ProjectDiagnosticsChanged;
        }
        ContentChanged(this, EventArgs.Empty);
    }
    public DocumentState State { get; }
    /// <summary>The editor settings its surface follows; without any, the surface keeps its defaults.</summary>
    public EditorPreferences? Preferences { get; init; }
    /// <summary>The rendered view of the text, for the kinds of file that have one.</summary>
    public DocumentPreviewViewModel? Preview
    {
        get;
        init { field = value; if (value is not null) value.LineRequested += NavigateToLine; }
    }
    /// <summary>Where this editor and its surface record what a keystroke costs; without one nothing is recorded.</summary>
    public PerfMonitor? Performance { get; init; }
    /// <summary>
    /// Where the editor says that it shows this file, so that extensions can get at it.
    /// </summary>
    public IShownEditors? ShownEditors { get; init; }

    /// <summary>
    /// What extensions know about the code. Without it only WpfStudio's own languages have lists, hover cards and the like.
    /// </summary>
    public ICodeHelp? CodeHelp { get; init; }

    /// <summary>Experimental member ranking and line suggestions. It decides for itself whether it is on.</summary>
    public CodeAssistEngine? CodeAssist { get; init; }

    /// <summary>
    /// Whether a line can be suggested here, by WpfStudio or by an extension.
    /// </summary>
    public bool SuggestsLines => !IsReadOnly && (IsCodeAssistOn || CodeHelp?.SuggestsLines(State.Path) == true);
    private bool IsCodeAssistOn => CodeAssist is { SuggestsLines: true } && IsCSharp;
    public string Title => State.Title;
    public string ContentId => State.Path;
    public bool IsReadOnly => State.Path.Contains(System.IO.Path.Combine("WpfStudio", "GeneratedSources"), StringComparison.OrdinalIgnoreCase);
    public BulkObservableCollection<WorkspaceDiagnostic> Diagnostics { get; } = [];

    /// <summary>
    /// What extensions found in the file and know a place for. The Problems pane has it from them.
    /// </summary>
    public BulkObservableCollection<WorkspaceDiagnostic> OfferedDiagnostics { get; } = [];

    /// <summary>
    /// Everything that is underlined in the file.
    /// </summary>
    public IReadOnlyList<WorkspaceDiagnostic> AllDiagnostics => OfferedDiagnostics.Count == 0 ? Diagnostics : [.. Diagnostics, .. OfferedDiagnostics];

    /// <summary>False until the first analysis has answered, when <see cref="Diagnostics"/> is empty because nothing is known yet.</summary>
    public bool HasAnalyzed { get; private set; }
    public ObservableCollection<XamlQuickFix> QuickFixes { get; } = [];
    /// <summary>The shell computes a XAML quick fix's edits and opens the change review.</summary>
    public Func<EditorViewModel, XamlCodeAction, Task>? XamlCodeActionApplier { get; init; }
    public ObservableCollection<CSharpQuickAction> CodeActions { get; } = [];
    /// <summary>The shell computes the action's edits and opens the change review.</summary>
    public Func<EditorViewModel, CodeActionEntry, Task>? CSharpCodeActionApplier { get; init; }
    private long _codeActionsVersion = -1;
    public ObservableCollection<int> BreakpointLines { get; } = [];
    public ObservableCollection<BreakpointMarker> BreakpointMarkers { get; } = [];
    [RelayCommand] private void Action(EditorAction action) => ActionRequested?.Invoke(action);
    public event Action<EditorAction>? ActionRequested;
    /// <summary>Paired XAML, code-behind and view-model files shown in the editor context bar.</summary>
    public ObservableCollection<RelatedFile> RelatedFiles { get; } = [];
    [RelayCommand] private void OpenRelated(RelatedFile? file) { if (file != null) OpenRequested?.Invoke(file.Path); }
    public event Action<string>? OpenRequested;
    /// <summary>Folder breadcrumb relative to the workspace, e.g. "CounterApp › Views".</summary>
    [ObservableProperty] public partial string Location { get; set; } = "";
    public string FileName => State.Name;
    public bool IsViewModel => State.Name.EndsWith("ViewModel.cs", StringComparison.OrdinalIgnoreCase);
    public bool IsCSharp => State.Extension == ".cs";
    public bool IsXaml => State.Extension == ".xaml";
    public string IconKind => WpfStudio.App.Controls.FileIconKindConverter.KindFor(State.Path);
    /// <summary>Human-readable document kind for the context bar and status bar.</summary>
    public string KindLabel => State.Name switch
    {
        var name when name.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase) => "Code-behind",
        var name when name.EndsWith("ViewModel.cs", StringComparison.OrdinalIgnoreCase) => "View model",
        _ => FileType.Label
    };
    public string LanguageLabel => FileType.Language;
    /// <summary>What kind of file this is: its colours, folding, comments and preview.</summary>
    public FileType FileType => FileTypes.For(State.Path);

    /// <summary>
    /// An extension has made more types of files known, maybe this one.
    /// </summary>
    public void OnFileTypeChanged()
    {
        OnPropertyChanged(nameof(FileType));
        OnPropertyChanged(nameof(KindLabel));
        OnPropertyChanged(nameof(LanguageLabel));
    }

    public string EncodingLabel => State.Encoding.WebName.Equals("utf-8", StringComparison.OrdinalIgnoreCase) ? (State.Encoding.GetPreamble().Length > 0 ? "UTF-8 BOM" : "UTF-8") : State.Encoding.WebName.ToUpperInvariant();
    public event Action? ContextChanged;
    public int SelectionStart { get; private set; }
    public int SelectionLength { get; private set; }
    public string SelectedText => State.Content.Substring(Math.Clamp(SelectionStart, 0, State.Content.Length), Math.Clamp(SelectionLength, 0, State.Content.Length - Math.Clamp(SelectionStart, 0, State.Content.Length)));

    /// <summary>How much is selected, as the status bar says it beside the caret's place; empty when nothing is.</summary>
    [ObservableProperty]
    public partial string SelectionSize { get; private set; } = "";

    /// <param name="inBox">For a selected box, the characters inside it; the range reaches from its first to its last corner.</param>
    public void UpdateSelection(int start, int length, int? inBox = null)
    {
        if (SelectionStart != start || SelectionLength != length)
        {
            Interlocked.Increment(ref _selectionRevision);
            ClearQuickFixes();
        }
        SelectionStart = start; SelectionLength = length;
        SelectionSize = SizeOfSelection(inBox);
        ContextChanged?.Invoke();
    }

    /// <summary>A line break counts as one character, and a selection that ends with one does not reach into the next line.</summary>
    private string SizeOfSelection(int? inBox)
    {
        string text = State.Content;
        int start = Math.Clamp(SelectionStart, 0, text.Length);
        var selected = text.AsSpan(start, Math.Clamp(SelectionLength, 0, text.Length - start));
        if (selected.IsEmpty) return "";
        int lines = selected.Count('\n') + (selected[^1] == '\n' && inBox is null ? 0 : 1);
        int characters = inBox ?? selected.Length - selected.Count("\r\n");
        return lines == 1 ? $"({characters:N0} selected)" : $"({lines:N0} lines, {characters:N0} selected)";
    }

    internal long QuickFixContextRevision => Volatile.Read(ref _quickFixContextRevision);
    internal long SelectionRevision => Volatile.Read(ref _selectionRevision);
    public event Action<int>? BreakpointRequested;
    public event Action? NavigationRequested;
    public event Action<EditorSelection>? SelectionRequested;
    [ObservableProperty] public partial int ExecutionLine { get; set; } = -1;
    /// <summary>Semantic colouring and inline hints for <see cref="DecorationsVersion"/>; the editor maps them through later edits.</summary>
    public IReadOnlyList<SemanticSpan> SemanticSpans { get; private set; } = [];
    public IReadOnlyList<InlayHint> InlayHints { get; private set; } = [];
    public long DecorationsVersion { get; private set; } = -1;
    public event Action? DecorationsChanged;
    [ObservableProperty] public partial bool ShowInlayHints { get; set; } = true;
    /// <summary>Reference counts after declarations, including XAML uses; computed after typing pauses.</summary>
    public IReadOnlyList<CodeLensEntry> CodeLenses { get; private set; } = [];
    public long CodeLensVersion { get; private set; } = -1;
    /// <summary>What counting this file came to before, in this session or an earlier one; set by the shell.</summary>
    public ReferenceCountMemory? ReferenceCounts { get; init; }
    private IReadOnlyList<CodeLensEntry> _recalledLenses = [];
    private long _recalledVersion = -1;
    /// <summary>
    /// The lenses to show above this text: the ones counted for it or, before the first count, the ones it had when it was last
    /// open. Null while there are none for it.
    /// </summary>
    public IReadOnlyList<CodeLensEntry>? CurrentCodeLenses =>
        CodeLensVersion == State.Version ? CodeLenses : CodeLensVersion < 0 && _recalledVersion == State.Version ? _recalledLenses : null;
    /// <summary>Shows what is remembered about this text until the language services have counted it.</summary>
    public void RecallCodeLenses()
    {
        if (_disposed || !IsCSharp || CodeLensVersion >= 0 || _recalledVersion == State.Version) return;
        if (ReferenceCounts?.For(State.Path, State.Content) is not { } lenses) return;
        _recalledLenses = lenses;
        _recalledVersion = State.Version;
        CodeLensChanged?.Invoke();
    }
    public event Action? CodeLensChanged;
    public event Action<CodeLensEntry, int>? CodeLensRequested;
    public void RequestCodeLens(CodeLensEntry entry, int position) => CodeLensRequested?.Invoke(entry, position);
    /// <summary>What the test a lens is above did when it last ran; set by the shell, which keeps the results.</summary>
    public Func<CodeLensEntry, TestOutcome>? TestOutcomes { get; set; }
    /// <summary>Asks to run the test above which the lens is or, with true, to debug it.</summary>
    public event Action<CodeLensEntry, bool>? TestRequested;
    public void RequestTest(CodeLensEntry entry, bool debug) => TestRequested?.Invoke(entry, debug);
    /// <summary>Has the lenses say the outcomes again, if there are any above tests.</summary>
    public void RefreshTestOutcomes() { if ((CurrentCodeLenses ?? CodeLenses).Any(entry => entry.Test is not null)) CodeLensChanged?.Invoke(); }
    [ObservableProperty] public partial bool ShowCodeLens { get; set; } = true;
    /// <summary>Whether the open projects hold this file, or may once they have loaded; set by the shell. Only their files get lenses.</summary>
    public Func<bool>? IsInWorkspace { get; init; }
    /// <summary>
    /// Rows for this text are still to come. The editor leaves room for them when it first draws the file, rather than
    /// moving the code down once they arrive.
    /// </summary>
    public bool AwaitsCodeLens => IsCSharp && !IsReadOnly && CodeLensVersion != State.Version
        && (ShowCodeLens || ShowInlineBlame && (AwaitsBlame || BlameFailed || Blame.Count > 0)) && IsInWorkspace?.Invoke() == true;
    /// <summary>The last attempt to get the lenses failed. The next edit or change to the projects tries again.</summary>
    public bool CodeLensFailed { get; private set; }
    private void SetCodeLensFailed(bool failed)
    {
        // A failure is always announced: it may be the first answer since the projects loaded, and the rows may no longer be awaited.
        if (_disposed || !IsCSharp || !failed && !CodeLensFailed) return;
        CodeLensFailed = failed;
        if (CodeLensVersion != State.Version) CodeLensChanged?.Invoke();
    }
    // Lens rows also carry Git history, so declarations are still needed while blame is shown.
    partial void OnShowCodeLensChanged(bool value) => UpdateLensRows();
    private void UpdateLensRows()
    {
        if (ShowCodeLens || ShowInlineBlame) { if (CodeLensVersion != State.Version) ScheduleCodeLens(State.Version); }
        else { _codeLensWork.Cancel(); CodeLenses = []; CodeLensVersion = -1; }
        CodeLensChanged?.Invoke();
    }
    // Set by an analysis that may change the counts and cleared by the first to finish, so one cancelled by a diagnostics-only analysis still counts.
    private bool _codeLensDue;
    // Another file's method bodies changed since these counts, and they can use this file's symbols.
    private bool _countsBehind;
    private const int CodeLensRetries = 2;
    private void ScheduleCodeLens(long version, int attempt = 0)
    {
        _codeLensWork.Cancel();
        if (!IsCSharp || IsReadOnly || !(ShowCodeLens || ShowInlineBlame) || _disposed || !_workspace.IsConnected) return;
        SetCodeLensFailed(false);
        // Counting scans every XAML file, so wait for a pause in typing. The first counts have no typing before them to wait for.
        _codeLensWork.ScheduleBackgroundAsync(TimeSpan.FromMilliseconds(CodeLensVersion >= 0 ? 1500 : attempt == 0 ? 0 : 300), async token =>
        {
            CodeLensResult result;
            try { result = await _workspace.GetCodeLensAsync(new(State.Path, version), token); }
            // The worker turns requests away while it synchronizes buffers and XAML fields, and nothing else will ask again until the next edit.
            catch (Exception) when (!token.IsCancellationRequested)
            {
                _dispatcher.Post(() =>
                {
                    if (token.IsCancellationRequested || _disposed || version != State.Version) return;
                    if (attempt < CodeLensRetries) ScheduleCodeLens(version, attempt + 1);
                    else SetCodeLensFailed(true);
                });
                return;
            }
            await _dispatcher.InvokeAsync(() =>
            {
                if (!token.IsCancellationRequested && version == State.Version) ShowCounts(result);
            }, token);
        }).Forget(); // Optional: a failure leaves the previous lenses.
    }
    internal void ShowCounts(CodeLensResult result)
    {
        if (_disposed || result.Version != State.Version) return;
        CodeLenses = result.Entries; CodeLensVersion = result.Version;
        _recalledLenses = result.Entries;
        _recalledVersion = result.Version;
        ReferenceCounts?.Remember(State.Path, State.Content, result.Entries);
        CodeLensChanged?.Invoke();
    }
    /// <summary>Asks the editor to fold what is given, and to open the rest.</summary>
    public event Action<FoldScope>? FoldingRequested;
    public void Fold(FoldScope scope) => FoldingRequested?.Invoke(scope);
    [ObservableProperty] public partial string LanguageStatus { get; set; } = "";
    private const string LoadingStatus = "Loading language services…";
    private void NavigateToLine(int line)
    {
        var offset = 0;
        // The line breaks AvalonEdit counts: CR LF, LF or CR.
        for (var content = State.Content; line > 1 && content.AsSpan(offset).IndexOfAny('\r', '\n') is >= 0 and var end; line--)
            offset += end + (content[offset + end] == '\r' && offset + end + 1 < content.Length && content[offset + end + 1] == '\n' ? 2 : 1);
        Navigate(offset);
    }
    public void Navigate(int offset) { Preview?.RevealSource(); RestoreCaret(offset); }
    /// <summary>Puts the caret back where it was. Unlike <see cref="Navigate"/> it leaves a preview shown instead of the text as it is: nobody asked to see the place.</summary>
    public void RestoreCaret(int offset)
    {
        PlaceCaret(Math.Clamp(offset, 0, State.Content.Length));
        NavigationRequested?.Invoke();
    }
    /// <summary>
    /// Sets the caret with its line and column. The editor reports them too, but the one of a tab that has just been opened only
    /// attaches a moment later, and until then the status bar, F9 and the rest would go by the line the caret was in before.
    /// </summary>
    private void PlaceCaret(int offset)
    {
        var before = State.Content.AsSpan(0, offset);
        int line = 1, start = 0;
        // The line breaks AvalonEdit counts: CR LF, LF or CR.
        for (int at; (at = before[start..].IndexOfAny('\r', '\n')) >= 0; line++)
        {
            int next = start + at + 1;
            if (before[next - 1] == '\r' && next < State.Content.Length && State.Content[next] == '\n') next++;
            if (next > offset) break;
            start = next;
        }
        ReportCaret(line, offset - start + 1, offset);
    }
    public void RestoreSelection(int caret, int start, int length)
    {
        Preview?.RevealSource();
        start = Math.Clamp(start, 0, State.Content.Length);
        length = Math.Clamp(length, 0, State.Content.Length - start);
        caret = Math.Clamp(caret, 0, State.Content.Length);
        PlaceCaret(caret);
        UpdateSelection(start, length);
        SelectionRequested?.Invoke(new(caret, start, length));
    }
    public void ReportCaret(int line, int column, int offset) { State.CaretOffset = offset; State.CaretLine = line; State.CaretColumn = column; }
    /// <summary>The diagnostics covering an offset, most severe first, as many as the hover card has room for.</summary>
    public IReadOnlyList<WorkspaceDiagnostic> DiagnosticsAt(int offset) =>
    [
        .. AllDiagnostics
            .Where(problem => offset >= problem.Start && offset < problem.Start + Math.Max(1, problem.Length))
            .OrderBy(problem => problem.Severity switch { "Error" => 0, "Warning" => 1, _ => 2 })
            .Take(4)
    ];
    public void ToggleBreakpoint(int line) => BreakpointRequested?.Invoke(line);
    /// <summary>Asks the attached editor to expand a snippet at the caret, wrapping any selection the snippet supports.</summary>
    public event Action<WpfStudio.Core.Text.CodeSnippet>? SnippetRequested;
    public void InsertSnippet(WpfStudio.Core.Text.CodeSnippet snippet) => SnippetRequested?.Invoke(snippet);
    /// <summary>
    /// Set by the attached editor: writes a member snippet where a member belongs, adding the using it needs, and returns
    /// true. Without an editor on screen there is nowhere to edit a snippet's fields, and callers fall back to a reviewed edit.
    /// </summary>
    public Func<WpfStudio.Core.Text.CodeSnippet, string?, bool>? MemberSnippetInserter { get; set; }
    public bool InsertMember(WpfStudio.Core.Text.CodeSnippet snippet, string? requiredUsing = null) => !IsReadOnly && MemberSnippetInserter?.Invoke(snippet, requiredUsing) == true;
    /// <summary>
    /// Set by the attached editor: asks for a new name over the one at an offset, and answers null when it is to stay. Without an
    /// editor on screen the shell asks in a dialog.
    /// </summary>
    public Func<int, string, Task<RenameAnswer?>>? NamePrompter { get; set; }
    /// <summary>Asks the attached editor to select the next larger piece of syntax (true) or go back to the one before it (false).</summary>
    public event Action<bool>? SelectionResizeRequested;
    public void ResizeSelection(bool extend) => SelectionResizeRequested?.Invoke(extend);
    /// <summary>Set by the attached editor: runs a command of Edit > Lines and case. False when it had nothing to act on.</summary>
    public Func<WpfStudio.App.Controls.TextCommand, bool>? TextCommandRunner { get; set; }
    /// <summary>The view of this file that was used last, of the two a split tab has.</summary>
    internal WpfStudio.App.Controls.EditorSurface? LeadingEditor { get; set; }
    /// <summary>Where a second view of the file is shown in its tab.</summary>
    [ObservableProperty]
    public partial WpfStudio.App.Controls.SecondView SecondView { get; set; }
    /// <summary>The pieces of code or markup around a selection. Empty for other text, and while the worker cannot answer: words, brackets and lines still are there to select.</summary>
    internal async Task<IReadOnlyList<TextRange>> SelectionRangesAsync(int start, int length, CancellationToken token = default)
    {
        var text = State.Content;
        if (IsXaml) return XamlOutline.Around(text, start, length, token).Select(range => new TextRange(range.Start, range.Length)).ToArray();
        if (!IsCSharp || !_workspace.IsConnected) return [];
        try { return (await _workspace.GetSelectionRangesAsync(new(State.Path, text, start, length), token)).Select(range => new TextRange(range.Start, range.Length)).ToArray(); }
        catch (Exception) when (!token.IsCancellationRequested) { return []; }
    }
    /// <summary>The namespaces that a piece of this file's C# needs usings for elsewhere. None while the worker cannot tell.</summary>
    internal async Task<IReadOnlyList<string>> UsedNamespacesAsync(int start, int length, CancellationToken token = default)
    {
        if (!IsCSharp || !_workspace.IsConnected) return [];
        try
        {
            return await _workspace.GetUsedNamespacesAsync(new(State.Path, State.Content, start, length), token);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return [];
        }
    }
    /// <summary>Those of the namespaces that the code at an offset of this file has no using for.</summary>
    internal async Task<IReadOnlyList<string>> MissingUsingsAsync(int offset, IReadOnlyList<string> namespaces, CancellationToken token = default)
    {
        if (!IsCSharp || !_workspace.IsConnected) return [];
        try
        {
            return await _workspace.GetMissingUsingsAsync(new(State.Path, State.Content, offset, namespaces), token);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return [];
        }
    }
    /// <summary>The types and members, or the named elements and resources, this file declares; null when its language has none or the worker is needed and away.</summary>
    internal async Task<IReadOnlyList<OutlineEntry>?> OutlineAsync(CancellationToken token = default) =>
        IsXaml ? XamlOutline.Declarations(State.Content, token) : IsCSharp && _workspace.IsConnected ? await _workspace.GetOutlineAsync(new(State.Path, State.Content), token) : null;

    /// <summary>
    /// Moves the caret to the next or previous problem in this file, going round at the end. Suggestions are only visited
    /// once there is no error or warning left. False when the file has no problem at all.
    /// </summary>
    public bool GoToIssue(bool forward)
    {
        var issues = AllDiagnostics
            .Where(diagnostic => diagnostic.Start >= 0 && diagnostic.Start <= State.Content.Length)
            .OrderBy(issue => issue.Start)
            .ToArray();
        if (issues.Any(issue => issue.Severity is "Error" or "Warning")) issues = issues.Where(issue => issue.Severity is "Error" or "Warning").ToArray();
        if (issues.Length == 0) return false;
        int caret = State.CaretOffset;
        var next = forward ? issues.FirstOrDefault(issue => issue.Start > caret) ?? issues[0] : issues.LastOrDefault(issue => issue.Start < caret) ?? issues[^1];
        Navigate(next.Start);
        LanguageStatus = $"{next.Severity}{(next.Id.Length > 0 ? " " + next.Id : "")}: {next.Message}";
        return true;
    }
    private void ContentChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        // This runs for every character, inside the key press that typed it. Each part is timed by itself, so that a slow
        // keystroke can be put down to one of them.
        using (Performance?.Measure(PerfAreas.Edit, "text changed: context subscribers")) ContextChanged?.Invoke();
        using (Performance?.Measure(PerfAreas.Edit, "text changed: Git margin and blame")) OnGitContentChanged();
        using (Performance?.Measure(PerfAreas.Edit, "text changed: analysis start")) StartAnalysisAsync(debounce: true).Forget(ReportFault);
    }
    private void StatePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DocumentState.Title)) OnPropertyChanged(nameof(Title));
        if (args.PropertyName == nameof(DocumentState.CaretOffset))
        {
            Interlocked.Increment(ref _selectionRevision);
            ClearQuickFixes();
            ContextChanged?.Invoke();
        }
    }
    private void CSharpModelChanged(object? sender, string path)
    {
        if (!StringComparer.OrdinalIgnoreCase.Equals(System.IO.Path.GetFullPath(State.Path), path))
            SemanticStateChanged(sender, EventArgs.Empty);
    }
    // Another file's method bodies cannot affect this file's diagnostics, but they can use its symbols. Nothing shows
    // the counts until this tab does, so they wait for that rather than being counted again on every keystroke there.
    private void CSharpBodyChanged(object? sender, string path)
    {
        if (!StringComparer.OrdinalIgnoreCase.Equals(System.IO.Path.GetFullPath(State.Path), path)) _countsBehind = true;
    }
    /// <summary>Catches up on reference counts other files may have changed while this tab was in the background.</summary>
    public void RefreshCountsIfBehind()
    {
        // Counts for older text are on their way already, and will see those edits.
        if (!_countsBehind || CodeLensVersion != State.Version) return;
        _countsBehind = false;
        ScheduleCodeLens(State.Version);
    }
    private void SemanticStateChanged(object? sender, EventArgs e)
    {
        // Invalidate in-flight responses before the UI dispatcher processes the notification.
        Interlocked.Increment(ref _semanticRevision);
        _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                if (IsCSharp)
                {
                    Diagnostics.Clear();
                    LanguageStatus = _workspace.IsConnected ? "" : _workspace.IsLoading ? LoadingStatus : "Language service unavailable";
                }
                OnPropertyChanged(nameof(XamlContextRevision));
                // Nothing was typed that could still be going on, and whoever opened the file is waiting for its first results.
                StartAnalysisAsync(debounce: HasAnalyzed).Forget(ReportFault);
            }
        });
    }
    // Nothing semantic changed, so results replace in place and same-version observations stay valid.
    private void ProjectDiagnosticsChanged(object? sender, EventArgs e) =>
        _dispatcher.Post(() => { if (!_disposed) StartAnalysisAsync(debounce: false, countsChanged: false).Forget(ReportFault); });
    public Task RefreshAnalysisAsync(CancellationToken token = default) => StartAnalysisAsync(debounce: false, token);
    private Task StartAnalysisAsync(bool debounce, CancellationToken token = default, bool countsChanged = true)
    {
        if (_disposed) return Task.CompletedTask;
        if (countsChanged) _codeLensDue = true;
        // Not after an edit: the navigation bar waits for a pause in typing by itself.
        if (!debounce) CatchUpNavigation();
        if (State.Extension == ".xaml")
        {
            _analysisWork.Cancel();
            ClearQuickFixes();
            // Clearing an empty list still announces a change, and the shell rebuilds the whole Problems list on each one. Every open XAML
            // editor comes here on every keystroke in any of them, most with nothing to clear.
            if (Diagnostics.Count > 0) Diagnostics.Clear();
            LanguageStatus = _xamlContextUnavailable ?? (_workspace.IsConnected ? "" : _workspace.IsLoading ? LoadingStatus : "XAML binding analysis unavailable: open a workspace");
            if (_xamlContextUnavailable is not null) return Task.CompletedTask;
        }
        var text = State.Content;
        var version = State.Version;
        var semanticRevision = Volatile.Read(ref _semanticRevision);
        var resources = CaptureResources();
        return _analysisWork.RunAsync(debounce ? TimeSpan.FromMilliseconds(350) : TimeSpan.Zero,
            ct => AnalyzeAsync(text, version, semanticRevision, resources, ct), token);
    }
    private XamlResourceSnapshot CaptureResources() => _resources?.Capture() ?? new(0, []);
    private bool IsCurrentAnalysis(long version, long semanticRevision, long resourceGeneration, CancellationToken token) =>
        !_disposed && !token.IsCancellationRequested && version == State.Version && semanticRevision == Volatile.Read(ref _semanticRevision)
        && (!IsXaml || _resources?.IsCurrent(resourceGeneration) != false);
    private async Task AnalyzeAsync(string text, long version, long semanticRevision, XamlResourceSnapshot resources, CancellationToken token)
    {
        // An analysis that was overtaken says nothing about the lenses: the one that overtook it is still to bring them.
        void PostNoCodeLens() => _dispatcher.Post(() => { if (IsCurrentAnalysis(version, semanticRevision, resources.Generation, token)) SetCodeLensFailed(true); });
        try
        {
            if (!_workspace.IsConnected)
            {
                // While the projects load the rows stay reserved: the end of the load starts the analysis that fills them.
                if (!_workspace.IsLoading) PostNoCodeLens();
                return;
            }
            if (!IsCurrentAnalysis(version, semanticRevision, resources.Generation, token)) return;
            IReadOnlyList<WorkspaceDiagnostic> diagnostics;
            EditorDecorationsResult? decorations = null;
            string? status = null;
            if (State.Extension == ".xaml")
            {
                var synchronized = await _workspace.UpdateDocumentAsync(new(State.Path, text, version, Analyze: false), token);
                // Unowned XAML has no persistent worker buffer, but analysis
                // still explains its unavailable/standalone project context.
                if (synchronized.Version != version || !IsCurrentAnalysis(version, semanticRevision, resources.Generation, token)) return;
                var result = await _workspace.AnalyzeXamlAsync(new(State.Path, text, version, XamlProjectPath, resources.Overlays), token);
                if (result.Version != version) return;
                diagnostics = result.Accepted ? result.Diagnostics.Select(diagnostic => diagnostic with
                    { ProjectPath = XamlProjectPath, ProjectName = XamlProject?.Name }).ToArray() : [];
                status = result.Status;
            }
            else if (State.Extension == ".cs")
            {
                var result = await _workspace.UpdateDocumentAsync(new(State.Path, text, version), token);
                if (!result.Accepted) PostNoCodeLens(); // The file is in none of the projects.
                if (!result.Accepted || result.Version != version) return;
                diagnostics = result.Diagnostics;
                // Colouring and hints are optional and refresh with the next analysis; diagnostics apply regardless.
                try { decorations = await _workspace.GetEditorDecorationsAsync(new(State.Path, version), token); }
                catch (Exception ex) when (ex is not OperationCanceledException) { decorations = null; }
            }
            else return;
            await _dispatcher.InvokeAsync(() =>
            {
                if (!IsCurrentAnalysis(version, semanticRevision, resources.Generation, token) || !_workspace.IsConnected) return;
                HasAnalyzed = true;
                // One notification: the shell rebuilds the whole Problems list on each change to this collection.
                Diagnostics.ReplaceAll(diagnostics);
                LanguageStatus = status ?? ""; // Counts are shown by the status bar's error and warning summary.
                if (decorations is { } current && current.Version == version)
                {
                    SemanticSpans = current.Spans; InlayHints = current.Hints; DecorationsVersion = version;
                    DecorationsChanged?.Invoke();
                }
                if (IsCSharp && _codeLensDue) { _codeLensDue = false; ScheduleCodeLens(version); }
            }, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (!IsCurrentAnalysis(version, semanticRevision, resources.Generation, token)) return;
                if (State.Extension == ".xaml") Diagnostics.Clear();
                LanguageStatus = "Language service unavailable";
                SetCodeLensFailed(true);
                _report(ex.Message);
            }, CancellationToken.None);
        }
    }
    public async Task SyncAsync(CancellationToken token = default)
    {
        if ((IsCSharp || IsXaml) && _workspace.IsConnected && !IsReadOnly)
            await _workspace.UpdateDocumentAsync(new(State.Path, State.Content, State.Version, Analyze: false), token);
    }
    public async Task<CompletionResult> CompleteAsync(int offset, CancellationToken token = default)
    {
        if (State.Extension == ".xaml")
        {
            var version = State.Version;
            if (_xamlContextUnavailable is not null) return new(version, Math.Clamp(offset, 0, State.Content.Length), 0, []);
            var text = State.Content;
            var semanticRevision = Volatile.Read(ref _semanticRevision);
            var resources = CaptureResources();
            offset = Math.Clamp(offset, 0, text.Length);
            if (_workspace.IsConnected)
            {
                try
                {
                    var result = await _workspace.GetXamlCompletionsAsync(new(State.Path, text, offset, version, XamlProjectPath, resources.Overlays), token);
                    if (!IsCurrentAnalysis(version, semanticRevision, resources.Generation, token)) return new(version, offset, 0, []);
                    if (result.Available && result.Completion is { } completion && completion.Version == version) return completion;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { _report(ex.Message); }
            }
            token.ThrowIfCancellationRequested();
            if (!IsCurrentAnalysis(version, semanticRevision, resources.Generation, token)) return new(version, offset, 0, []);
            return await Task.Run(() => _xaml.Complete(State.Path, text, offset, version), token);
        }
        if (State.Extension != ".cs" || !_workspace.IsConnected) return new(State.Version, offset, 0, []);
        await SyncAsync(token);
        string content = State.Content;
        var completions = await _workspace.GetCompletionsAsync(new(State.Path, offset, State.Version), token);
        return CodeAssist is { } assist ? await assist.RankCompletionsAsync(content, completions, token) : completions;
    }
    /// <summary>
    /// How the line being typed could go on. Extensions are asked first, because the user has chosen them for it.
    /// </summary>
    public async Task<string?> SuggestLineAsync(int offset, CancellationToken token = default)
    {
        if (!SuggestsLines)
        {
            return null;
        }

        var text = State.Content;
        if (CodeHelp is { } help && await help.SuggestLineAsync(new LineBeingTyped(State.Path, text, offset), token) is { } suggestion)
        {
            return suggestion;
        }

        return CodeAssist is { } assist && IsCodeAssistOn ? await assist.SuggestLineAsync(text, offset, token) : null;
    }
    public async Task<TextEdit?> CompletionEditAsync(CompletionEntry entry, long version, CancellationToken token = default)
    {
        if (State.Extension != ".cs") return null;
        return await _workspace.GetCompletionEditAsync(new(State.Path, version, entry.Id), token);
    }
    public async Task<QuickInfoResult?> CompletionDetailsAsync(CompletionEntry entry, long version, CancellationToken token = default)
    {
        if (State.Extension != ".cs" || !_workspace.IsConnected) return null;
        return await _workspace.GetCompletionDetailsAsync(new(State.Path, version, entry.Id), token);
    }
    /// <summary>The overloads of the call the offset is in, with the argument being typed; null outside a call, or when the answer is for older text.</summary>
    public async Task<SignatureHelpResult?> SignatureHelpAsync(int offset, CancellationToken token = default)
    {
        if (State.Extension != ".cs" || IsReadOnly || _disposed || !_workspace.IsConnected) return null;
        await SyncAsync(token);
        long version = State.Version;
        var result = await _workspace.GetSignatureHelpAsync(new(State.Path, Math.Clamp(offset, 0, State.Content.Length), version), token);
        return result.Version == version && version == State.Version && result.Signatures.Count > 0 ? result : null;
    }
    /// <summary>Evaluates an expression while the debugger is paused; set by the shell. Returns null when unavailable.</summary>
    public Func<string, CancellationToken, Task<string?>>? DataTipEvaluator { get; set; }
    /// <summary>The expression a DataTip or Add watch would use at <paramref name="offset"/>: the selection when it contains the offset, else the hovered member chain.</summary>
    public string? DebugExpressionAt(int offset)
    {
        if (!IsCSharp) return null;
        if (SelectionLength is > 0 and <= 200 && offset >= SelectionStart && offset <= SelectionStart + SelectionLength && !SelectedText.Contains('\n'))
            return SelectedText.Trim() is { Length: > 0 } selected ? selected : null;
        return WpfStudio.Core.Text.DebugExpressionLocator.Find(State.Content, offset)?.Expression;
    }
    /// <summary>Evaluates an expression while paused, as a value whose members can be opened; set by the shell. Preferred to <see cref="DataTipEvaluator"/> when set.</summary>
    public Func<string, CancellationToken, Task<WpfStudio.Runtime.Debugging.DebugVariableViewModel?>>? DataTipValueEvaluator { get; set; }
    /// <summary>Adds an expression to the debugger's watches, from a data tip; set by the shell.</summary>
    public Func<string, Task>? DataTipWatch { get; set; }

    /// <summary>Keeps an expression's value shown on a 1-based line, or takes it off, from a data tip; set by the shell. Answers whether it is kept now.</summary>
    public Func<string, int, Task<bool>>? DataTipPin { get; set; }

    /// <summary>Whether an expression's value is kept on a 1-based line; set by the shell.</summary>
    public Func<string, int, bool>? IsValuePinned { get; set; }

    public async Task<WpfStudio.Runtime.Debugging.DebugVariableViewModel?> DataTipValueAsync(int offset, CancellationToken token = default)
    {
        if (DataTipValueEvaluator is not { } evaluate || DebugExpressionAt(offset) is not { } expression) return null;
        return await evaluate(expression, token);
    }
    public async Task<string?> DataTipAsync(int offset, CancellationToken token = default)
    {
        if (DataTipEvaluator is not { } evaluate || DebugExpressionAt(offset) is not { } expression) return null;
        return await evaluate(expression, token);
    }
    /// <summary>Set by the attached editor, so tidying edits keep the caret, selection and undo history; false when it cannot apply them.</summary>
    public Func<IReadOnlyList<WpfStudio.Core.Text.TextReplacement>, bool>? ApplyReplacements { get; set; }
    /// <summary>Trims trailing whitespace and adds a final line break, as the settings ask, before an explicit save.</summary>
    public void TidyForSave(bool trimTrailingWhitespace, bool ensureFinalNewline)
    {
        if (IsReadOnly || !(trimTrailingWhitespace || ensureFinalNewline)) return;
        var edits = WpfStudio.Core.Text.WhitespaceCleanup.Edits(State.Content, State.Extension, trimTrailingWhitespace, ensureFinalNewline);
        if (edits.Count == 0) return;
        if (ApplyReplacements?.Invoke(edits) != true) State.Content = WpfStudio.Core.Text.WhitespaceCleanup.Apply(State.Content, edits);
    }
    /// <summary>Hovering code shows its signature and documentation; diagnostics and debugger values show either way.</summary>
    [ObservableProperty] public partial bool ShowQuickInfo { get; set; } = true;
    public async Task<QuickInfoResult?> QuickInfoAsync(int offset, CancellationToken token = default)
    {
        if (!IsCSharp || IsReadOnly || _disposed || !_workspace.IsConnected) return null;
        await SyncAsync(token);
        var version = State.Version;
        var result = await _workspace.GetQuickInfoAsync(new(State.Path, Math.Clamp(offset, 0, State.Content.Length), version), token);
        return result is not null && result.Version == version && version == State.Version ? result : null;
    }
    /// <summary>
    /// What to change to format the statement or block that the character before an offset has completed. Text typed after it meanwhile
    /// changes nothing about that, so a question that it has overtaken is asked again.
    /// </summary>
    public async Task<IReadOnlyList<TextEdit>> FormatTypedAsync(int offset, CancellationToken token = default)
    {
        if (!IsCSharp || IsReadOnly || _disposed || !_workspace.IsConnected) return [];
        for (int attempt = 0; attempt < 5; attempt++)
        {
            var version = State.Version;
            try
            {
                await SyncAsync(token);
                return await _workspace.FormatTypedAsync(new(State.Path, offset, version), token);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A file outside the loaded projects stays as it was typed.
                if (version == State.Version || _disposed) return [];
            }
        }
        return [];
    }
    /// <summary>Where the C# symbol at an offset is used in this file; nothing when no symbol is named there, or the text has changed meanwhile.</summary>
    public async Task<IReadOnlyList<SymbolUse>> SymbolUsesAsync(int offset, CancellationToken token = default)
    {
        if (!IsCSharp || IsReadOnly || _disposed || !_workspace.IsConnected) return [];
        await SyncAsync(token);
        var version = State.Version;
        var result = await _workspace.GetSymbolUsesAsync(new(State.Path, Math.Clamp(offset, 0, State.Content.Length), version), token);
        return result is not null && result.Version == version && version == State.Version ? result.Uses : [];
    }
    public async Task<XamlHoverInfo?> HoverAsync(int offset, CancellationToken token = default)
    {
        if (!IsXaml || _disposed || !_workspace.IsConnected || _xamlContextUnavailable is not null) return null;
        long version = State.Version, revision = Volatile.Read(ref _semanticRevision);
        var resources = CaptureResources();
        var request = new XamlCompletionRequest(State.Path, State.Content, Math.Clamp(offset, 0, State.Content.Length), version, XamlProjectPath, resources.Overlays);
        var result = await _workspace.GetXamlHoverAsync(request, token);
        return IsCurrentAnalysis(version, revision, resources.Generation, token) && _workspace.IsConnected ? result : null;
    }
    public async Task RefreshQuickFixesAsync(int offset, CancellationToken token = default)
    {
        ClearQuickFixes();
        if (IsCSharp) { await RefreshCSharpActionsAsync(offset, token); return; }
        if (!IsXaml || IsReadOnly || _disposed || !_workspace.IsConnected || _xamlContextUnavailable is not null) return;
        _quickFixRequest = CancellationTokenSource.CreateLinkedTokenSource(token);
        token = _quickFixRequest.Token;
        long version = State.Version, revision = Volatile.Read(ref _semanticRevision);
        var resources = CaptureResources();
        int caret = State.CaretOffset;
        long selectionRevision = QuickFixContextRevision;
        try
        {
            var document = new XamlCompletionRequest(State.Path, State.Content, Math.Clamp(offset, 0, State.Content.Length), version, XamlProjectPath, resources.Overlays);
            var refactoringRequest = XamlRefactoringRequestAt(document, offset);
            var refactorings = FetchXamlRefactoringsAsync(refactoringRequest, token);
            var actions = await _workspace.GetXamlCodeActionsAsync(document, token);
            var offers = await refactorings;
            await _dispatcher.InvokeAsync(() =>
            {
                if (!IsCurrentAnalysis(version, revision, resources.Generation, token) || !_workspace.IsConnected || caret != State.CaretOffset || selectionRevision != QuickFixContextRevision) return;
                _quickFixRevision = revision;
                _quickFixResourceGeneration = resources.Generation;
                foreach (var action in actions.Where(action => action.Edit.Version == version && action.Edit.Path.Equals(State.Path, StringComparison.OrdinalIgnoreCase)))
                    QuickFixes.Add(new(action, ApplyCodeActionCommand));
                ShowXamlRefactorings(refactoringRequest, offers);
            }, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (IsCurrentAnalysis(version, revision, resources.Generation, token)) LanguageStatus = "Quick fixes unavailable";
            _report(ex.Message);
        }
    }
    /// <summary>Lists Roslyn fixes and refactorings for the selection when it contains <paramref name="offset"/>, else for the caret.</summary>
    private async Task RefreshCSharpActionsAsync(int offset, CancellationToken token)
    {
        if (IsReadOnly || _disposed || !_workspace.IsConnected) return;
        _quickFixRequest = CancellationTokenSource.CreateLinkedTokenSource(token);
        token = _quickFixRequest.Token;
        long contextRevision = QuickFixContextRevision;
        int start = Math.Clamp(offset, 0, State.Content.Length), length = 0;
        if (SelectionLength > 0 && offset >= SelectionStart && offset <= SelectionStart + SelectionLength) { start = SelectionStart; length = SelectionLength; }
        try
        {
            await SyncAsync(token);
            long version = State.Version;
            var memberRefactorings = FetchMemberRefactoringsAsync(Math.Clamp(offset, 0, State.Content.Length), version, token);
            var result = await _workspace.GetCodeActionsAsync(new(State.Path, start, length, version), token);
            var members = await memberRefactorings;
            await _dispatcher.InvokeAsync(() =>
            {
                if (_disposed || token.IsCancellationRequested || version != State.Version || result.Version != version || contextRevision != QuickFixContextRevision) return;
                _codeActionsVersion = version;
                foreach (var action in result.Actions) CodeActions.Add(new(action, ApplyCSharpCodeActionCommand));
                ShowMemberRefactorings(members);
            }, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LanguageStatus = "Quick actions unavailable";
            _report(ex.Message);
        }
    }
    [RelayCommand] private async Task ApplyCSharpCodeActionAsync(CodeActionEntry? action)
    {
        if (action is null || _disposed || IsReadOnly || !_workspace.IsConnected || _codeActionsVersion != State.Version
            || !CodeActions.Any(item => ReferenceEquals(item.Action, action)))
        {
            ClearQuickFixes();
            LanguageStatus = "The document changed. Press Ctrl+. again.";
            return;
        }
        try { if (CSharpCodeActionApplier is { } apply) await apply(this, action); }
        catch (Exception ex) { LanguageStatus = ex.Message; _report(ex.Message); }
        finally { ClearQuickFixes(); }
    }
    [RelayCommand] private async Task ApplyCodeActionAsync(XamlCodeAction? action)
    {
        if (action is null || _disposed || IsReadOnly || !_workspace.IsConnected ||
            !action.Edit.Path.Equals(State.Path, StringComparison.OrdinalIgnoreCase) ||
            action.Edit.Version != State.Version || _quickFixRevision != Volatile.Read(ref _semanticRevision) ||
            _resources?.IsCurrent(_quickFixResourceGeneration) == false ||
            !QuickFixes.Any(item => ReferenceEquals(item.Action, action)))
        {
            ClearQuickFixes();
            LanguageStatus = "The document or its types changed. Request quick fixes again.";
            return;
        }
        try
        {
            if (XamlCodeActionApplier is { } apply) await apply(this, action);
        }
        catch (Exception ex) { LanguageStatus = ex.Message; _report(ex.Message); }
        finally { ClearQuickFixes(); }
    }
    private void ClearQuickFixes()
    {
        Interlocked.Increment(ref _quickFixContextRevision);
        _quickFixRequest?.Cancel();
        _quickFixRequest?.Dispose();
        _quickFixRequest = null;
        QuickFixes.Clear();
        XamlRefactorings.Clear();
        CodeActions.Clear();
        _codeActionsVersion = -1;
    }
    /// <summary>For a request nobody awaits: shows its fault on the status line and in the output. Safe on any thread.</summary>
    public void ReportFault(Exception fault) => _dispatcher.Post(() => { if (!_disposed) LanguageStatus = fault.Message; _report(fault.Message); });
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Preview?.Dispose();
        State.ContentChanged -= ContentChanged;
        State.PropertyChanged -= StatePropertyChanged;
        _workspace.SemanticStateChanged -= SemanticStateChanged;
        _workspace.NameProjectionChanged -= SemanticStateChanged;
        _workspace.CSharpModelChanged -= CSharpModelChanged;
        _workspace.CSharpBodyChanged -= CSharpBodyChanged;
        _workspace.ProjectDiagnosticsChanged -= ProjectDiagnosticsChanged;
        if (_resources is not null) _resources.Changed -= SemanticStateChanged;
        _lifetime.Cancel();
        ClearQuickFixes();
        DisposeGit();
        _codeLensWork.Dispose();
        _analysisWork.Dispose();
        _lifetime.Dispose();
    }
}
