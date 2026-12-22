using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls.Editor;

/// <summary>A narrow strip left of the breakpoints with a ribbon on each bookmarked line.</summary>
internal sealed class BookmarkMargin(EditorSurface owner) : AbstractMargin
{
    protected override Size MeasureOverride(Size availableSize) => new(owner.ViewModel is { BookmarkLines.Count: > 0 } ? 12 : 4, 0);

    protected override void OnRender(DrawingContext context)
    {
        if (TextView is not { VisualLinesValid: true } view || owner.ViewModel is not { BookmarkLines.Count: > 0 } model) return;
        context.DrawRectangle(owner.TryFindResource("EditorBrush") as Brush ?? Brushes.Transparent, null, new Rect(RenderSize));
        var brush = owner.TryFindResource("AccentBrush") as Brush ?? Brushes.SteelBlue;
        var lines = model.BookmarkLines;
        foreach (var visual in view.VisualLines)
        {
            int line = visual.FirstDocumentLine.LineNumber;
            if (!Contains(lines, line)) continue;
            double y = visual.VisualTop - view.VerticalOffset + visual.Height / 2;
            // A ribbon: a narrow flag with a notch at its foot.
            var ribbon = new StreamGeometry();
            using (var g = ribbon.Open())
            {
                g.BeginFigure(new Point(3, y - 6), true, true);
                g.LineTo(new Point(10, y - 6), true, false);
                g.LineTo(new Point(10, y + 6), true, false);
                g.LineTo(new Point(6.5, y + 3), true, false);
                g.LineTo(new Point(3, y + 6), true, false);
            }
            ribbon.Freeze();
            context.DrawGeometry(brush, null, ribbon);
        }
    }

    private static bool Contains(IReadOnlyList<int> sorted, int line)
    {
        int low = 0, high = sorted.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (sorted[middle] == line) return true;
            if (sorted[middle] < line) low = middle + 1; else high = middle - 1;
        }
        return false;
    }

    /// <summary>The bookmarks changed: the strip may grow or shrink, and redraws.</summary>
    public void Refresh()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView != null) oldTextView.VisualLinesChanged -= Redraw;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView != null) newTextView.VisualLinesChanged += Redraw;
    }

    private void Redraw(object? sender, EventArgs e) => InvalidateVisual();
}
