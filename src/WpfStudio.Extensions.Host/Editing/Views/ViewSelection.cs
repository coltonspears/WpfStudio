using System.Collections.ObjectModel;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using Selection = ICSharpCode.AvalonEdit.Editing.Selection;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// The selection, for extensions.
/// </summary>
/// <param name="view">The editor.</param>
internal sealed class ViewSelection(EditorView view) : ITextSelection
{
    /// <inheritdoc/>
    public event EventHandler? SelectionChanged;

    /// <inheritdoc/>
    public ITextView TextView => view;

    /// <inheritdoc/>
    public bool IsEmpty => view.Area.Selection.IsEmpty;

    /// <inheritdoc/>
    public bool IsReversed => ActivePoint < AnchorPoint;

    /// <inheritdoc/>
    public bool IsActive { get; set; } = true;

    /// <inheritdoc/>
    public bool ActivationTracksFocus { get; set; } = true;

    /// <inheritdoc/>
    public TextSelectionMode Mode
    {
        get => view.Area.Selection is RectangleSelection ? TextSelectionMode.Box : TextSelectionMode.Stream;
        set
        {
            if (value != Mode)
            {
                Apply(AnchorPoint, ActivePoint, value);
            }
        }
    }

    /// <inheritdoc/>
    public VirtualSnapshotPoint AnchorPoint => IsEmpty ? Caret : PointOf(view.Area.Selection.StartPosition.Location);

    /// <inheritdoc/>
    public VirtualSnapshotPoint ActivePoint => IsEmpty ? Caret : PointOf(view.Area.Selection.EndPosition.Location);

    /// <inheritdoc/>
    public VirtualSnapshotPoint Start => IsReversed ? ActivePoint : AnchorPoint;

    /// <inheritdoc/>
    public VirtualSnapshotPoint End => IsReversed ? AnchorPoint : ActivePoint;

    /// <inheritdoc/>
    public VirtualSnapshotSpan StreamSelectionSpan => new(Start, End);

    /// <inheritdoc/>
    public NormalizedSnapshotSpanCollection SelectedSpans => new(VirtualSelectedSpans.Select(span => span.SnapshotSpan));

    /// <inheritdoc/>
    public ReadOnlyCollection<VirtualSnapshotSpan> VirtualSelectedSpans =>
        IsEmpty
            ? new([new VirtualSnapshotSpan(Caret, Caret)])
            : new([.. view.Area.Selection.Segments.Select(segment => new VirtualSnapshotSpan(new SnapshotSpan(view.PointAt(segment.StartOffset), view.PointAt(segment.EndOffset))))]);

    private VirtualSnapshotPoint Caret => view.Caret.Position.VirtualBufferPosition;

    /// <inheritdoc/>
    public void Select(SnapshotSpan selectionSpan, bool isReversed)
    {
        var start = new VirtualSnapshotPoint(selectionSpan.Start);
        var end = new VirtualSnapshotPoint(selectionSpan.End);
        Select(isReversed ? end : start, isReversed ? start : end);
    }

    /// <inheritdoc/>
    public void Select(VirtualSnapshotPoint anchorPoint, VirtualSnapshotPoint activePoint) => Apply(anchorPoint, activePoint, Mode);

    /// <inheritdoc/>
    public VirtualSnapshotSpan? GetSelectionOnTextViewLine(ITextViewLine line)
    {
        foreach (var span in VirtualSelectedSpans)
        {
            if (span.SnapshotSpan.Intersection(line.ExtentIncludingLineBreak) is { } part && (!part.IsEmpty || IsEmpty))
            {
                return new VirtualSnapshotSpan(part);
            }
        }

        return null;
    }

    /// <inheritdoc/>
    public void Clear() => view.Area.ClearSelection();

    /// <summary>
    /// Tells extensions that the selection has changed.
    /// </summary>
    public void Tell() => SelectionChanged?.Invoke(this, EventArgs.Empty);

    private void Apply(VirtualSnapshotPoint anchor, VirtualSnapshotPoint active, TextSelectionMode mode)
    {
        var area = view.Area;
        var from = anchor.Position.TranslateTo(view.TextSnapshot, PointTrackingMode.Positive).Position;
        var to = active.Position.TranslateTo(view.TextSnapshot, PointTrackingMode.Positive).Position;
        area.Caret.Offset = to;
        area.Selection = mode == TextSelectionMode.Box
            ? new RectangleSelection(area, new(area.Document.GetLocation(from)), new(area.Document.GetLocation(to)))
            : Selection.Create(area, from, to);
    }

    private VirtualSnapshotPoint PointOf(TextLocation location) => new(view.PointAt(location.IsEmpty ? view.Area.Caret.Offset : view.Area.Document.GetOffset(location)));
}
