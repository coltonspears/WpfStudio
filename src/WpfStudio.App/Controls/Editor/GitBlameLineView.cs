using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using ICSharpCode.AvalonEdit.Editing;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Who last changed each line, in any text file of a Git repository: a dimmed note after the caret's line once the caret rests
/// there, and, when turned on, a blame margin left of the line numbers. Both draw from blame the model already holds, for
/// visible lines only; nothing here runs Git, and typing only costs a line-number comparison when the caret moves.
/// Pointing at the note or the margin opens the history card the Git history above members uses, for that one line.
/// </summary>
internal sealed class GitBlameLineView
{
    private static readonly TimeSpan RestDelay = TimeSpan.FromMilliseconds(300), HoverDelay = TimeSpan.FromMilliseconds(400), CloseDelay = TimeSpan.FromMilliseconds(300);
    private readonly EditorSurface _owner;
    private readonly GitBlameLineMargin _margin;
    private readonly GitBlameLineNote _note;
    private readonly DispatcherTimer _rest, _hover, _close;
    private readonly Popup _popup = new() { StaysOpen = true, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade };
    private EditorViewModel? _model;
    private IReadOnlyList<BlameLine>? _blame;
    // The line the caret is waiting on, the line it rested on, and the note shown there (none while blame has nothing to say).
    private int _pendingLine = -1, _restLine = -1;
    private (int Line, string Text)? _shown;
    // What the open card is anchored to: the note, or a margin line.
    private bool _cardOnNote;
    private int _cardLine = -1, _hoverLine = -1;
    // The card is a popup that stays open by itself, so it closes with its window's activation, as the editor's other popups do.
    private Window? _window;

    private GitBlameLineView(EditorSurface owner)
    {
        _owner = owner;
        _rest = new(RestDelay, DispatcherPriority.Background, (_, _) => ShowRestingNote(), owner.Dispatcher) { IsEnabled = false };
        _hover = new(HoverDelay, DispatcherPriority.Input, (_, _) => OpenHoveredMarginCard(), owner.Dispatcher) { IsEnabled = false };
        _close = new(CloseDelay, DispatcherPriority.Input, (_, _) => CloseUnlessPointedAt(), owner.Dispatcher) { IsEnabled = false };
        _margin = new GitBlameLineMargin(owner, this);
        var numbers = owner.TextArea.LeftMargins.OfType<LineNumberMargin>().FirstOrDefault();
        owner.TextArea.LeftMargins.Insert(numbers is null ? 0 : owner.TextArea.LeftMargins.IndexOf(numbers), _margin);
        _note = new GitBlameLineNote(owner, this);
        var view = owner.TextArea.TextView;
        view.BackgroundRenderers.Add(_note);
        owner.TextArea.Caret.PositionChanged += CaretMoved;
        view.MouseHover += NoteHovered;
        view.PreviewMouseLeftButtonDown += NotePressed;
        view.MouseMove += PointerMoved;
        view.QueryCursor += NoteCursor;
        view.ScrollOffsetChanged += (_, _) => CloseCard();
        _popup.MouseLeave += (_, _) => _close.Start();
        owner.Loaded += (_, _) => AttachWindow();
        owner.Unloaded += (_, _) =>
        {
            DetachWindow();
            CloseCard();
        };
        owner.LostKeyboardFocus += FocusLeft;
        // Escape is only looked at while a card is open.
        owner.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _popup.Child is not null) CloseCard();
        };
        _popup.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                CloseCard();
                _owner.Focus();
                e.Handled = true;
            }
        };
    }

    private void AttachWindow()
    {
        var window = Window.GetWindow(_owner);
        if (ReferenceEquals(window, _window)) return;
        DetachWindow();
        _window = window;
        if (_window is not null) _window.Deactivated += WindowDeactivated;
    }

    private void DetachWindow()
    {
        if (_window is not null) _window.Deactivated -= WindowDeactivated;
        _window = null;
    }

    internal void WindowDeactivated(object? sender, EventArgs e) => CloseCard();

    // Focus moving into the card (its buttons) keeps it; focus going anywhere else, including another window, closes it.
    internal void FocusLeft(object? sender, KeyboardFocusChangedEventArgs e)
    {
        if (_popup.Child is { } card && e.NewFocus is DependencyObject target && IsWithin(card, target)) return;
        CloseCard();
    }

    // Walks up from what takes focus. A hyperlink or other text element is not a visual, so its logical parent is asked instead.
    private static bool IsWithin(UIElement card, DependencyObject element)
    {
        for (var current = element; current is not null; current = current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (ReferenceEquals(current, card)) return true;
        return false;
    }

    /// <summary>Whether a line's card is shown (or being placed).</summary>
    internal bool HasCard => _popup.Child is not null;

    /// <summary>Adds the note and the margin to an editor; they follow whichever model the editor shows.</summary>
    public static void Install(EditorSurface owner) => _ = new GitBlameLineView(owner);

    internal EditorViewModel? Model => _model;
    internal (int Line, string Text)? ShownNote => _shown;

    /// <summary>The margin is on, the file is in Git and small enough to annotate every line.</summary>
    internal bool ShowsMargin => _model is { ShowBlameForEveryLine: true, GitBase: { IsTracked: true, HeadCommit: not null } }
        && GitBlameLineText.AllowsMargin(_owner.Document?.TextLength ?? 0, _owner.Document?.LineCount ?? 0);

    /// <summary>Called by the margin as it is loaded, unloaded or given another file's document.</summary>
    internal void Bind(EditorViewModel? model)
    {
        if (!ReferenceEquals(model, _model))
        {
            if (_model is not null)
            {
                _model.GitChanged -= GitChanged;
                _model.PropertyChanged -= ModelChanged;
                _model.DetachBlameLineView();
            }
            _model = model;
            if (model is not null)
            {
                model.GitChanged += GitChanged;
                model.PropertyChanged += ModelChanged;
                model.AttachBlameLineView();
            }
        }
        _blame = null;
        CloseCard();
        HideNote();
        _margin.Refresh();
        if (model is { ShowCurrentLineBlame: true }) WaitOnLine(_owner.TextArea.Caret.Line);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorViewModel.ShowBlameForEveryLine))
        {
            CloseCard();
            _margin.Refresh();
        }
        else if (e.PropertyName == nameof(EditorViewModel.ShowCurrentLineBlame))
        {
            CloseCard();
            HideNote();
            if (_model is { ShowCurrentLineBlame: true }) WaitOnLine(_owner.TextArea.Caret.Line);
        }
    }

    // After every edit (line changes) and when blame arrives. Only new blame changes the margin.
    private void GitChanged()
    {
        if (_model is not { } model) return;
        if (!ReferenceEquals(_blame, model.Blame))
        {
            _blame = model.Blame;
            CloseCard();
            _margin.Refresh();
        }
        if (_restLine >= 1) ShowNote(_restLine);
    }

    private void CaretMoved(object? sender, EventArgs e)
    {
        if (_model is not { ShowCurrentLineBlame: true }) return;
        var line = _owner.TextArea.Caret.Line;
        if (line == _pendingLine || line == _restLine) return;
        CloseCard();
        HideNote();
        WaitOnLine(line);
    }

    private void WaitOnLine(int line)
    {
        _pendingLine = line;
        _rest.Stop();
        _rest.Start();
    }

    private void ShowRestingNote()
    {
        _rest.Stop();
        var line = _pendingLine;
        _pendingLine = -1;
        if (_model is not { ShowCurrentLineBlame: true } || line != _owner.TextArea.Caret.Line) return;
        _restLine = line;
        ShowNote(line);
    }

    private void ShowNote(int line)
    {
        var text = _model is { ShowCurrentLineBlame: true } model ? NoteFor(model, line, _owner.Document.LineCount, DateTimeOffset.Now) : null;
        (int, string)? shown = text is null ? null : (line, text);
        if (Equals(shown, _shown)) return;
        _shown = shown;
        _owner.TextArea.TextView.InvalidateLayer(_note.Layer);
    }

    private void HideNote()
    {
        _rest.Stop();
        _pendingLine = _restLine = -1;
        if (_shown is null) return;
        _shown = null;
        _owner.TextArea.TextView.InvalidateLayer(_note.Layer);
    }

    /// <summary>
    /// The note for <paramref name="line"/> (1-based), or null when there is nothing to say yet. While blame is behind the text,
    /// lines the change margin marks as added or changed are known not to be committed; other lines wait for blame to catch up.
    /// </summary>
    internal static string? NoteFor(EditorViewModel model, int line, int lineCount, DateTimeOffset now)
    {
        if (model.GitBase is null || line < 1) return null;
        if (model.BlameVersion == model.State.Version && model.Blame.Count > 0)
            return line <= model.Blame.Count ? GitBlameLineText.Note(model.Blame[line - 1], now) : null;
        return LineChanges.At(model.LineChanges, line, lineCount).Any(change => change.Kind != LineChangeKind.Deleted) ? GitBlameLineText.NotCommitted : null;
    }

    /// <summary>The blame of <paramref name="line"/> when blame describes the current text.</summary>
    internal BlameLine? BlameOf(int line) =>
        _model is { } model && model.BlameVersion == model.State.Version && line >= 1 && line <= model.Blame.Count ? model.Blame[line - 1] : null;

    // The note: pointing at it or clicking it opens the line's card.
    private void NoteHovered(object sender, MouseEventArgs e)
    {
        if (_shown is not { } shown || !_note.Contains(e.GetPosition(_owner.TextArea.TextView))) return;
        e.Handled = true; // Quick Info is about the text, and there is none here.
        OpenCard(shown.Line, onNote: true);
    }

    private void NotePressed(object sender, MouseButtonEventArgs e)
    {
        if (_shown is not { } shown || e.ClickCount != 1 || !_note.Contains(e.GetPosition(_owner.TextArea.TextView))) return;
        e.Handled = true; // The caret and the selection stay where they are.
        OpenCard(shown.Line, onNote: true);
    }

    private void NoteCursor(object sender, QueryCursorEventArgs e)
    {
        if (_shown is null || !_note.Contains(e.GetPosition(_owner.TextArea.TextView))) return;
        e.Cursor = Cursors.Hand;
        e.Handled = true;
    }

    private void PointerMoved(object sender, MouseEventArgs e)
    {
        if (_popup.IsOpen && _cardOnNote && !_note.Contains(e.GetPosition(_owner.TextArea.TextView))) _close.Start();
    }

    // The margin: resting on a line opens its card; a click opens the commit in Git history.
    internal void MarginHovered(int line)
    {
        if (line == _hoverLine) return;
        _hoverLine = line;
        _hover.Stop();
        if (line < 1)
        {
            if (_popup.IsOpen) _close.Start();
            return;
        }
        if (_popup.IsOpen && !_cardOnNote && line == _cardLine) return;
        _hover.Start();
    }

    internal void MarginLeft()
    {
        _hover.Stop();
        _hoverLine = -1;
        if (_popup.IsOpen) _close.Start();
    }

    internal void MarginClicked(int line)
    {
        _hover.Stop();
        if (BlameOf(line) is not { } blame || _model is not { } model) return;
        if (blame.IsUncommitted)
        {
            OpenCard(line, onNote: false);
            return;
        }
        CloseCard();
        model.RequestBlameCommit(blame);
    }

    private void OpenHoveredMarginCard()
    {
        _hover.Stop();
        if (_hoverLine >= 1 && _margin.IsMouseOver) OpenCard(_hoverLine, onNote: false);
    }

    internal void OpenCard(int line, bool onNote)
    {
        _close.Stop();
        if (_popup.IsOpen && _cardOnNote == onNote && _cardLine == line) return;
        if (BlameOf(line) is null || _model is not { } model || CreateCard(model, line, DateTimeOffset.Now) is not { } card)
        {
            CloseCard();
            return;
        }
        _popup.IsOpen = false;
        _popup.Child = new ContentPresenter { Content = card };
        if (onNote)
        {
            _popup.PlacementTarget = _owner.TextArea.TextView;
            _popup.Placement = PlacementMode.Bottom;
            _popup.PlacementRectangle = _note.Bounds;
        }
        else
        {
            _popup.PlacementTarget = _margin;
            _popup.Placement = PlacementMode.Right;
            _popup.PlacementRectangle = _margin.LineBounds(line);
        }
        _cardOnNote = onNote;
        _cardLine = line;
        _popup.IsOpen = true;
    }

    /// <summary>The history card for one line, with its commit's "Show change" action. Null when blame is behind the text.</summary>
    internal BlameHistoryCard? CreateCard(EditorViewModel model, int line, DateTimeOffset now)
    {
        if (model.BlameVersion != model.State.Version || GitBlame.Summarize(model.Blame, line, line) is not { } history) return null;
        var card = BlameHistoryCard.Create($"Line {line}", line, line, history, now,
            new RelayCommand<BlameLine>(commit =>
            {
                CloseCard();
                if (commit is not null) model.RequestBlameCommit(commit);
            }),
            new RelayCommand(() =>
            {
                CloseCard();
                _owner.Focus();
            }));
        return card with { Scope = history.UncommittedLines > 0 ? "Changed since the last commit" : "Last changed in this commit" };
    }

    private void CloseUnlessPointedAt()
    {
        _close.Stop();
        if (!_popup.IsOpen || _popup.IsMouseOver) return;
        var over = _cardOnNote ? _note.Contains(Mouse.GetPosition(_owner.TextArea.TextView)) && _owner.TextArea.TextView.IsMouseOver
            : _margin.IsMouseOver && _hoverLine == _cardLine;
        if (!over) CloseCard();
    }

    private void CloseCard()
    {
        _close.Stop();
        _hover.Stop();
        if (!_popup.IsOpen && _popup.Child is null) return;
        _popup.IsOpen = false;
        _popup.Child = null;
        _cardLine = -1;
    }
}
