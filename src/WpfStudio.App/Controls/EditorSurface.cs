using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Search;
using WpfStudio.App.Controls.Editor.Grammars;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Controls.Editor.Documentation;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Git;
using WpfStudio.Extensibility.Languages;

[assembly: InternalsVisibleTo("WpfStudio.Shell.Tests")]
[assembly: InternalsVisibleTo("WpfStudio.App.Tests")]

namespace WpfStudio.App.Controls;

/// <summary>Presentation adapter for AvalonEdit: keeps the buffer, caret and decorations in step with the view model and hosts the editor's collaborators.</summary>
public sealed partial class EditorSurface : CodeEditor
{
    private static readonly ConditionalWeakTable<DocumentState, TextDocument> Buffers = new();
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(nameof(ViewModel), typeof(EditorViewModel), typeof(EditorSurface), new PropertyMetadata(null, Changed));
    private EditorViewModel? _attached;
    private bool _syncing;
    /// <summary>The text of the view model is being put in the editor, not typed.</summary>
    internal bool IsSyncing => _syncing;
    private readonly DebugMargin _margin;
    private readonly BookmarkMargin _bookmarkMargin;
    private readonly DiagnosticRenderer _diagnostics;
    private readonly SemanticColorizer _semantic = new();
    private readonly InlayHintGenerator _hints;
    private readonly EditorAnnotations _annotations;
    private readonly EditorFolding _folding;
    private readonly EditorDocumentation _documentation;
    private readonly EditorHover _hover;
    private readonly EditorCompletion _completion;
    private readonly EditorSignatureHelp _signature;
    private readonly SearchPanel _search;
    private readonly EditorLineSuggestion _lineSuggestion;
    private readonly EditorGuests _guests;
    private TextDocument? _trackedDocument;
    private Window? _window;
    public EditorSurface()
    {
        FontFamily = new FontFamily("Cascadia Code, Consolas"); FontSize = 13; ShowLineNumbers = true;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto; VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Options.ConvertTabsToSpaces = true; Options.IndentationSize = 4; Options.HighlightCurrentLine = true;
        Options.EnableHyperlinks = false; Options.EnableEmailHyperlinks = false;
        Padding = new Thickness(0, 6, 8, 8);
        // Theme-aware editor chrome: current line, selection and a quiet gutter without the dotted rule.
        _ = new CurrentLineRenderer(this);
        foreach (var rule in TextArea.LeftMargins.OfType<System.Windows.Shapes.Line>().ToArray()) rule.Visibility = Visibility.Collapsed;
        foreach (var numbers in TextArea.LeftMargins.OfType<LineNumberMargin>()) numbers.Margin = new Thickness(6, 0, 14, 0);
        _search = EditorFind.Install(TextArea, Report);
        EditorReplace.Attach(_search, TextArea, () => !IsReadOnly, Report);
        _margin = new DebugMargin(this); TextArea.LeftMargins.Insert(0, _margin);
        CoverageMargin.Install(this);
        LightBulbMargin.Install(this);
        _bookmarkMargin = new BookmarkMargin(this); TextArea.LeftMargins.Insert(0, _bookmarkMargin);
        _diagnostics = new DiagnosticRenderer(this); TextArea.TextView.BackgroundRenderers.Add(_diagnostics);
        TextArea.TextView.LineTransformers.Add(_semantic);
        Brackets = new BracketColorizer(this);
        Spelling = new SpellingRenderer(this);
        TextArea.TextView.LineTransformers.Add(Brackets);
        TextArea.TextView.LineTransformers.Add(new TaskWordColorizer(this));
        _hints = new InlayHintGenerator(this); TextArea.TextView.ElementGenerators.Add(_hints);
        WpfStudio.App.Features.XamlColours.XamlColourAdorner.Install(this);
        _annotations = new EditorAnnotations(this);
        InitializePreferenceChrome();
        _folding = new EditorFolding(this);
        GitBlameLineView.Install(this);
        DebugInlineView.Install(this);
        Problems = new ProblemLineNotes(this);
        _hover = new EditorHover(this);
        _typing = new EditorTyping(this);
        _signature = new EditorSignatureHelp(this);
        Renaming = new RenameBox(this);
        _completion = new EditorCompletion(this, _typing, _signature);
        _lineSuggestion = new EditorLineSuggestion(this, () => _completion.IsWindowOpen || _completion.IsPending); TextArea.TextView.ElementGenerators.Add(_lineSuggestion);
        _ = new LinkedTags(this);
        _documentation = new EditorDocumentation(this);
        _guests = new EditorGuests(this);
        TextChanged += OnEditorTextChanged;
        TextArea.Caret.PositionChanged += (_, _) => { _lineSuggestion.OnCaretMoved(); if (ViewModel is { } vm && !_syncing && Leads) vm.ReportCaret(TextArea.Caret.Line, TextArea.Caret.Column, CaretOffset); };
        TextArea.TextEntered += _completion.OnTextEntered;
        TextArea.SelectionChanged += (_, _) =>
        {
            if (Leads) ViewModel?.UpdateSelection(SelectionStart, SelectionLength, (TextArea.Selection as RectangleSelection)?.Length);
        };
        TextArea.GotKeyboardFocus += (_, _) => TakeLead();
        PreviewMouseRightButtonDown += (_, e) =>
        {
            if (SelectionLength == 0 && GetPositionFromPoint(e.GetPosition(this)) is { } position) CaretOffset = Document.GetOffset(position.Location);
        };
        TextArea.TextEntering += _completion.OnTextEntering;
        CommandManager.AddPreviewExecutedHandler(TextArea, _completion.OnPreviewExecuted);
        InitializeEditing();
        MultiCaretLayer.Install(this);
        SelectionRenderer.Install(this);
        PreviewMouseDown += (_, _) => { _completion.CancelPending(); _hover.Cancel(); };
        LostKeyboardFocus += (_, _) => { _completion.CancelPending(); _lineSuggestion.Cancel(); _signature.Close(); };
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += (_, _) =>
        {
            ObservePreferences(true);
            Attach();
            _guests.Show(ViewModel);
            // An owned popup stays above other applications unless it is closed with its window.
            AttachWindow();
        };
        Unloaded += (_, _) => { Detach(); ObservePreferences(false); DetachWindow(); };
        MouseHover += _hover.OnMouseHover;
        MouseHoverStopped += _hover.OnMouseHoverStopped;
        PreviewMouseWheel += (_, _) => _hover.Cancel();
        ContextMenuOpening += (_, _) => { if (ViewModel is { } vm) vm.RefreshQuickFixesAsync(CaretOffset).Forget(vm.ReportFault); };
        InitializeStickyScroll();
    }
    private void Report(string status)
    {
        if (status.Length > 0 && ViewModel is { } vm) vm.LanguageStatus = status;
    }

    public EditorViewModel? ViewModel { get => (EditorViewModel?)GetValue(ViewModelProperty); set => SetValue(ViewModelProperty, value); }
    /// <summary>The model this control is attached to. It differs from <see cref="ViewModel"/> while a change of tab is under way.</summary>
    internal EditorViewModel? AttachedModel => _attached;
    internal BracketColorizer Brackets { get; }
    internal SpellingRenderer Spelling { get; }
    /// <summary>The problems of the file where they are in the text now.</summary>
    internal ProblemLineNotes Problems { get; }
    /// <summary>The box that asks for a symbol's new name over the name itself.</summary>
    internal RenameBox Renaming { get; }
    internal EditorLineSuggestion LineSuggestion => _lineSuggestion;
    /// <summary>
    /// The documentation comments, hidden or not.
    /// </summary>
    internal EditorDocumentation Documentation => _documentation;
    internal Task CommitCompletionAsync(Func<CancellationToken, Task<(long Version, TextEdit Edit)>> resolve, string? punctuation = null) => _completion.CommitAsync(resolve, punctuation);
    internal void CancelCompletion() { _completion.CancelPending(); _completion.CancelRequest(); _completion.CloseWindow(); }
    internal BlameHistoryCard? CreateHistoryCard(string name, int first, int last, BlameHistory history) => _annotations.CreateHistoryCard(name, first, last, history);
    internal LineChangeCard CreateChangeCard(LineChange change) => _annotations.CreateChangeCard(change);
    internal bool IsHistoryPopupOpen => _annotations.IsHistoryOpen;
    internal EditorSignatureHelp SignatureHelp => _signature;

    /// <summary>
    /// The list of what could be typed.
    /// </summary>
    internal EditorCompletion Completion => _completion;

    /// <summary>
    /// The parts that can be folded.
    /// </summary>
    internal EditorFolding Folding => _folding;
    internal SearchPanel FindPanel => _search;
    internal void CloseAnnotationPopups() => _annotations.ClosePopups();

    /// <summary>
    /// An extension would say something else about the declarations.
    /// </summary>
    internal void OnLensesOffered() => _annotations.AskExtensions();

    private static void Changed(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        var surface = (EditorSurface)owner;
        surface.Attach();
        // One that isn't on the screen yet has no panel around it.
        surface._guests.Show(surface.IsLoaded ? surface.ViewModel : null);
        if (surface.IsLoaded) surface.ObservePreferences(true);
    }
    private void Attach()
    {
        if (ReferenceEquals(_attached, ViewModel)) return;
        Detach(); if (ViewModel == null) return; _attached = ViewModel;
        _syncing = true;
        Document = Buffers.GetValue(ViewModel.State, s => new TextDocument(s.Content));
        SyncText();
        SyntaxHighlighting = SyntaxHighlightingSelector.For(ViewModel.State.Path);
        IsReadOnly = ViewModel.IsReadOnly;
        ViewModel.State.PropertyChanged += StateChanged; ViewModel.PropertyChanged += ModelChanged;
        ViewModel.NavigationRequested += Navigate;
        ViewModel.Diagnostics.CollectionChanged += DiagnosticsChanged;
        ViewModel.OfferedDiagnostics.CollectionChanged += DiagnosticsChanged;
        ViewModel.BreakpointLines.CollectionChanged += BreakpointsChanged;
        ViewModel.SelectionRequested += RestoreSelection;
        ViewModel.BreakpointMarkers.CollectionChanged += BreakpointsChanged;
        ViewModel.SnippetRequested += InsertRequestedSnippet;
        ViewModel.SelectionResizeRequested += ResizeSelection;
        ViewModel.DecorationsChanged += ApplyDecorations;
        ViewModel.FoldingRequested += _folding.Fold;
        ViewModel.GitChanged += _annotations.OnGitChanged; ViewModel.GitChanged += RaiseMarkersChanged;
        ViewModel.CodeLensChanged += _annotations.ApplyCodeLens;
        AttachEditorConfig(ViewModel);
        // The first view of a file leads from the start, a second one once it is used.
        if (!IsSecondView || ViewModel.LeadingEditor is null) TakeLead();
        _trackedDocument = Document; Document.Changed += OnDocumentChanged;
        _hints.Enabled = ViewModel.ShowInlayHints;
        ApplyDecorations();
        _folding.Install();
        _documentation.ApplyPreferences();
        Brackets.Update();
        Spelling.Update();
        Problems.Set(ViewModel.AllDiagnostics);
        _annotations.UpdateChangeMargin(); _annotations.ReserveCodeLens();
        Uses.Reset();
        _guides.Refresh();
        _syncing = false; ShowCaret(focus: Leads);
        _bookmarkMargin.Refresh();
        RaiseMarkersChanged();
    }
    private void Detach()
    {
        _hover.Cancel();
        _signature.Close();
        Renaming.Cancel();
        _annotations.ClosePopups();
        _lineSuggestion.Cancel();
        _completion.CancelPending();
        _completion.CloseWindow(); _completion.CancelRequest();
        if (_attached != null)
        {
            _attached.State.PropertyChanged -= StateChanged; _attached.PropertyChanged -= ModelChanged;
            _attached.NavigationRequested -= Navigate;
            _attached.Diagnostics.CollectionChanged -= DiagnosticsChanged;
            _attached.OfferedDiagnostics.CollectionChanged -= DiagnosticsChanged;
            _attached.BreakpointLines.CollectionChanged -= BreakpointsChanged;
            _attached.SelectionRequested -= RestoreSelection;
            _attached.BreakpointMarkers.CollectionChanged -= BreakpointsChanged;
            _attached.SnippetRequested -= InsertRequestedSnippet;
            _attached.SelectionResizeRequested -= ResizeSelection;
            if (_attached.TextCommandRunner == RunTextCommand) _attached.TextCommandRunner = null;
            _attached.DecorationsChanged -= ApplyDecorations;
            _attached.FoldingRequested -= _folding.Fold;
            _attached.GitChanged -= _annotations.OnGitChanged; _attached.GitChanged -= RaiseMarkersChanged;
            _attached.CodeLensChanged -= _annotations.ApplyCodeLens;
            if (_attached.ApplyReplacements == ApplyReplacements) _attached.ApplyReplacements = null;
            DetachEditorConfig(_attached);
            if (_attached.MemberSnippetInserter == InsertRequestedMember) _attached.MemberSnippetInserter = null;
            if (_attached.NamePrompter == Renaming.AskAsync) _attached.NamePrompter = null;
            if (Leads) _attached.LeadingEditor = null;
            _documentation.Uninstall(_attached.State);
            _folding.Uninstall(_attached.State);
        }
        if (_trackedDocument != null) { _trackedDocument.Changed -= OnDocumentChanged; _trackedDocument = null; }
        _semantic.Clear(); _hints.Clear(); _annotations.ClearCodeLens();
        Brackets.Clear();
        Spelling.Clear();
        Problems.Set([]);
        _attached = null;
    }
    private void StateChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(DocumentState.Content)) return;
        _hover.Cancel();
        if (!_syncing) { _lineSuggestion.Cancel(); SyncText(); }
    }
    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(EditorViewModel.ExecutionLine)) { _margin.InvalidateVisual(); TextArea.TextView.InvalidateLayer(KnownLayer.Background); }
        if (args.PropertyName == nameof(EditorViewModel.BookmarkLines)) { _bookmarkMargin.Refresh(); RaiseMarkersChanged(); }
        if (args.PropertyName == nameof(EditorViewModel.ShowInlayHints) && ViewModel is { } model) { _hints.Enabled = model.ShowInlayHints; TextArea.TextView.Redraw(); }
        if (args.PropertyName is nameof(EditorViewModel.ShowInlineBlame) or nameof(EditorViewModel.ShowCodeLens)) _annotations.ReserveCodeLens();
        if (args.PropertyName == nameof(EditorViewModel.XamlContextRevision))
        {
            _completion.CancelRequest(); _completion.CloseWindow(); _hover.Cancel();
        }
    }
    private void DiagnosticsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        _hover.Cancel();
        if (_attached is { } vm)
        {
            Problems.Set(vm.AllDiagnostics);
        }

        TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        RaiseMarkersChanged();
    }
    /// <summary>What the bar beside the scroll bar shows has changed.</summary>
    internal event Action? MarkersChanged;
    internal void RaiseMarkersChanged() => MarkersChanged?.Invoke();
    /// <summary>Everything in the file worth marking beside the scroll bar.</summary>
    internal IReadOnlyList<EditorMark> Marks() => ViewModel is not { } vm || !ReferenceEquals(vm, _attached) ? [] :
    [
        .. EditorMarks.Changes(vm.LineChanges, Document.LineCount, line => Document.GetLineByNumber(line).Offset),
        .. _guides.Occurrences().Select(offset => EditorMarks.Occurrence(Document.GetLineByOffset(offset), offset, Document)),
        .. EditorMarks.Problems(vm.AllDiagnostics, Document.TextLength, offset => Document.GetLineByOffset(offset).LineNumber),
        .. EditorMarks.Bookmarks(vm.BookmarkLines, Document),
    ];
    private void BreakpointsChanged(object? sender, NotifyCollectionChangedEventArgs args) => _margin.InvalidateVisual();
    private void SyncText()
    {
        if (ViewModel == null || Text == ViewModel.State.Content) return;
        _syncing = true;
        try
        {
            // Preserve the buffer's undo history and anchors for small external/workspace edits.
            var oldText = Text; var newText = ViewModel.State.Content; var start = 0;
            while (start < oldText.Length && start < newText.Length && oldText[start] == newText[start]) start++;
            var end = 0; while (end < oldText.Length - start && end < newText.Length - start && oldText[^(end + 1)] == newText[^(end + 1)]) end++;
            using (Document.RunUpdate()) Document.Replace(start, oldText.Length - start - end, newText.Substring(start, newText.Length - start - end));
        }
        finally { _syncing = false; }
    }
    private void OnEditorTextChanged(object? sender, EventArgs args)
    {
        if (_syncing || ViewModel == null || !Leads) return;
        // Everything that follows a text change synchronously: the model and all who listen to it. Its named parts are timed where they run.
        using var timed = ViewModel.Performance?.Measure(PerfAreas.Edit, "text changed: everything");
        _syncing = true; try { ViewModel.State.Content = Text; } finally { _syncing = false; }
        _lineSuggestion.OnTextChanged();
    }
    /// <summary>Runs a change the caller reports to the model itself, so the text and caret events do not report it too.</summary>
    internal void RunSynced(Action change)
    {
        bool syncing = _syncing;
        _syncing = true;
        try { change(); }
        finally { _syncing = syncing; }
    }
    private void Navigate()
    {
        if (Leads) ShowCaret(focus: true);
    }
    private void ShowCaret(bool focus)
    {
        if (ViewModel == null) return;
        CaretOffset = Math.Clamp(ViewModel.State.CaretOffset, 0, Document.TextLength);
        RevealCaret();
        if (focus) Focus();
    }
    private void RestoreSelection(EditorSelection selection) => RunSynced(() =>
    {
        if (!Leads) return;
        CaretOffset = selection.CaretOffset;
        int anchor = selection.CaretOffset == selection.Start ? selection.Start + selection.Length : selection.Start;
        TextArea.Selection = Selection.Create(TextArea, anchor, selection.CaretOffset);
        TextArea.Caret.BringCaretToView();
        ViewModel?.ReportCaret(TextArea.Caret.Line, TextArea.Caret.Column, CaretOffset);
    });
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_completion.IsPending && e.Key == Key.Escape) { _completion.CancelPending(); e.Handled = true; return; }
        if (HandleEditingKey(e)) { e.Handled = true; return; }
        // While signature help shows several overloads, Up and Down step through them, as long as no completion list wants the keys.
        if (e.Key is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.None && !_completion.IsWindowOpen && _signature.Cycle(e.Key == Key.Up ? -1 : 1)) { e.Handled = true; return; }
        if (e.Key == Key.Space && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            if (!Asks(CodeCommand.ShowParameters))
            {
                _signature.Trigger();
            }

            return;
        }
        if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None && (TryExpandSnippet() || (!_completion.IsWindowOpen && _lineSuggestion.TryAccept()))) e.Handled = true;
        else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _completion.Show(); }
        else if (e.Key == Key.OemPeriod && Keyboard.Modifiers == ModifierKeys.Control && ViewModel is { } actions && (actions.IsCSharp || actions.IsXaml || Spelling.At(CaretOffset) is not null))
        {
            e.Handled = true; ShowQuickActionsAsync(actions).Forget(actions.ReportFault);
        }
        else if (e.Key == Key.OemPeriod && Keyboard.Modifiers == ModifierKeys.Control && ViewModel is { } other)
        {
            e.Handled = true;
            ShowActionsOrMenuAsync(other).Forget(other.ReportFault);
        }
        else if (e.Key == Key.Escape) { _completion.CloseWindow(); _hover.Cancel(); _lineSuggestion.Cancel(); _signature.Close(); }
    }
    private void AttachWindow()
    {
        var window = Window.GetWindow(this);
        if (ReferenceEquals(window, _window)) return;
        DetachWindow();
        _window = window;
        if (_window is not null) _window.Deactivated += OnWindowDeactivated;
    }
    private void DetachWindow()
    {
        if (_window is not null) _window.Deactivated -= OnWindowDeactivated;
        _window = null;
    }
    private void OnWindowDeactivated(object? sender, EventArgs e) { _hover.Cancel(); _signature.Close(); }
    /// <summary>Takes the view model's decorations when they describe the current text; later edits shift them.</summary>
    private void ApplyDecorations()
    {
        if (ViewModel is { } vm && vm.DecorationsVersion == vm.State.Version && Text == vm.State.Content)
        { _semantic.Set(vm.SemanticSpans); _hints.Set(vm.InlayHints); }
        else { _semantic.Clear(); _hints.Clear(); }
        TextArea.TextView.Redraw();
    }
    private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        Renaming.Cancel(); // The name it stands over may be another one now.
        _annotations.CloseChangePopup(); // Its line numbers describe the text before this edit.
        _semantic.Shift(e.Offset, e.RemovalLength, e.InsertionLength);
        Brackets.Shift(e.Offset, e.RemovalLength, e.InsertionLength);
        Spelling.Shift(e.Offset, e.RemovalLength, e.InsertionLength);
        Problems.Shift(e.Offset, e.RemovalLength, e.InsertionLength);
        _hints.Shift(e.Offset, e.RemovalLength, e.InsertionLength);
        _annotations.ShiftCodeLens(e.Offset, e.RemovalLength, e.InsertionLength);
        _folding.ScheduleUpdate();
        _documentation.ScheduleUpdate();
    }
    /// <summary>
    /// A frozen pen of the brush's current colour, kept in <paramref name="pen"/> until that colour changes. The theme recolours
    /// its brushes in place, so the pen holds a frozen copy (freezing the pen would freeze the theme's brush) and compares colours.
    /// </summary>
    internal static Pen ThemedPen(Brush brush, double thickness, ref Pen? pen)
    {
        if (pen?.Brush is SolidColorBrush held && brush is SolidColorBrush current && held.Color == current.Color) return pen;
        pen = new Pen((Brush)brush.GetCurrentValueAsFrozen(), thickness);
        pen.Freeze();
        return pen;
    }
}
