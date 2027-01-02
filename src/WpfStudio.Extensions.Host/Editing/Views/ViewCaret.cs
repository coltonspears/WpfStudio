using System.Windows;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using Caret = ICSharpCode.AvalonEdit.Editing.Caret;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// The caret, for extensions.
/// </summary>
/// <param name="view">The editor.</param>
internal sealed class ViewCaret(EditorView view) : ITextCaret
{
    private CaretPosition? _told;

    /// <inheritdoc/>
    public event EventHandler<CaretPositionChangedEventArgs>? PositionChanged;

    /// <inheritdoc/>
    public ITextViewLine ContainingTextViewLine => view.GetTextViewLineContainingBufferPosition(Position.BufferPosition);

    /// <inheritdoc/>
    public double Left => Box.Left;

    /// <inheritdoc/>
    public double Width => Box.Width;

    /// <inheritdoc/>
    public double Right => Box.Right;

    /// <inheritdoc/>
    public double Top => Box.Top;

    /// <inheritdoc/>
    public double Height => Box.Height;

    /// <inheritdoc/>
    public double Bottom => Box.Bottom;

    /// <inheritdoc/>
    public CaretPosition Position => At(new VirtualSnapshotPoint(view.PointAt(Caret.Offset)), Affinity);

    /// <inheritdoc/>
    public bool OverwriteMode => view.Area.OverstrikeMode;

    /// <inheritdoc/>
    public bool InVirtualSpace => false;

    /// <inheritdoc/>
    public bool IsHidden
    {
        get;
        set
        {
            field = value;
            if (value)
            {
                Caret.Hide();
            }
            else
            {
                Caret.Show();
            }
        }
    }

    private Caret Caret => view.Area.Caret;

    private PositionAffinity Affinity => Caret.Position.IsAtEndOfLine ? PositionAffinity.Predecessor : PositionAffinity.Successor;

    private Rect Box => Caret.CalculateCaretRectangle();

    /// <inheritdoc/>
    public void EnsureVisible() => Caret.BringCaretToView();

    /// <inheritdoc/>
    public CaretPosition MoveTo(ITextViewLine textLine, double xCoordinate) => MoveTo(textLine, xCoordinate, captureHorizontalPosition: true);

    /// <inheritdoc/>
    public CaretPosition MoveTo(ITextViewLine textLine, double xCoordinate, bool captureHorizontalPosition) =>
        MoveTo(textLine.GetInsertionBufferPositionFromXCoordinate(xCoordinate), PositionAffinity.Successor, captureHorizontalPosition);

    /// <inheritdoc/>
    public CaretPosition MoveTo(ITextViewLine textLine) => MoveTo(textLine, double.IsNaN(Caret.DesiredXPos) ? Left : Caret.DesiredXPos, captureHorizontalPosition: false);

    /// <inheritdoc/>
    public CaretPosition MoveTo(SnapshotPoint bufferPosition) => MoveTo(new VirtualSnapshotPoint(bufferPosition));

    /// <inheritdoc/>
    public CaretPosition MoveTo(SnapshotPoint bufferPosition, PositionAffinity caretAffinity) => MoveTo(new VirtualSnapshotPoint(bufferPosition), caretAffinity);

    /// <inheritdoc/>
    public CaretPosition MoveTo(SnapshotPoint bufferPosition, PositionAffinity caretAffinity, bool captureHorizontalPosition) =>
        MoveTo(new VirtualSnapshotPoint(bufferPosition), caretAffinity, captureHorizontalPosition);

    /// <inheritdoc/>
    public CaretPosition MoveTo(VirtualSnapshotPoint bufferPosition) => MoveTo(bufferPosition, PositionAffinity.Successor);

    /// <inheritdoc/>
    public CaretPosition MoveTo(VirtualSnapshotPoint bufferPosition, PositionAffinity caretAffinity) => MoveTo(bufferPosition, caretAffinity, captureHorizontalPosition: true);

    /// <inheritdoc/>
    public CaretPosition MoveTo(VirtualSnapshotPoint bufferPosition, PositionAffinity caretAffinity, bool captureHorizontalPosition)
    {
        var column = Caret.DesiredXPos;
        Caret.Offset = bufferPosition.Position.TranslateTo(view.TextSnapshot, PointTrackingMode.Positive);
        if (!captureHorizontalPosition)
        {
            Caret.DesiredXPos = column;
        }

        return Position;
    }

    /// <inheritdoc/>
    public CaretPosition MoveToPreferredCoordinates() => MoveTo(ContainingTextViewLine);

    /// <inheritdoc/>
    public CaretPosition MoveToNextCaretPosition()
    {
        var point = Position.BufferPosition;

        return point.Position == point.Snapshot.Length ? Position : MoveTo(view.GetTextElementSpan(point).End);
    }

    /// <inheritdoc/>
    public CaretPosition MoveToPreviousCaretPosition()
    {
        var point = Position.BufferPosition;
        if (point.Position == 0)
        {
            return Position;
        }

        var line = point.GetContainingLine();

        return MoveTo(point == line.Start ? point.Snapshot.GetLineFromLineNumber(line.LineNumber - 1).End : view.GetTextElementSpan(point - 1).Start);
    }

    /// <summary>
    /// Tells extensions if the caret has moved.
    /// </summary>
    public void Tell()
    {
        var position = Position;
        var before = _told ?? At(new VirtualSnapshotPoint(view.TextSnapshot, 0), PositionAffinity.Successor);
        if (before == position)
        {
            return;
        }

        _told = position;
        PositionChanged?.Invoke(this, new CaretPositionChangedEventArgs(view, before, position));
    }

    private CaretPosition At(VirtualSnapshotPoint point, PositionAffinity affinity) =>
        new(point, view.BufferGraph.CreateMappingPoint(point.Position, PointTrackingMode.Positive), affinity);
}
