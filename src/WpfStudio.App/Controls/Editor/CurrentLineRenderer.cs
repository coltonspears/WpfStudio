using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Highlights the caret's line behind its text only. AvalonEdit's own highlight, which this takes the place of, also covers the
/// row above the text where a member's references stand.
/// </summary>
internal sealed class CurrentLineRenderer : IBackgroundRenderer
{
    private readonly EditorSurface _owner;

    public CurrentLineRenderer(EditorSurface owner)
    {
        _owner = owner;
        var view = owner.TextArea.TextView;
        // AvalonEdit's stays in place, unseen: it is what has this layer drawn again when the caret goes to another line.
        view.CurrentLineBackground = Brushes.Transparent;
        view.CurrentLineBorder = new Pen(Brushes.Transparent, 0);
        view.BackgroundRenderers.Insert(0, this);
    }

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!_owner.Options.HighlightCurrentLine || !textView.VisualLinesValid) return;
        if (textView.GetVisualLine(textView.HighlightedLine) is not { } line) return;
        var shape = new BackgroundGeometryBuilder
        {
            AlignToWholePixels = true
        };
        shape.AddRectangle(textView, TextRows.OfLine(textView, line));
        drawingContext.DrawGeometry(_owner.TryFindResource("EditorLineBrush") as Brush, null, shape.CreateGeometry());
    }
}
