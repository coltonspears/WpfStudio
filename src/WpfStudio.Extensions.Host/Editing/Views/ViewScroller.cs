using System.Windows.Controls.Primitives;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// Scrolls the editor for extensions.
/// </summary>
/// <param name="view">The editor.</param>
internal sealed class ViewScroller(EditorView view) : IViewScroller
{
    private IScrollInfo Scroll => view.Area.TextView;

    /// <inheritdoc/>
    public void ScrollViewportVerticallyByPixels(double distanceToScroll) => Scroll.SetVerticalOffset(view.ViewportTop - distanceToScroll);

    /// <inheritdoc/>
    public void ScrollViewportVerticallyByLine(ScrollDirection direction) => ScrollViewportVerticallyByLines(direction, 1);

    /// <inheritdoc/>
    public void ScrollViewportVerticallyByLines(ScrollDirection direction, int count) =>
        ScrollViewportVerticallyByPixels(view.LineHeight * (direction == ScrollDirection.Up ? count : -count));

    /// <inheritdoc/>
    public bool ScrollViewportVerticallyByPage(ScrollDirection direction)
    {
        var before = view.ViewportTop;
        ScrollViewportVerticallyByPixels(view.ViewportHeight * (direction == ScrollDirection.Up ? 1 : -1));

        return view.ViewportTop != before;
    }

    /// <inheritdoc/>
    public void ScrollViewportHorizontallyByPixels(double distanceToScroll) => view.ViewportLeft += distanceToScroll;

    /// <inheritdoc/>
    public void EnsureSpanVisible(SnapshotSpan span) => EnsureSpanVisible(span, EnsureSpanVisibleOptions.None);

    /// <inheritdoc/>
    public void EnsureSpanVisible(VirtualSnapshotSpan span, EnsureSpanVisibleOptions options) => EnsureSpanVisible(span.SnapshotSpan, options);

    /// <inheritdoc/>
    public void EnsureSpanVisible(SnapshotSpan span, EnsureSpanVisibleOptions options)
    {
        var current = span.TranslateTo(view.TextSnapshot, SpanTrackingMode.EdgeInclusive);
        var first = view.GetTextViewLineContainingBufferPosition(current.Start);
        var last = view.GetTextViewLineContainingBufferPosition(current.End);
        var isVisible = first.Top >= view.ViewportTop && last.Bottom <= view.ViewportBottom;
        if (options.HasFlag(EnsureSpanVisibleOptions.AlwaysCenter) || (!isVisible && !options.HasFlag(EnsureSpanVisibleOptions.MinimumScroll)))
        {
            // What is too tall to be centred begins at the top.
            var top = first.Top - Math.Max(0, (view.ViewportHeight - (last.Bottom - first.Top)) / 2);
            Scroll.SetVerticalOffset(top);
        }
        else if (!isVisible)
        {
            var isAbove = first.Top < view.ViewportTop || options.HasFlag(EnsureSpanVisibleOptions.ShowStart);
            Scroll.SetVerticalOffset(isAbove ? first.Top : last.Bottom - view.ViewportHeight);
        }

        ShowColumns(first.GetCharacterBounds(current.Start).Left, last.GetCharacterBounds(current.End).Left);
    }

    /// <summary>
    /// Brings a line to a place on the screen.
    /// </summary>
    /// <param name="point">A position in the line.</param>
    /// <param name="distance">How far it is from the edge.</param>
    /// <param name="edge">The edge.</param>
    public void Show(SnapshotPoint point, double distance, ViewRelativePosition edge)
    {
        var line = view.GetTextViewLineContainingBufferPosition(point.TranslateTo(view.TextSnapshot, PointTrackingMode.Positive));
        Scroll.SetVerticalOffset(edge == ViewRelativePosition.Top ? line.Top - distance : line.Bottom + distance - view.ViewportHeight);
    }

    private void ShowColumns(double left, double right)
    {
        if (left < view.ViewportLeft || right > view.ViewportRight)
        {
            view.ViewportLeft = right - left < view.ViewportWidth && right > view.ViewportWidth ? right - view.ViewportWidth + (4 * view.LineHeight) : Math.Min(left, Math.Max(0, right - view.ViewportWidth));
        }
    }
}
