using System.Windows;
using ICSharpCode.AvalonEdit;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Controls.Diff;

/// <summary>
/// The changed lines a reader picked in the diff, for staging, unstaging or discarding part of a file: the lines of the current
/// change (the one navigated to, or clicked in) and the changed lines inside a text selection. Removed lines are named by their
/// old line number, added lines by their new one, each with the text shown so a stale diff can be detected.
/// Bind both one way to source; the view sets them.
/// </summary>
public partial class DiffView
{
    public static readonly DependencyProperty CurrentChangeLinesProperty = DependencyProperty.Register(nameof(CurrentChangeLines), typeof(PatchSelection), typeof(DiffView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty SelectedChangeLinesProperty = DependencyProperty.Register(nameof(SelectedChangeLines), typeof(PatchSelection), typeof(DiffView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>The changed lines of the current change block; null without a diff or a change.</summary>
    public PatchSelection? CurrentChangeLines
    {
        get => (PatchSelection?)GetValue(CurrentChangeLinesProperty);
        set => SetValue(CurrentChangeLinesProperty, value);
    }

    /// <summary>The changed lines inside the text selection; null when nothing changed is selected.</summary>
    public PatchSelection? SelectedChangeLines
    {
        get => (PatchSelection?)GetValue(SelectedChangeLinesProperty);
        set => SetValue(SelectedChangeLinesProperty, value);
    }

    private void HookSelection()
    {
        foreach (var editor in new[] { _left, _right, _inline })
        {
            var source = editor;
            editor.TextArea.SelectionChanged += (_, _) => UpdateSelectedLines(source);
            // A click inside a change makes it the current one, so the change actions act on what the reader pointed at.
            editor.TextArea.Caret.PositionChanged += (_, _) => FollowCaret(source);
        }
    }

    /// <summary>Called whenever the diff, the presentation or the current change moves.</summary>
    private void UpdateChangeLines()
    {
        SetCurrentValue(CurrentChangeLinesProperty, _current >= 0 && _current < Changes.Count ? LinesOfRows(Changes[_current], untilUnchanged: true) : null);
        var empty = ShowsSplit ? _left.TextArea.Selection.IsEmpty && _right.TextArea.Selection.IsEmpty : _inline.TextArea.Selection.IsEmpty;
        if (_diff is null || empty) SetCurrentValue(SelectedChangeLinesProperty, null);
    }

    private void UpdateSelectedLines(TextEditor editor)
    {
        var selection = editor.TextArea.Selection;
        if (selection.IsEmpty || _layout is null)
        {
            SetCurrentValue(SelectedChangeLinesProperty, null);
            return;
        }
        var first = selection.StartPosition.Line;
        var last = selection.EndPosition.Line;
        // A selection that ends at the start of a line does not include that line.
        if (last > first && selection.EndPosition.Column <= 1) last--;
        var lines = LinesOfRows(first - 1, untilUnchanged: false, last - 1);
        SetCurrentValue(SelectedChangeLinesProperty, lines);
    }

    private void FollowCaret(TextEditor editor)
    {
        var row = editor.TextArea.Caret.Line - 1;
        var changes = Changes;
        for (var index = changes.Count - 1; index >= 0; index--)
        {
            if (changes[index] > row) continue;
            if (index != _current && RowIsChange(row))
            {
                _current = index;
                NotifyNavigation();
            }
            return;
        }
    }

    private bool RowIsChange(int row) => ShowsSplit
        ? row < _leftLines.Count && (_leftLines[row].IsChange || _rightLines[row].IsChange)
        : row < _inlineLines.Count && _inlineLines[row].IsChange;

    /// <summary>
    /// The changed lines in display rows <paramref name="first"/> to <paramref name="last"/> (or, with <paramref name="untilUnchanged"/>,
    /// from <paramref name="first"/> to the end of its change block). A split row counts on both sides, so a selection on either
    /// side picks the removed and added halves of a modified line together. Null when there are none.
    /// </summary>
    private PatchSelection? LinesOfRows(int first, bool untilUnchanged, int last = int.MaxValue)
    {
        var removed = new Dictionary<int, string?>();
        var added = new Dictionary<int, string?>();
        void Add(DiffDisplayLine line)
        {
            if (line.Kind == DiffLineKind.Removed && line.OldLine is { } old) removed[old] = line.Text;
            else if (line.Kind == DiffLineKind.Added && line.NewLine is { } @new) added[@new] = line.Text;
        }
        var count = ShowsSplit ? _leftLines.Count : _inlineLines.Count;
        for (var row = Math.Max(0, first); row < count && row <= last; row++)
        {
            if (untilUnchanged && !RowIsChange(row)) break;
            if (ShowsSplit)
            {
                Add(_leftLines[row]);
                Add(_rightLines[row]);
            }
            else Add(_inlineLines[row]);
        }
        return removed.Count + added.Count == 0 ? null : new PatchSelection(removed, added);
    }
}
