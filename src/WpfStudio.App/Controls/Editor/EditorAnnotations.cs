using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Controls.Editor.Help;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;
using WpfStudio.Core.Text;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Git change margin, and in C# a row above each type and member with its reference counts and Git history. The
/// row is part of the declaration's first line, so nothing clickable sits beside the code itself.
/// <para>
/// The rows are there from the first time a file is drawn, above the declarations <see cref="CSharpDeclarations"/> finds, so the
/// code stays where it is. Until the language worker has counted and Git has answered, faint bars are where their text will be.
/// </para>
/// </summary>
internal sealed class EditorAnnotations
{
    private readonly EditorSurface _owner;
    private readonly GitChangeMargin _changeMargin;
    private readonly OfferedLenses _offers;
    /// <summary>A declaration with a row above it; its offsets follow edits.</summary>
    private class TrackedRow(int start, int end)
    {
        public int Start { get; set; } = start;
        public int End { get; set; } = end;
        /// <summary>What the row last said about Git history, kept while blame catches up with the text.</summary>
        public BlameHistory? History { get; set; }
    }
    /// <summary>A declaration's lens, there until the next counts arrive.</summary>
    private sealed class TrackedLens(int position, int start, int end, CodeLensEntry entry) : TrackedRow(start, end)
    {
        public int Position { get; set; } = position;
        public CodeLensEntry Entry { get; } = entry;

        /// <summary>
        /// What extensions say about it, kept until they answer again.
        /// </summary>
        public IReadOnlyList<ElementLens> Offers { get; set; } = [];
    }
    private List<TrackedLens> _lenses = [];
    /// <summary>The declarations in the text, while lenses are still to come for them. One that has its lens already shows that.</summary>
    private List<TrackedRow> _reserved = [];
    // An edit replaced text where a declaration with a row starts. One may start there still, as when public became internal.
    private bool _startOverwritten;
    // A row was drawn without text, and what Git says may change it.
    private bool _rowAwaitsBlame;
    private IReadOnlyList<BlameLine>? _blameShown;
    private readonly Popup _changePopup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Right, PopupAnimation = PopupAnimation.Fade };
    private readonly Popup _historyPopup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, PopupAnimation = PopupAnimation.Fade };
    // What each open popup shows, so news from Git that leaves it true does not close it under the reader.
    private LineChange? _shownChange;
    private (int First, int Last, string Summary)? _shownHistory;

    public EditorAnnotations(EditorSurface owner)
    {
        _owner = owner;
        _offers = new OfferedLenses(owner);
        _changeMargin = new GitChangeMargin(owner, this);
        var numbers = owner.TextArea.LeftMargins.OfType<LineNumberMargin>().FirstOrDefault();
        owner.TextArea.LeftMargins.Insert(numbers is null ? owner.TextArea.LeftMargins.Count : owner.TextArea.LeftMargins.IndexOf(numbers) + 1, _changeMargin);
        owner.TextArea.TextView.ElementGenerators.Add(new LensRowGenerator(owner, this));
    }

    public void UpdateChangeMargin() => _changeMargin.Update();

    public void CloseChangePopup() => _changePopup.IsOpen = false;

    public void ClosePopups()
    {
        _changePopup.IsOpen = false;
        _historyPopup.IsOpen = false;
        _offers.Close();
    }

    public bool IsHistoryOpen => _historyPopup.IsOpen;

    public void ClearCodeLens()
    {
        _lenses = [];
        _offers.Stop();
        DropReserved();
    }

    /// <summary>
    /// Asks extensions what they say about the declarations.
    /// </summary>
    public void AskExtensions() => AskExtensionsAsync().Forget();

    private async Task AskExtensionsAsync()
    {
        var asked = _lenses;
        if (await _offers.FindAsync([.. asked.Select(lens => lens.Entry)]) is not { } offers)
        {
            return;
        }

        foreach (var lens in asked)
        {
            lens.Offers = [.. offers[lens.Entry.Position]];
        }

        _owner.TextArea.TextView.Redraw();
    }

    private bool ShowsLensRows => _owner.ViewModel is { IsCSharp: true } vm && (vm.ShowCodeLens || vm.ShowInlineBlame);

    /// <summary>
    /// Shows the rows there are, and leaves room for those still to come. Only for a file that is about to be drawn, or when the
    /// rows are turned on: later on, making room is what moves the code.
    /// </summary>
    public void ReserveCodeLens()
    {
        if (_lenses.Count == 0 && _owner.ViewModel is { AwaitsCodeLens: true }) FindReserved();
        ApplyCodeLens();
    }

    private void FindReserved()
    {
        _reserved = [.. CSharpDeclarations.FindSpans(_owner.Text, CodeLensResult.MaximumDeclarations).Select(found => new TrackedRow(found.Start, found.End))];
        _startOverwritten = false;
    }
    private void DropReserved() { _reserved = []; _startOverwritten = false; }

    public void ApplyCodeLens()
    {
        if (!ShowsLensRows) _lenses = [];
        // Counts for older text say nothing new. The rows already shown follow the edits until current ones arrive.
        else if (_owner.ViewModel is { CurrentCodeLenses: { } current } vm && _owner.Text == vm.State.Content)
        {
            var previous = _lenses;
            _lenses = [];
            foreach (var entry in current.Where(entry => entry.Position <= _owner.Document.TextLength).OrderBy(entry => entry.Position))
            {
                var first = _owner.Document.GetLineByNumber(Math.Clamp(entry.StartLine > 0 ? entry.StartLine : entry.Line, 1, _owner.Document.LineCount));
                var last = _owner.Document.GetLineByNumber(Math.Clamp(Math.Max(entry.EndLine, first.LineNumber), 1, _owner.Document.LineCount));
                int start = TextUtilities.GetLeadingWhitespace(_owner.Document, first).EndOffset;
                var before = previous.Find(lens => lens.Position == entry.Position);
                _lenses.Add(new(entry.Position, start, last.EndOffset, entry)
                {
                    History = (before ?? _reserved.Find(row => row.Start == start))?.History,
                    Offers = before?.Offers ?? []
                });
            }
            AskExtensions();
        }
        if (_owner.ViewModel is not { AwaitsCodeLens: true }) DropReserved();
        _owner.TextArea.TextView.Redraw();
    }

    /// <summary>
    /// Has the rows follow an edit. One stays above its declaration while the name or a modifier is typed over, because taking it
    /// away until the next counts arrive moves the code up and down again.
    /// </summary>
    public void ShiftCodeLens(int offset, int removed, int inserted)
    {
        if (_reserved.Count > 0)
        {
            _startOverwritten |= _reserved.RemoveAll(row => DecorationOffsets.MapPoint(row.Start, offset, removed, inserted) is null) > 0;
            foreach (var row in _reserved)
            {
                row.Start = DecorationOffsets.MapPoint(row.Start, offset, removed, inserted) ?? row.Start;
                row.End = DecorationOffsets.MapPoint(row.End, offset, removed, inserted) ?? Math.Max(row.Start, offset + inserted);
            }
        }
        if (_lenses.Count == 0) return;
        var kept = new List<TrackedLens>(_lenses.Count);
        foreach (var lens in _lenses)
        {
            var position = DecorationOffsets.MapPoint(lens.Position, offset, removed, inserted);
            var start = DecorationOffsets.MapPoint(lens.Start, offset, removed, inserted);
            // The name is still there, so what now stands before it on its line starts the declaration.
            if (start is null && position is not null && StartsLine(offset, inserted)) start = offset;
            if (start is not { } first) { _startOverwritten = true; continue; }
            lens.Position = position ?? offset; lens.Start = first;
            lens.End = DecorationOffsets.MapPoint(lens.End, offset, removed, inserted) ?? Math.Max(first, offset + inserted);
            kept.Add(lens);
        }
        _lenses = kept;
    }

    /// <summary>Whether an insertion stays on one line and only whitespace comes before it there.</summary>
    private bool StartsLine(int offset, int inserted)
    {
        var line = _owner.Document.GetLineByOffset(offset);
        return offset + inserted <= line.EndOffset && TextUtilities.GetLeadingWhitespace(_owner.Document, line).EndOffset >= offset;
    }

    public void OnGitChanged()
    {
        var vm = _owner.ViewModel;
        // Git reports again after every save and refresh, usually with nothing new. A popup closes only when what it shows stopped being true.
        if (_changePopup.IsOpen && (_shownChange is null || vm?.LineChanges.Contains(_shownChange) != true)) _changePopup.IsOpen = false;
        _changeMargin.Update();
        // Room was left for history only, and now there will be none.
        if (_reserved.Count > 0 && vm is { AwaitsCodeLens: false }) DropReserved();
        // Line changes arrive after every edit, and only the margin shows those.
        else if (ReferenceEquals(_blameShown, vm?.Blame) && !(_rowAwaitsBlame && vm is { AwaitsBlame: false })) return;
        _blameShown = vm?.Blame;
        _rowAwaitsBlame = false;
        if (_historyPopup.IsOpen && (_shownHistory is not { } shown || vm is null
            || GitBlame.Summarize(vm.Blame, shown.First, shown.Last)?.Describe(DateTimeOffset.Now) != shown.Summary)) _historyPopup.IsOpen = false;
        _owner.TextArea.TextView.Redraw(); // Lens rows show the new blame.
    }

    /// <summary>
    /// Runs <paramref name="action"/> when the element is clicked: pressed and released on it. The press is marked handled so
    /// the caret stays where it is. Acting on the release matters for popups: one opened while the button is down is
    /// closed again by the release, so it only stayed open for as long as the button was held.
    /// </summary>
    private static void OnClick(FrameworkElement element, Action action)
    {
        bool pressed = false;
        element.MouseLeftButtonDown += (_, e) => { pressed = true; e.Handled = true; };
        element.MouseLeave += (_, _) => pressed = false;
        element.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            pressed = false;
            e.Handled = true;
            action();
        };
    }

    /// <summary>Opens a popup once the click that asked for it is over.</summary>
    private void OpenAfterClick(Popup popup) =>
        _ = _owner.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => { if (popup.Child is not null) popup.IsOpen = true; });

    /// <summary>The lens row for the declarations starting on one line: counts, then Git history.</summary>
    private UIElement? CreateLensRow(IReadOnlyList<TrackedLens> lenses)
    {
        if (_owner.ViewModel is not { } vm) return null;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        void Separator() { if (row.Children.Count > 0) row.Children.Add(Annotation("  |  ")); }
        if (vm.ShowCodeLens)
            foreach (var lens in lenses)
            {
                var entry = lens.Entry;
                var text = (!entry.Counted ? "– references" : entry.References == 1 ? "1 reference" : $"{entry.References} references")
                    + (entry.XamlReferences > 0 ? $" · {entry.XamlReferences} in XAML" + (entry.XamlName is { } name ? $" via {name}" : "") : "");
                Separator();
                var block = LensLink(text + (lenses.Count > 1 ? $" ({entry.Name})" : ""));
                block.ToolTip = $"Find references to {entry.Name}, including bindings and event handlers in XAML.";
                OnClick(block, () => vm.RequestCodeLens(entry, lens.Position));
                row.Children.Add(block);
            }
        foreach (var lens in lenses)
            if (vm.ShowCodeLens && lens.Entry.Test is { } test)
            {
                var entry = lens.Entry;
                var what = test.Method is null ? "the tests of " + entry.Name : entry.Name;
                Separator();
                if (OutcomeText(vm.TestOutcomes?.Invoke(entry) ?? TestOutcome.NotRun) is { } outcome) { row.Children.Add(outcome); row.Children.Add(Annotation("  ")); }
                var run = LensLink(test.Method is null ? "Run tests" : "Run test");
                run.ToolTip = "Build, then run " + what;
                OnClick(run, () => vm.RequestTest(entry, debug: false));
                var debug = LensLink("Debug");
                debug.ToolTip = "Run " + what + " with the debugger attached";
                OnClick(debug, () => vm.RequestTest(entry, debug: true));
                row.Children.Add(run); row.Children.Add(Annotation("  ")); row.Children.Add(debug);
            }
        if (vm.ShowCodeLens)
        {
            foreach (var offer in lenses.SelectMany(lens => lens.Offers))
            {
                Separator();
                var link = LensLink(offer.Text);
                link.ToolTip = offer.ToolTip;
                OnClick(link, () => _offers.ShowAsync(offer, link).Forget());
                row.Children.Add(link);
            }
        }

        if (HistoryLink(vm, lenses[0], lenses[0].Entry.Name) is { } history)
        {
            Separator();
            row.Children.Add(history);
        }
        if (row.Children.Count > 0) return row;
        return vm.AwaitsBlame || vm.BlameFailed ? CreateReservedRow(lenses[0]) : null;
    }

    /// <summary>Who changed a declaration last, which opens the commits behind it. Null when Git has said nothing about it.</summary>
    private TextBlock? HistoryLink(EditorViewModel vm, TrackedRow row, string? name)
    {
        if (!vm.ShowInlineBlame) return null;
        int first = _owner.Document.GetLineByOffset(Math.Min(row.Start, _owner.Document.TextLength)).LineNumber;
        int last = _owner.Document.GetLineByOffset(Math.Clamp(row.End, 0, _owner.Document.TextLength)).LineNumber;
        // Blame waits for a pause in typing. Until it catches up, the row keeps what it said.
        if (vm.BlameVersion == vm.State.Version && _owner.Text == vm.State.Content) row.History = GitBlame.Summarize(vm.Blame, first, last);
        if (row.History is not { } history || history.Changes.Count == 0 && history.UncommittedLines == 0) return null;
        var block = LensLink(history.Describe(DateTimeOffset.Now));
        block.ToolTip = $"Show who changed {name ?? "this declaration"} and when";
        OnClick(block, () => ShowHistory(block, name ?? "This declaration", first, last, history));
        return block;
    }

    /// <summary>
    /// A row whose text is still to come: bars about as long as it will be, or only the space when getting it failed. Git usually
    /// answers long before the projects are loaded, so its part is there first.
    /// </summary>
    private StackPanel CreateReservedRow(TrackedRow declaration)
    {
        _rowAwaitsBlame = true;
        var view = _owner.TextArea.TextView;
        var scale = Math.Max(8, _owner.FontSize - 2) / _owner.FontSize;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Height = view.DefaultLineHeight * scale };
        if (_owner.ViewModel is not { } vm) return row;
        void Bar(int characters)
        {
            var bar = new Border
            {
                Width = characters * view.WideSpaceWidth * scale,
                Height = Math.Round(_owner.FontSize * 0.55),
                CornerRadius = new CornerRadius(3),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.22
            };
            bar.SetResourceReference(Border.BackgroundProperty, "InlayHintBrush");
            row.Children.Add(bar);
        }
        var history = HistoryLink(vm, declaration, name: null);
        bool awaitsHistory = history is null && vm.AwaitsBlame;
        if (vm.ShowCodeLens && !vm.CodeLensFailed) Bar("0 references".Length);
        // The history stands where it will once the counts are there, when those have one digit.
        if (row.Children.Count > 0 && (history is not null || awaitsHistory)) row.Children.Add(Annotation("  |  "));
        if (history is not null) row.Children.Add(history);
        else if (awaitsHistory && !vm.CodeLensFailed) Bar("Ada Lovelace, 3 days ago".Length);
        return row;
    }

    /// <summary>What a test did when it last ran, in the colour of its outcome. Nothing for one that did not run.</summary>
    private TextBlock? OutcomeText(TestOutcome outcome)
    {
        var (text, brush) = outcome switch
        {
            TestOutcome.Passed => ("Passed", "SuccessBrush"),
            TestOutcome.Failed => ("Failed", "DangerBrush"),
            TestOutcome.Skipped => ("Skipped", "MutedBrush"),
            TestOutcome.Running => ("Running…", "AccentBrush"),
            _ => ("", "")
        };
        if (text.Length == 0) return null;
        var block = Annotation(text);
        block.Margin = new Thickness(0);
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private TextBlock LensLink(string text)
    {
        var block = Annotation(text);
        block.Margin = new Thickness(0);
        block.Cursor = Cursors.Hand;
        block.MouseEnter += (_, _) => block.TextDecorations = TextDecorations.Underline;
        block.MouseLeave += (_, _) => block.TextDecorations = null;
        return block; // OnClick marks the press handled, so the caret stays where it is.
    }

    private void ShowHistory(FrameworkElement anchor, string name, int first, int last, BlameHistory history)
    {
        if (CreateHistoryCard(name, first, last, history) is not { } card) return;
        var view = _owner.TextArea.TextView;
        // Placed against the text view, not the link: a redraw replaces the lens row, and a popup must not hang from an element that is gone.
        if (!anchor.IsDescendantOf(view)) return;
        var place = anchor.TransformToAncestor(view).TransformBounds(new Rect(anchor.RenderSize));
        _historyPopup.IsOpen = false;
        _historyPopup.Child = new ContentPresenter { Content = card };
        _historyPopup.PlacementTarget = view;
        _historyPopup.PlacementRectangle = place;
        _shownHistory = (first, last, history.Describe(DateTimeOffset.Now));
        OpenAfterClick(_historyPopup);
    }

    public BlameHistoryCard? CreateHistoryCard(string name, int first, int last, BlameHistory history)
    {
        if (_owner.ViewModel is not { } vm) return null;
        return BlameHistoryCard.Create(name, first, last, history, DateTimeOffset.Now,
            new RelayCommand<BlameLine>(commit =>
            {
                _historyPopup.IsOpen = false;
                if (commit is not null) vm.RequestBlameCommit(commit);
            }),
            new RelayCommand(() => { _historyPopup.IsOpen = false; _owner.Focus(); }));
    }

    /// <summary>Subtle text in the editor's font, used for lens rows.</summary>
    private TextBlock Annotation(string text)
    {
        var block = new TextBlock
        {
            Text = text, FontFamily = _owner.FontFamily, FontSize = Math.Max(8, _owner.FontSize - 2), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 720
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, "InlayHintBrush");
        return block;
    }

    /// <summary>Restores the committed text of a changed block in one undoable edit.</summary>
    private void RevertChange(LineChange change)
    {
        var document = _owner.Document;
        if (_owner.IsReadOnly) return;
        var newline = TextUtilities.GetNewLineFromDocument(document, Math.Clamp(change.StartLine, 1, document.LineCount));
        var original = change.OriginalText.Replace("\n", newline, StringComparison.Ordinal);
        using (document.RunUpdate())
        {
            if (change.Kind == LineChangeKind.Deleted)
            {
                if (change.StartLine > document.LineCount) document.Insert(document.TextLength, newline + original);
                else document.Insert(document.GetLineByNumber(change.StartLine).Offset, original + newline);
                return;
            }
            var first = document.GetLineByNumber(Math.Clamp(change.StartLine, 1, document.LineCount));
            var last = document.GetLineByNumber(Math.Clamp(change.StartLine + change.LineCount - 1, 1, document.LineCount));
            if (change.Kind == LineChangeKind.Modified) document.Replace(first.Offset, last.EndOffset - first.Offset, original);
            else if (last.DelimiterLength > 0) document.Remove(first.Offset, last.Offset + last.TotalLength - first.Offset);
            else if (first.PreviousLine is { } previous) document.Remove(previous.EndOffset, last.EndOffset - previous.EndOffset); // Added at the end of the file.
            else document.Remove(first.Offset, last.EndOffset - first.Offset);
        }
    }

    private void ShowChange(LineChange change, int line)
    {
        _changePopup.IsOpen = false;
        _changePopup.Child = new ContentPresenter { Content = CreateChangeCard(change) };
        _changePopup.PlacementTarget = _changeMargin;
        var visual = _owner.TextArea.TextView.GetVisualLine(line);
        _changePopup.VerticalOffset = visual is null ? 0 : visual.VisualTop - _owner.TextArea.TextView.VerticalOffset;
        _changePopup.HorizontalOffset = 4;
        _shownChange = change;
        OpenAfterClick(_changePopup);
    }

    public LineChangeCard CreateChangeCard(LineChange change)
    {
        // The popup can outlive its editor's state; revert only the same buffer while the change is still current.
        var model = _owner.ViewModel; var document = _owner.Document;
        return LineChangeCard.Create(change, !_owner.IsReadOnly,
            new RelayCommand(() =>
            {
                _changePopup.IsOpen = false;
                if (!ReferenceEquals(model, _owner.ViewModel) || !ReferenceEquals(document, _owner.Document) || model?.LineChanges.Contains(change) != true) return;
                RevertChange(change); _owner.Focus();
            }),
            new RelayCommand(() => { _changePopup.IsOpen = false; _owner.Focus(); })) with { Preferences = model?.Preferences };
    }

    /// <summary>Thin bars beside the line numbers: added (green), changed (accent) and deleted (red marker) since the last commit.</summary>
    private sealed class GitChangeMargin(EditorSurface owner, EditorAnnotations annotations) : AbstractMargin
    {
        // As wide outside a repository: Git answers after the file is drawn, and a margin that appeared then would move the code aside.
        protected override Size MeasureOverride(Size availableSize) => new(6, 0);
        protected override void OnRender(DrawingContext context)
        {
            if (TextView is not { VisualLinesValid: true } view || owner.ViewModel is not { } vm || vm.LineChanges.Count == 0) return;
            context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // Hit-testable for clicks.
            var added = owner.TryFindResource("SuccessBrush") as Brush ?? Brushes.SeaGreen;
            var modified = owner.TryFindResource("AccentBrush") as Brush ?? Brushes.SteelBlue;
            var deleted = owner.TryFindResource("DangerBrush") as Brush ?? Brushes.IndianRed;
            var lineCount = owner.Document.LineCount;
            foreach (var visual in view.VisualLines)
            {
                var number = visual.FirstDocumentLine.LineNumber;
                // Start at the text, below any lens row above the line.
                var top = visual.GetTextLineVisualYPosition(visual.TextLines[0], VisualYPosition.TextTop) - view.VerticalOffset;
                var height = visual.VisualTop + visual.Height - view.VerticalOffset - top;
                foreach (var change in LineChanges.At(vm.LineChanges, number, lineCount))
                {
                    if (change.Kind == LineChangeKind.Deleted)
                    {
                        var y = change.StartLine > lineCount ? top + height : top;
                        var marker = new StreamGeometry();
                        using (var g = marker.Open()) { g.BeginFigure(new Point(0, y - 4), true, true); g.LineTo(new Point(6, y), true, false); g.LineTo(new Point(0, y + 4), true, false); }
                        marker.Freeze();
                        context.DrawGeometry(deleted, null, marker);
                    }
                    else context.DrawRectangle(change.Kind == LineChangeKind.Added ? added : modified, null, new Rect(1, top, 3, height));
                }
            }
        }
        private LineChange? ChangeAt(MouseEventArgs e, out int line)
        {
            line = TextView?.GetVisualLineFromVisualTop(e.GetPosition(TextView).Y + TextView.VerticalOffset)?.FirstDocumentLine.LineNumber ?? -1;
            return owner.ViewModel is { } vm ? LineChanges.At(vm.LineChanges, line, owner.Document.LineCount).FirstOrDefault() : null;
        }
        // The change under the press. Its popup opens on the release: opened on the press, the release would close it again.
        private LineChange? _pressed;
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _pressed = ChangeAt(e, out _);
            if (_pressed is not null) e.Handled = true;
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            var pressed = _pressed;
            _pressed = null;
            if (pressed is null || ChangeAt(e, out var line) is not { } change || change != pressed) return;
            annotations.ShowChange(change, line);
            e.Handled = true;
        }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _pressed = null; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var hovered = ChangeAt(e, out _);
            Cursor = hovered is null ? null : Cursors.Hand;
            ToolTip = hovered is { } change ? change.Kind switch
            {
                LineChangeKind.Added => "Added since the last commit. Click to remove.",
                LineChangeKind.Deleted => "Lines deleted here since the last commit. Click to see or restore them.",
                _ => "Changed since the last commit. Click to compare or revert."
            } : null;
        }
        protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
        {
            if (oldTextView != null) oldTextView.VisualLinesChanged -= Refresh;
            base.OnTextViewChanged(oldTextView, newTextView);
            if (newTextView != null) newTextView.VisualLinesChanged += Refresh;
        }
        private void Refresh(object? sender, EventArgs e) => InvalidateVisual();
        public void Update() => InvalidateVisual();
    }

    /// <summary>
    /// Adds a lens row above lines where declarations start. The row is a zero-width element at the line's first
    /// character whose height raises the line's baseline, so the code moves down and the row fills the space above.
    /// The caret never stops on it, and the caret and line numbers stay aligned with the text.
    /// </summary>
    private sealed class LensRowGenerator(EditorSurface owner, EditorAnnotations annotations) : VisualLineElementGenerator
    {
        private int _emittedAt = -1;
        public override void StartGeneration(ITextRunConstructionContext context)
        {
            base.StartGeneration(context);
            _emittedAt = -1;
            // Here and not at each change, because replacing a word throughout a file is one change per place and is drawn once.
            if (annotations._startOverwritten) annotations.FindReserved();
        }

        private List<TrackedLens> LensesOn(DocumentLine line) =>
            annotations._lenses.Where(lens => lens.Start >= line.Offset && lens.Start <= line.EndOffset).ToList();

        private TrackedRow? ReservedOn(DocumentLine line) => annotations._reserved.Find(row => row.Start >= line.Offset && row.Start <= line.EndOffset);

        public override int GetFirstInterestedOffset(int startOffset)
        {
            if (!annotations.ShowsLensRows || annotations._lenses.Count == 0 && annotations._reserved.Count == 0) return -1;
            var line = CurrentContext.VisualLine.FirstDocumentLine;
            if (LensesOn(line).Count == 0 && ReservedOn(line) is null) return -1;
            var anchor = TextUtilities.GetLeadingWhitespace(CurrentContext.Document, line).EndOffset;
            return anchor >= startOffset && anchor != _emittedAt ? anchor : -1;
        }

        public override VisualLineElement? ConstructElement(int offset)
        {
            var line = CurrentContext.VisualLine.FirstDocumentLine;
            if (offset == _emittedAt) return null;
            var lenses = LensesOn(line);
            var row = lenses.Count > 0 ? annotations.CreateLensRow(lenses)
                : ReservedOn(line) is { } reserved ? annotations.CreateReservedRow(reserved)
                : null;
            if (row is null) return null;
            _emittedAt = offset;
            var view = owner.TextArea.TextView;
            var rowHeight = Math.Ceiling(view.DefaultLineHeight * 0.95);
            var host = new Canvas { Width = 0, Height = rowHeight + view.DefaultBaseline, ClipToBounds = false, Tag = EditorAdornment.Tag };
            Canvas.SetTop(row, Math.Max(0, (rowHeight - view.DefaultLineHeight) / 2 + 1));
            host.Children.Add(row);
            TextBlock.SetBaselineOffset(host, host.Height);
            return new BaselineNote(host);
        }
    }
}
