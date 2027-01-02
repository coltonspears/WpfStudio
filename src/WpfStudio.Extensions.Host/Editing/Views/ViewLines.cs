using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// The lines that are laid out, from top to bottom.
/// </summary>
/// <param name="view">The editor.</param>
/// <param name="lines">The lines.</param>
#pragma warning disable CS8644 // The interface comes from source without nullable annotations.
internal sealed class ViewLines(EditorView view, IList<ViewLine> lines) : ReadOnlyCollection<ITextViewLine>([.. lines]), IWpfTextViewLineCollection
#pragma warning restore CS8644
{
    private static readonly Thickness s_linePadding = new(0, 0, 0, 1);

    /// <inheritdoc/>
    public bool IsValid { get; private set; } = true;

    /// <inheritdoc/>
    public ReadOnlyCollection<IWpfTextViewLine> WpfTextViewLines { get; } = new([.. lines]);

    /// <inheritdoc/>
    public IWpfTextViewLine FirstVisibleLine => lines.FirstOrDefault(line => line.VisibilityState != VisibilityState.Hidden) ?? lines.First();

    /// <inheritdoc/>
    public IWpfTextViewLine LastVisibleLine => lines.LastOrDefault(line => line.VisibilityState != VisibilityState.Hidden) ?? lines.Last();

    /// <inheritdoc/>
    public SnapshotSpan FormattedSpan => lines.Count == 0 ? new SnapshotSpan(view.TextSnapshot, 0, 0) : new SnapshotSpan(lines[0].Start, lines.Last().EndIncludingLineBreak);

    /// <inheritdoc/>
    ITextViewLine ITextViewLineCollection.FirstVisibleLine => FirstVisibleLine;

    /// <inheritdoc/>
    ITextViewLine ITextViewLineCollection.LastVisibleLine => LastVisibleLine;

    /// <inheritdoc/>
    IWpfTextViewLine IWpfTextViewLineCollection.this[int index] => lines[index];

    /// <summary>
    /// Another list takes the place of this one.
    /// </summary>
    public void Invalidate() => IsValid = false;

    /// <inheritdoc/>
    public bool ContainsBufferPosition(SnapshotPoint bufferPosition) => Find(bufferPosition) is not null;

    /// <inheritdoc/>
    public bool IntersectsBufferSpan(SnapshotSpan bufferSpan) => lines.Any(line => line.IntersectsBufferSpan(bufferSpan));

    /// <inheritdoc/>
    public IWpfTextViewLine? GetTextViewLineContainingBufferPosition(SnapshotPoint bufferPosition) => Find(bufferPosition);

    /// <inheritdoc/>
    ITextViewLine? ITextViewLineCollection.GetTextViewLineContainingBufferPosition(SnapshotPoint bufferPosition) => Find(bufferPosition);

    /// <inheritdoc/>
    public ITextViewLine? GetTextViewLineContainingYCoordinate(double y) => lines.FirstOrDefault(line => y >= line.Top && y < line.Bottom);

    /// <inheritdoc/>
    public Collection<ITextViewLine> GetTextViewLinesIntersectingSpan(SnapshotSpan bufferSpan) => new([.. lines.Where(line => line.IntersectsBufferSpan(bufferSpan))]);

    /// <inheritdoc/>
    public SnapshotSpan GetTextElementSpan(SnapshotPoint bufferPosition) => LineOf(bufferPosition).GetTextElementSpan(bufferPosition);

    /// <inheritdoc/>
    public TextBounds GetCharacterBounds(SnapshotPoint bufferPosition) => LineOf(bufferPosition).GetCharacterBounds(bufferPosition);

    /// <inheritdoc/>
    public Collection<TextBounds> GetNormalizedTextBounds(SnapshotSpan bufferSpan) => new([.. lines.SelectMany(line => line.GetNormalizedTextBounds(bufferSpan))]);

    /// <inheritdoc/>
    public int GetIndexOfTextLine(ITextViewLine textLine) => IndexOf(textLine);

    /// <inheritdoc/>
    public Geometry? GetMarkerGeometry(SnapshotSpan bufferSpan) => GetMarkerGeometry(bufferSpan, clipToViewport: true, s_linePadding);

    /// <inheritdoc/>
    public Geometry? GetMarkerGeometry(SnapshotSpan bufferSpan, bool clipToViewport, Thickness padding) =>
        // Within one line the outline keeps to the text, over several it leaves no gaps between them.
        lines.Count(line => line.IntersectsBufferSpan(bufferSpan)) > 1
            ? GetLineMarkerGeometry(bufferSpan, clipToViewport, padding)
            : GetTextMarkerGeometry(bufferSpan, clipToViewport, padding);

    /// <inheritdoc/>
    public Geometry? GetTextMarkerGeometry(SnapshotSpan bufferSpan) => GetTextMarkerGeometry(bufferSpan, clipToViewport: true, s_linePadding);

    /// <inheritdoc/>
    public Geometry? GetTextMarkerGeometry(SnapshotSpan bufferSpan, bool clipToViewport, Thickness padding) =>
        Outline(bufferSpan, clipToViewport, padding, bounds => new Rect(bounds.Left, bounds.TextTop, bounds.Width, bounds.TextHeight));

    /// <inheritdoc/>
    public Geometry? GetLineMarkerGeometry(SnapshotSpan bufferSpan) => GetLineMarkerGeometry(bufferSpan, clipToViewport: true, default);

    /// <inheritdoc/>
    public Geometry? GetLineMarkerGeometry(SnapshotSpan bufferSpan, bool clipToViewport, Thickness padding) =>
        Outline(bufferSpan, clipToViewport, padding, bounds => new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height));

    private ViewLine? Find(SnapshotPoint point) => lines.FirstOrDefault(line => line.ContainsBufferPosition(point));

    private ViewLine LineOf(SnapshotPoint point) => Find(point) ?? throw new ArgumentOutOfRangeException(nameof(point), "The position is not on the screen.");

    private Geometry? Outline(SnapshotSpan span, bool isClipped, Thickness padding, Func<TextBounds, Rect> shape)
    {
        // The builder joins the rectangles of neighbouring lines into one outline.
        var builder = new BackgroundGeometryBuilder { AlignToWholePixels = false };
        var limit = new Rect(view.ViewportLeft - 2, view.ViewportTop - 2, view.ViewportWidth + 4, view.ViewportHeight + 4);
        foreach (var bounds in GetNormalizedTextBounds(span))
        {
            var box = shape(bounds);
            box = new Rect(
                box.X - padding.Left,
                box.Y - padding.Top,
                Math.Max(0, box.Width + padding.Left + padding.Right),
                Math.Max(0, box.Height + padding.Top + padding.Bottom));
            if (isClipped)
            {
                box.Intersect(limit);
            }

            if (box is { IsEmpty: false, Width: > 0 })
            {
                builder.AddRectangle(box.Left, box.Top, box.Right, box.Bottom);
            }
        }

        return builder.CreateGeometry();
    }
}
