using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text.MultiCaret;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Several carets and selections on top of AvalonEdit's one. The editor's own caret and selection stay the primary; the
/// others are anchors the document moves, drawn behind the text like the selection. While there is more than one, this
/// takes typing, the editing and caret keys, cut, copy and paste before the single-caret handlers see them, asks
/// <see cref="MultiCaretSet"/> what to change and where the carets land, and applies that as one undo step. Completion,
/// signature help, the line suggestion, snippets and typing assistance only ever see one caret, so they are left out of
/// it. Anything else that moves the caret or changes the text goes back to one caret. With one caret, every handler here
/// returns after reading one field.
/// </summary>
internal sealed class MultiCaretLayer : IBackgroundRenderer
{
    private static readonly Dictionary<ICommand, (MultiCaretMove Move, bool Extend)> Moves = new()
    {
        [EditingCommands.MoveLeftByCharacter] = (MultiCaretMove.CharLeft, false), [EditingCommands.SelectLeftByCharacter] = (MultiCaretMove.CharLeft, true),
        [EditingCommands.MoveRightByCharacter] = (MultiCaretMove.CharRight, false), [EditingCommands.SelectRightByCharacter] = (MultiCaretMove.CharRight, true),
        [EditingCommands.MoveLeftByWord] = (MultiCaretMove.WordLeft, false), [EditingCommands.SelectLeftByWord] = (MultiCaretMove.WordLeft, true),
        [EditingCommands.MoveRightByWord] = (MultiCaretMove.WordRight, false), [EditingCommands.SelectRightByWord] = (MultiCaretMove.WordRight, true),
        [EditingCommands.MoveUpByLine] = (MultiCaretMove.LineUp, false), [EditingCommands.SelectUpByLine] = (MultiCaretMove.LineUp, true),
        [EditingCommands.MoveDownByLine] = (MultiCaretMove.LineDown, false), [EditingCommands.SelectDownByLine] = (MultiCaretMove.LineDown, true),
        [EditingCommands.MoveToLineStart] = (MultiCaretMove.LineStart, false), [EditingCommands.SelectToLineStart] = (MultiCaretMove.LineStart, true),
        [EditingCommands.MoveToLineEnd] = (MultiCaretMove.LineEnd, false), [EditingCommands.SelectToLineEnd] = (MultiCaretMove.LineEnd, true),
    };

    private readonly EditorSurface _owner;
    // The carets other than the primary, in document order, with the order each was added in.
    private readonly List<(TextAnchor Anchor, TextAnchor Caret, int Order)> _extras = [];
    private int _primaryOrder;
    private bool _wholeWords;
    // More than one caret: the keyboard, command and text handlers act. With one caret they read this and return.
    private bool _active;
    // _active, or a next-occurrence search that began from a caret is still under way: caret, selection and text changes matter.
    private bool _engaged;
    // This layer is changing the text, caret or selection itself, so those changes do not reset it.
    private bool _applying;
    private int _shownCount = 1;
    private string? _status;
    private TextDocument? _document;
    private EditorViewModel? _model;

    private MultiCaretLayer(EditorSurface owner)
    {
        _owner = owner;
        var area = owner.TextArea;
        area.TextView.BackgroundRenderers.Add(this);
        // Registered right after the editing keys and before the editor's own key handler, so Esc and Tab are seen first.
        owner.PreviewKeyDown += OnPreviewKeyDown;
        // Text input and commands tunnel from the editor to the text area: these run before completion and typing assistance.
        area.PreviewTextInput += OnPreviewTextInput;
        CommandManager.AddPreviewExecutedHandler(owner, OnPreviewExecuted);
        area.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        area.Caret.PositionChanged += (_, _) =>
        {
            if (_engaged && !_applying) Reset();
        };
        area.SelectionChanged += (_, _) =>
        {
            if (_engaged && !_applying) Reset();
        };
        area.DocumentChanged += (_, _) =>
        {
            Reset();
            Follow();
        };
        // The editor attaches its model on Loaded after this runs, so the model is looked up once that is done.
        owner.Loaded += (_, _) => _ = owner.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Follow);
        owner.Unloaded += (_, _) =>
        {
            Reset();
            Unfollow();
        };
        Follow();
    }

    /// <summary>Adds the layer to an editor. One per editor.</summary>
    public static void Install(EditorSurface owner) => _ = new MultiCaretLayer(owner);

    /// <summary>The layer of an editor, for tests.</summary>
    internal static MultiCaretLayer Of(EditorSurface owner) => owner.TextArea.TextView.BackgroundRenderers.OfType<MultiCaretLayer>().Single();

    /// <summary>Where cut and copy put their text and paste takes it from; a test puts its own here.</summary>
    internal IClipboardService Clipboard { get; set; } = ClipboardService.Shared;

    /// <summary>How many carets there are, the primary included.</summary>
    internal int Count => _extras.Count + 1;

    /// <summary>The carets and selections now, the primary included.</summary>
    internal MultiCaretSet Carets => Current();

    // ------------------------------------------------------------------ following the editor's model and document

    private void Follow()
    {
        Track(_owner.Document);
        var model = _owner.AttachedModel;
        if (ReferenceEquals(model, _model)) return;
        if (_model is not null) _model.CaretsRequested -= OnCaretsRequested;
        _model = model;
        if (model is not null) model.CaretsRequested += OnCaretsRequested;
    }

    private void Unfollow()
    {
        if (_model is not null) _model.CaretsRequested -= OnCaretsRequested;
        _model = null;
        Track(null);
    }

    private void Track(TextDocument? document)
    {
        if (ReferenceEquals(document, _document)) return;
        if (_document is not null) _document.Changed -= OnDocumentChanged;
        _document = document;
        if (document is not null) document.Changed += OnDocumentChanged;
    }

    // A refactoring, formatting, undo or a reload changed the text: the carets it did not know about go.
    private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (_engaged && !_applying) Reset();
    }

    private void OnCaretsRequested(MultiCaretCommand command)
    {
        if (!ReferenceEquals(_model, _owner.AttachedModel)) return;
        Execute(command);
        _owner.TextArea.Focus();
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Carries out a caret command, from a key, the menu or the command palette.</summary>
    internal void Execute(MultiCaretCommand command)
    {
        if (_owner.Document is not { } document) return;
        if (command != MultiCaretCommand.SingleCaret) Settle();
        var text = new MultiCaretDocumentText(document);
        var set = Current();
        switch (command)
        {
            case MultiCaretCommand.AddNextOccurrence:
                if (MultiCaretSearch.SelectNext(text, set) is { } next)
                {
                    Show(next.Set);
                    Reveal(next.Shown.Caret);
                }
                else Say(set.IsFull ? $"No more than {MultiCaretSet.MaximumCarets:N0} carets" : set.Ranges.All(range => range.IsEmpty) ? "Put the caret on a word or select some text first" : "No other occurrence");
                break;
            case MultiCaretCommand.SelectAllOccurrences:
                if (MultiCaretSearch.SelectAll(text, set) is { } all)
                {
                    Show(all.Set);
                    // When the cap stops it, the count says so in place of the plain number of carets.
                    if (all.Capped) Say($"Stopped at {all.Found:N0} occurrences: more remain");
                }
                else Say("Put the caret on a word or select some text first");
                break;
            case MultiCaretCommand.RemoveLastCaret:
                if (set.Count > 1)
                {
                    var fewer = set.RemoveLastAdded();
                    Show(fewer);
                    Reveal(fewer.LastAdded.Caret);
                }
                break;
            case MultiCaretCommand.AddCaretAbove or MultiCaretCommand.AddCaretBelow:
                bool up = command == MultiCaretCommand.AddCaretAbove;
                if (MultiCaretMotion.AddVertical(text, set, up, _owner.Options.IndentationSize) is { } added)
                {
                    Show(added);
                    Reveal(added.LastAdded.Caret);
                }
                break;
            case MultiCaretCommand.SingleCaret:
                Reset();
                break;
        }
    }

    /// <summary>Ctrl+Alt+Click: a caret where the pointer is, or none there when one already was.</summary>
    internal void Toggle(int offset)
    {
        if (_owner.Document is not { } document) return;
        Settle();
        Show(Current().ToggleCaret(Math.Clamp(offset, 0, document.TextLength)));
    }

    /// <summary>
    /// Before carets are added to the editor's one: a completion still being looked up would open its list afterwards, and one
    /// being accepted would make its edit at the primary caret alone. Both end here, while there is still one caret, so the
    /// input held for an accepted entry is typed back where it was before the carets are worked out.
    /// </summary>
    private void Settle()
    {
        if (!_active) _owner.CancelCompletion();
    }

    /// <summary>The caret keys, and with several carets Esc, Tab and the completion keys. True when the key was dealt with.</summary>
    internal bool HandleKey(Key key, ModifierKeys modifiers)
    {
        switch (key, modifiers)
        {
            case (Key.OemPeriod, ModifierKeys.Shift | ModifierKeys.Alt):
                Execute(MultiCaretCommand.AddNextOccurrence);
                return true;
            case (Key.OemSemicolon, ModifierKeys.Shift | ModifierKeys.Alt):
                Execute(MultiCaretCommand.SelectAllOccurrences);
                return true;
            case (Key.OemComma, ModifierKeys.Shift | ModifierKeys.Alt):
                Execute(MultiCaretCommand.RemoveLastCaret);
                return true;
            case (Key.Up, ModifierKeys.Control | ModifierKeys.Alt):
                Execute(MultiCaretCommand.AddCaretAbove);
                return true;
            case (Key.Down, ModifierKeys.Control | ModifierKeys.Alt):
                Execute(MultiCaretCommand.AddCaretBelow);
                return true;
        }
        if (!_active) return false;
        switch (key, modifiers)
        {
            // Esc goes back to one caret before it closes anything else.
            case (Key.Escape, ModifierKeys.None):
                Reset();
                return true;
            // Before the editor's own Tab, which would expand a snippet or accept a line suggestion at the primary caret alone.
            case (Key.Tab, ModifierKeys.None):
                Edit(Tab);
                return true;
            // Completion and signature help are written for one caret.
            case (Key.Space, ModifierKeys.Control) or (Key.Space, ModifierKeys.Control | ModifierKeys.Shift):
                return true;
            default:
                return false;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Every caret key either holds Alt (a system key) or is Up or Down; with one caret nothing else is looked at.
        if (!_active && e.Key != Key.System && e.Key is not (Key.Up or Key.Down)) return;
        if (e.Handled || _owner.Document is null || !ReferenceEquals(e.OriginalSource, _owner.TextArea)) return;
        if (HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) e.Handled = true;
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!_active || e.Handled) return;
        e.Handled = true;
        // Enter, Tab and Backspace arrive as keys and commands; what comes here as a control character means nothing more.
        if (string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl)) return;
        Edit((_, set) => MultiCaretEditing.Type(set, e.Text));
    }

    private void OnPreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        // Only what is aimed at the text itself: a text box elsewhere in the editor keeps its own clipboard keys.
        if (!_active || e.Handled || _owner.Document is not { } document || !ReferenceEquals(e.OriginalSource, _owner.TextArea)) return;
        var command = e.Command;
        if (Moves.TryGetValue(command, out var move))
        {
            var moved = MultiCaretMotion.Move(new MultiCaretDocumentText(document), Current(), move.Move, move.Extend, _owner.Options.IndentationSize);
            Show(moved);
            _owner.TextArea.Caret.BringCaretToView();
        }
        else if (command == EditingCommands.Backspace) Edit((text, set) => MultiCaretEditing.Backspace(text, set));
        else if (command == EditingCommands.DeletePreviousWord) Edit((text, set) => MultiCaretEditing.Backspace(text, set, word: true));
        else if (command == EditingCommands.Delete || command == ApplicationCommands.Delete) Edit((text, set) => MultiCaretEditing.Delete(text, set));
        else if (command == EditingCommands.DeleteNextWord) Edit((text, set) => MultiCaretEditing.Delete(text, set, word: true));
        else if (command == EditingCommands.EnterParagraphBreak || command == EditingCommands.EnterLineBreak) Edit((text, set) => MultiCaretEditing.NewLine(text, set, Typing()));
        else if (command == EditingCommands.TabForward) Edit(Tab);
        else if (command == ApplicationCommands.Copy || command == ApplicationCommands.Cut)
        {
            var set = Current();
            // Without a selection, cut and copy take the carets' whole lines, as with one caret, unless that is turned off.
            if (set.Ranges.All(range => range.IsEmpty) && !_owner.Options.CutCopyWholeLine)
            {
                e.Handled = true;
                return;
            }
            var text = new MultiCaretDocumentText(document);
            if (command == ApplicationCommands.Copy || _owner.IsReadOnly) Clipboard.TrySetText(MultiCaretEditing.Copy(text, set, Typing()));
            else
            {
                var (copied, change) = MultiCaretEditing.Cut(text, set, Typing());
                if (Clipboard.TrySetText(copied)) Apply(change);
            }
        }
        else if (command == ApplicationCommands.Paste)
        {
            if (Clipboard.TryGetText() is { Length: > 0 } pasted) Edit((_, set) => MultiCaretEditing.Paste(set, pasted, Typing()));
        }
        else return;
        e.Handled = true;
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Alt))
        {
            // A plain click puts the one caret where it lands, even where the primary caret already was.
            if (_active) Reset();
            return;
        }
        var view = _owner.TextArea.TextView;
        if (e.ClickCount != 1 || _owner.Document is not { } document || view.GetPositionFloor(e.GetPosition(view) + view.ScrollOffset) is not { } position) return;
        e.Handled = true;
        _owner.TextArea.Focus();
        Toggle(document.GetOffset(position.Location));
    }

    // ------------------------------------------------------------------ applying

    private MultiCaretTyping Typing() =>
        new(TextUtilities.GetNewLineFromDocument(_owner.Document, _owner.TextArea.Caret.Line), _owner.Options.IndentationSize, _owner.Options.ConvertTabsToSpaces);

    private MultiCaretChange Tab(IMultiCaretText text, MultiCaretSet set) => MultiCaretEditing.Tab(text, set, Typing());

    private void Edit(Func<IMultiCaretText, MultiCaretSet, MultiCaretChange> plan)
    {
        if (_owner.IsReadOnly || _owner.Document is not { } document) return;
        Apply(plan(new MultiCaretDocumentText(document), Current()));
    }

    /// <summary>Applies every replacement as one undo step and puts the carets where they land.</summary>
    private void Apply(MultiCaretChange change)
    {
        var document = _owner.Document;
        bool applying = _applying;
        _applying = true;
        try
        {
            if (change.ChangesText)
                using (document.RunUpdate())
                {
                    // From the last to the first, so the offsets of those still to come stay as they were.
                    for (int i = change.Edits.Count - 1; i >= 0; i--)
                    {
                        var edit = change.Edits[i];
                        if (edit.Length > 0 || edit.Text.Length > 0) document.Replace(edit.Offset, edit.Length, edit.Text);
                    }
                }
            Place(change.After);
        }
        finally
        {
            _applying = applying;
        }
        Shown(change.After.Count);
        // The text changed through the editor, which asks for a line suggestion; with several carets there is none.
        _owner.LineSuggestion.Cancel();
        _owner.TextArea.Caret.BringCaretToView();
    }

    /// <summary>Takes this set as the carets and selections, without changing the text.</summary>
    private void Show(MultiCaretSet set)
    {
        bool applying = _applying;
        _applying = true;
        try
        {
            Place(set);
        }
        finally
        {
            _applying = applying;
        }
        Shown(set.Count);
    }

    private void Place(MultiCaretSet set)
    {
        var document = _owner.Document;
        var area = _owner.TextArea;
        bool wasActive = _active;
        _extras.Clear();
        for (int i = 0; i < set.Count; i++)
        {
            if (i == set.PrimaryIndex) continue;
            var range = set.Ranges[i];
            _extras.Add((Anchor(document, range.Anchor), Anchor(document, range.Caret), range.Order));
        }
        var primary = set.Primary;
        _primaryOrder = primary.Order;
        _wholeWords = set.MatchesWholeWords;
        _active = _extras.Count > 0;
        _engaged = _active || _wholeWords;
        area.Caret.Offset = primary.Caret;
        if (primary.IsEmpty) area.ClearSelection();
        else area.Selection = Selection.Create(area, primary.Anchor, primary.Caret);
        // Completion, signature help, the line suggestion and an active snippet all work at the primary caret alone.
        if (_active && !wasActive) QuietSingleCaretHelpers();
        area.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    private static TextAnchor Anchor(TextDocument document, int offset)
    {
        var anchor = document.CreateAnchor(Math.Clamp(offset, 0, document.TextLength));
        anchor.SurviveDeletion = true;
        return anchor;
    }

    private void QuietSingleCaretHelpers()
    {
        var area = _owner.TextArea;
        // The completion list and a snippet being filled in sit on the stack of input handlers; popping the lowest closes them all.
        if (!area.StackedInputHandlers.IsEmpty) area.PopStackedInputHandler(area.StackedInputHandlers.Last());
        _owner.SignatureHelp.Close();
        _owner.LineSuggestion.Cancel();
    }

    /// <summary>Back to the primary caret alone, keeping its selection.</summary>
    private void Reset()
    {
        if (!_engaged) return;
        _extras.Clear();
        _active = false;
        _engaged = false;
        _wholeWords = false;
        _owner.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        Shown(1);
    }

    private MultiCaretSet Current()
    {
        var area = _owner.TextArea;
        int caret = area.Caret.Offset, anchor = caret;
        if (!area.Selection.IsEmpty && area.Selection is not RectangleSelection)
        {
            var selected = area.Selection.SurroundingSegment;
            anchor = caret == selected.Offset ? selected.EndOffset : selected.Offset;
        }
        var ranges = new List<MultiCaretRange>(_extras.Count + 1) { new(anchor, caret, _primaryOrder) };
        foreach (var (start, end, order) in _extras) ranges.Add(new(start.Offset, end.Offset, order));
        return MultiCaretSet.Create(ranges, _primaryOrder, _wholeWords);
    }

    private void Reveal(int offset)
    {
        var location = _owner.Document.GetLocation(offset);
        _owner.ScrollTo(location.Line, location.Column);
    }

    // ------------------------------------------------------------------ status

    // The editor's status text says how many carets there are while there are several, and is cleared when one is left.
    private void Shown(int count)
    {
        if (count == _shownCount) return;
        _shownCount = count;
        Say(count > 1 ? $"{count:N0} carets" : null);
    }

    private void Say(string? status)
    {
        if (_owner.AttachedModel is not { } model) return;
        if (status is not null)
        {
            model.LanguageStatus = status;
            _status = status;
        }
        else if (_status is not null)
        {
            if (model.LanguageStatus == _status) model.LanguageStatus = "";
            _status = null;
        }
    }

    // ------------------------------------------------------------------ drawing

    public KnownLayer Layer => KnownLayer.Selection;

    /// <summary>Draws the other carets and selections in the visible lines, with the brushes of the primary ones.</summary>
    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!_active || !textView.VisualLinesValid || textView.VisualLines.Count == 0 || _owner.Document is not { } document) return;
        int first = textView.VisualLines[0].FirstDocumentLine.Offset, last = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        // The anchors keep document order, so the first visible one is found by halving.
        int low = 0, high = _extras.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (Math.Max(_extras[middle].Anchor.Offset, _extras[middle].Caret.Offset) < first) low = middle + 1; else high = middle;
        }
        var area = _owner.TextArea;
        var selections = new BackgroundGeometryBuilder { AlignToWholePixels = true, CornerRadius = area.SelectionCornerRadius };
        var carets = new List<Rect>();
        for (int i = low; i < _extras.Count; i++)
        {
            int anchor = _extras[i].Anchor.Offset, caret = _extras[i].Caret.Offset;
            int start = Math.Min(anchor, caret), end = Math.Max(anchor, caret);
            if (start > last) break;
            if (end > start) selections.AddSegment(textView, new TextSegment { StartOffset = start, EndOffset = end });
            if (caret < first || caret > last) continue;
            var position = new TextViewPosition(document.GetLocation(caret));
            var top = textView.GetVisualPosition(position, VisualYPosition.LineTop) - textView.ScrollOffset;
            var bottom = textView.GetVisualPosition(position, VisualYPosition.LineBottom) - textView.ScrollOffset;
            carets.Add(new Rect(Math.Round(top.X), top.Y, SystemParameters.CaretWidth, Math.Max(1, bottom.Y - top.Y)));
        }
        if (selections.CreateGeometry() is { } geometry) drawingContext.DrawGeometry(area.SelectionBrush, null, geometry);
        var brush = area.Caret.CaretBrush ?? (Brush)textView.GetValue(TextBlock.ForegroundProperty);
        foreach (var rect in carets) drawingContext.DrawRectangle(brush, null, rect);
    }
}
