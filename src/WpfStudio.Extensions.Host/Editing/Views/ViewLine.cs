using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media.TextFormatting;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Formatting;
using WpfStudio.Extensions.Host.Editing.Tags;
using AvalonLine = ICSharpCode.AvalonEdit.Rendering.VisualLine;
using TextBounds = Microsoft.VisualStudio.Text.Formatting.TextBounds;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// A line on the screen, for extensions. Its places count from the beginning of the text, not from what is visible.
/// </summary>
internal sealed class ViewLine : IWpfTextViewLine
{
    private readonly EditorView _view;
    private readonly AvalonLine _visual;
    private readonly TextLine _text;
    private readonly int _firstColumn;
    private readonly bool _isLast;
    private bool _isTold;

    /// <summary>
    /// Describes a line as AvalonEdit has laid it out.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="visual">The line, which takes several rows where it is wrapped.</param>
    /// <param name="text">The row.</param>
    public ViewLine(EditorView view, AvalonLine visual, TextLine text)
    {
        _view = view;
        _visual = visual;
        _text = text;
        _firstColumn = visual.GetTextLineVisualStartColumn(text);
        _isLast = ReferenceEquals(visual.TextLines.Last(), text);
        IsFirstTextViewLineForSnapshotLine = ReferenceEquals(visual.TextLines[0], text);
        Place(view.TextSnapshot);
    }

    /// <inheritdoc/>
    public object IdentityTag => this;

    /// <inheritdoc/>
    public ITextSnapshot Snapshot => Extent.Snapshot;

    /// <inheritdoc/>
    public bool IsFirstTextViewLineForSnapshotLine { get; }

    /// <inheritdoc/>
    public bool IsLastTextViewLineForSnapshotLine => _isLast;

    /// <inheritdoc/>
    public SnapshotSpan Extent { get; private set; }

    /// <inheritdoc/>
    public SnapshotSpan ExtentIncludingLineBreak { get; private set; }

    /// <inheritdoc/>
    public IMappingSpan ExtentAsMappingSpan => _view.BufferGraph.CreateMappingSpan(Extent, SpanTrackingMode.EdgeInclusive);

    /// <inheritdoc/>
    public IMappingSpan ExtentIncludingLineBreakAsMappingSpan => _view.BufferGraph.CreateMappingSpan(ExtentIncludingLineBreak, SpanTrackingMode.EdgeInclusive);

    /// <inheritdoc/>
    public SnapshotPoint Start => Extent.Start;

    /// <inheritdoc/>
    public SnapshotPoint End => Extent.End;

    /// <inheritdoc/>
    public SnapshotPoint EndIncludingLineBreak => ExtentIncludingLineBreak.End;

    /// <inheritdoc/>
    public int Length => Extent.Length;

    /// <inheritdoc/>
    public int LengthIncludingLineBreak => ExtentIncludingLineBreak.Length;

    /// <inheritdoc/>
    public int LineBreakLength => LengthIncludingLineBreak - Length;

    /// <inheritdoc/>
    public double Left => 0;

    /// <inheritdoc/>
    public double Top { get; private set; }

    /// <inheritdoc/>
    public double Height => _text.Height;

    /// <inheritdoc/>
    public double Bottom => Top + Height;

    /// <inheritdoc/>
    public double TextTop { get; private set; }

    /// <inheritdoc/>
    public double TextBottom => TextTop + TextHeight;

    /// <inheritdoc/>
    public double TextHeight { get; private set; }

    /// <inheritdoc/>
    public double TextLeft => 0;

    /// <inheritdoc/>
    public double TextWidth => _text.WidthIncludingTrailingWhitespace;

    /// <inheritdoc/>
    public double TextRight => TextLeft + TextWidth;

    /// <inheritdoc/>
    public double Width => TextWidth + (LineBreakLength > 0 ? EndOfLineWidth : 0);

    /// <inheritdoc/>
    public double Right => Left + Width;

    /// <inheritdoc/>
    public double Baseline => _text.Baseline;

    /// <inheritdoc/>
    public double EndOfLineWidth => _view.Area.TextView.WideSpaceWidth;

    /// <inheritdoc/>
    public double VirtualSpaceWidth => _view.Area.TextView.WideSpaceWidth;

    /// <inheritdoc/>
    public bool IsValid { get; private set; } = true;

    /// <inheritdoc/>
    public LineTransform LineTransform => DefaultLineTransform;

    /// <inheritdoc/>
    public LineTransform DefaultLineTransform { get; } = new(0, 0, 1);

    /// <inheritdoc/>
    public VisibilityState VisibilityState =>
        !IsValid || Bottom <= _view.ViewportTop || Top >= _view.ViewportBottom
            ? VisibilityState.Hidden
            : Top >= _view.ViewportTop && Bottom <= _view.ViewportBottom
                ? VisibilityState.FullyVisible
                : VisibilityState.PartiallyVisible;

    /// <inheritdoc/>
    public double DeltaY { get; private set; }

    /// <inheritdoc/>
    public TextViewLineChange Change { get; private set; } = TextViewLineChange.NewOrReformatted;

    /// <inheritdoc/>
    public Rect VisibleArea => new(_view.ViewportLeft, _view.ViewportTop, _view.ViewportWidth, _view.ViewportHeight);

    /// <inheritdoc/>
    public ReadOnlyCollection<TextLine> TextLines => new([_text]);

    /// <summary>
    /// The line is still on the screen after a new layout, perhaps elsewhere.
    /// </summary>
    /// <param name="snapshot">The text that is now shown.</param>
    public void Keep(ITextSnapshot snapshot)
    {
        // What extensions haven't heard yet adds up.
        var untold = _isTold ? 0 : DeltaY;
        var isNew = !_isTold && Change == TextViewLineChange.NewOrReformatted;
        var top = Top;
        Place(snapshot);
        DeltaY = untold + Top - top;
        if (!isNew)
        {
            Change = DeltaY == 0 ? TextViewLineChange.None : TextViewLineChange.Translated;
        }

        _isTold = false;
    }

    /// <summary>
    /// Extensions hear of the line as it is now.
    /// </summary>
    public void OnTold() => _isTold = true;

    /// <inheritdoc/>
    public SnapshotPoint? GetBufferPositionFromXCoordinate(double xCoordinate) => GetBufferPositionFromXCoordinate(xCoordinate, textOnly: false);

    /// <inheritdoc/>
    public SnapshotPoint? GetBufferPositionFromXCoordinate(double xCoordinate, bool textOnly)
    {
        if (xCoordinate < Left || xCoordinate >= Right)
        {
            return null;
        }

        return xCoordinate >= TextRight ? End : PointOf(_visual.GetVisualColumnFloor(new Point(xCoordinate, Top + (Height / 2)), allowVirtualSpace: false));
    }

    /// <inheritdoc/>
    public VirtualSnapshotPoint GetVirtualBufferPositionFromXCoordinate(double xCoordinate)
    {
        if (xCoordinate >= TextRight && _isLast)
        {
            return new VirtualSnapshotPoint(End, (int)((xCoordinate - TextRight) / VirtualSpaceWidth));
        }

        return new VirtualSnapshotPoint(xCoordinate <= Left ? Start : GetBufferPositionFromXCoordinate(xCoordinate) ?? End);
    }

    /// <inheritdoc/>
    public VirtualSnapshotPoint GetInsertionBufferPositionFromXCoordinate(double xCoordinate)
    {
        if (xCoordinate >= TextRight && _isLast)
        {
            return new VirtualSnapshotPoint(End, (int)Math.Round((xCoordinate - TextRight) / VirtualSpaceWidth));
        }

        return new VirtualSnapshotPoint(PointOf(_visual.GetVisualColumn(_text, Math.Max(0, xCoordinate), allowVirtualSpace: false)));
    }

    /// <inheritdoc/>
    public bool ContainsBufferPosition(SnapshotPoint bufferPosition) =>
        bufferPosition >= Start && (bufferPosition < EndIncludingLineBreak || (bufferPosition == EndIncludingLineBreak && _isLast && LineBreakLength == 0));

    /// <inheritdoc/>
    public bool IntersectsBufferSpan(SnapshotSpan bufferSpan) =>
        bufferSpan.Start <= EndIncludingLineBreak && bufferSpan.End >= Start && (ContainsBufferPosition(bufferSpan.Start) || bufferSpan.OverlapsWith(ExtentIncludingLineBreak));

    /// <inheritdoc/>
    public SnapshotSpan GetTextElementSpan(SnapshotPoint bufferPosition)
    {
        if (bufferPosition >= End)
        {
            return new SnapshotSpan(End, EndIncludingLineBreak);
        }

        var isPair = char.IsHighSurrogate(bufferPosition.GetChar()) && bufferPosition + 1 < End && char.IsLowSurrogate((bufferPosition + 1).GetChar());

        return new SnapshotSpan(bufferPosition, isPair ? 2 : 1);
    }

    /// <inheritdoc/>
    public TextBounds GetCharacterBounds(SnapshotPoint bufferPosition)
    {
        if (bufferPosition >= End)
        {
            return Bounds(TextRight, EndOfLineWidth);
        }

        // What an extension puts before the letter isn't part of it.
        var element = GetTextElementSpan(bufferPosition);
        var offset = element.Start.Position - _visual.FirstDocumentLine.Offset;
        var drawn = _visual.Elements.FirstOrDefault(drawn => drawn.RelativeTextOffset <= offset && offset < drawn.RelativeTextOffset + drawn.DocumentLength);
        var left = drawn is null ? XOf(element.Start) : _visual.GetTextLineVisualXPosition(_text, drawn.GetVisualColumn(offset));

        return Bounds(left, XOf(element.End) - left);
    }

    /// <inheritdoc/>
    public TextBounds GetCharacterBounds(VirtualSnapshotPoint bufferPosition) =>
        bufferPosition.IsInVirtualSpace
            ? Bounds(TextRight + (bufferPosition.VirtualSpaces * VirtualSpaceWidth), VirtualSpaceWidth)
            : GetCharacterBounds(bufferPosition.Position);

    /// <inheritdoc/>
    public TextBounds GetExtendedCharacterBounds(SnapshotPoint bufferPosition)
    {
        var bounds = GetCharacterBounds(bufferPosition);
        var left = XOf(bufferPosition);

        return Bounds(left, bounds.Right - left);
    }

    /// <inheritdoc/>
    public TextBounds GetExtendedCharacterBounds(VirtualSnapshotPoint bufferPosition) =>
        bufferPosition.IsInVirtualSpace ? GetCharacterBounds(bufferPosition) : GetExtendedCharacterBounds(bufferPosition.Position);

    /// <inheritdoc/>
    public TextBounds? GetAdornmentBounds(object identityTag)
    {
        var column = _firstColumn;
        foreach (var element in _visual.Elements.Where(element => element.VisualColumn >= _firstColumn && element.VisualColumn < _firstColumn + _text.Length))
        {
            column = element.VisualColumn;
            if (element is GapElement gap && Equals(gap.Tag.IdentityTag, identityTag))
            {
                var left = _visual.GetTextLineVisualXPosition(_text, column);

                return Bounds(left, _visual.GetTextLineVisualXPosition(_text, column + element.VisualLength) - left);
            }
        }

        return null;
    }

    /// <inheritdoc/>
    public ReadOnlyCollection<object> GetAdornmentTags(object providerTag) =>
        new(
        [
            .. _visual.Elements
                .OfType<GapElement>()
                .Where(gap => Equals(gap.Tag.ProviderTag, providerTag))
                .Select(gap => gap.Tag.IdentityTag)
        ]);

    /// <inheritdoc/>
    public Collection<TextBounds> GetNormalizedTextBounds(SnapshotSpan bufferSpan)
    {
        if (!IntersectsBufferSpan(bufferSpan))
        {
            return [];
        }

        var left = XOf(Later(bufferSpan.Start, Start));
        var right = bufferSpan.End > End && LineBreakLength > 0 ? TextRight + EndOfLineWidth : XOf(Earlier(bufferSpan.End, End));

        return [Bounds(left, Math.Max(0, right - left))];
    }

    /// <inheritdoc/>
    public TextRunProperties GetCharacterFormatting(SnapshotPoint bufferPosition)
    {
        var column = ColumnOf(bufferPosition);
        var element = _visual.Elements.LastOrDefault(element => element.VisualColumn <= column);

        return element is null ? _view.FormattedLineSource.DefaultTextProperties : element.TextRunProperties;
    }

    /// <summary>
    /// The line is no longer on the screen.
    /// </summary>
    public void Dispose() => IsValid = false;

    /// <inheritdoc/>
    public void SetChange(TextViewLineChange change) => throw Placed();

    /// <inheritdoc/>
    public void SetTop(double top) => throw Placed();

    /// <inheritdoc/>
    public void SetDeltaY(double deltaY) => throw Placed();

    /// <inheritdoc/>
    public void SetSnapshot(ITextSnapshot visualSnapshot, ITextSnapshot editSnapshot) => throw Placed();

    /// <inheritdoc/>
    public void SetLineTransform(LineTransform transform) => throw Placed();

    private static NotSupportedException Placed() => new("The editor places its lines itself.");

    private static SnapshotPoint Later(SnapshotPoint first, SnapshotPoint second) => first > second ? first : second;

    private static SnapshotPoint Earlier(SnapshotPoint first, SnapshotPoint second) => first < second ? first : second;

    private void Place(ITextSnapshot snapshot)
    {
        var line = _visual.FirstDocumentLine.Offset;
        var start = line + _visual.GetRelativeOffset(_firstColumn);
        var end = _isLast ? _visual.LastDocumentLine.EndOffset : line + _visual.GetRelativeOffset(_firstColumn + _text.Length);
        Extent = new SnapshotSpan(snapshot, Span.FromBounds(start, end));
        ExtentIncludingLineBreak = new SnapshotSpan(Extent.Start, Extent.Length + (_isLast ? _visual.LastDocumentLine.DelimiterLength : 0));
        Top = _visual.GetTextLineVisualYPosition(_text, VisualYPosition.LineTop);
        TextTop = _visual.GetTextLineVisualYPosition(_text, VisualYPosition.TextTop);
        TextHeight = _visual.GetTextLineVisualYPosition(_text, VisualYPosition.TextBottom) - TextTop;
    }

    private TextBounds Bounds(double left, double width) => new(left, Top, width, Height, TextTop, TextHeight);

    private int ColumnOf(SnapshotPoint point) => _visual.GetVisualColumn(point.Position - _visual.FirstDocumentLine.Offset);

    private double XOf(SnapshotPoint point) => point >= End ? TextRight : _visual.GetTextLineVisualXPosition(_text, ColumnOf(point));

    private SnapshotPoint PointOf(int column) =>
        new(Snapshot, Math.Clamp(_visual.FirstDocumentLine.Offset + _visual.GetRelativeOffset(column), Start, End));
}
