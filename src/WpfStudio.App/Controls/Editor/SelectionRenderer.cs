using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls.Editor;

/// <summary>Draws the selected text in place of the text area, whose own shape also covers the row of references above a declaration.</summary>
internal sealed class SelectionRenderer : IBackgroundRenderer
{
    public const double CornerRadius = 2;
    private readonly EditorSurface _owner;

    private SelectionRenderer(EditorSurface owner)
    {
        _owner = owner;
    }

    public KnownLayer Layer => KnownLayer.Selection;

    public static void Install(EditorSurface owner)
    {
        owner.TextArea.SelectionBrush = null;
        owner.TextArea.SelectionBorder = null;
        owner.TextArea.SelectionForeground = null;
        owner.TextArea.TextView.BackgroundRenderers.Add(new SelectionRenderer(owner));
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        var selection = _owner.TextArea.Selection;
        if (selection.IsEmpty || !textView.VisualLinesValid) return;
        var shape = new BackgroundGeometryBuilder
        {
            AlignToWholePixels = true,
            CornerRadius = CornerRadius
        };
        foreach (var part in selection.Segments) TextRows.AddSelected(shape, textView, part, selection.EnableVirtualSpace);
        if (shape.CreateGeometry() is { } geometry) drawingContext.DrawGeometry(_owner.TryFindResource("EditorSelectionBrush") as Brush, null, geometry);
    }
}
