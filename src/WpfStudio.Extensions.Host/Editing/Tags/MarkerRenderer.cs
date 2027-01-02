using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Tagging;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Tags;

/// <summary>
/// Highlights what extensions mark.
/// </summary>
/// <param name="view">The editor.</param>
/// <param name="parts">Has the tags and the looks.</param>
internal sealed class MarkerRenderer(EditorView view, ViewParts parts) : TagRenderer<ITextMarkerTag>(view, parts)
{
    /// <inheritdoc/>
    public override KnownLayer Layer => KnownLayer.Background;

    /// <inheritdoc/>
    protected override IEnumerable<IMappingTagSpan<ITextMarkerTag>> Order(IEnumerable<IMappingTagSpan<ITextMarkerTag>> tags) =>
        tags.OrderBy(tag => Formats.GetProperties(tag.Tag.Type)[MarkerFormatDefinition.ZOrderId] as int? ?? 0);

    /// <inheritdoc/>
    protected override void Draw(TextView textView, DrawingContext drawing, ITextMarkerTag tag, SnapshotSpan span)
    {
        var format = Formats.GetProperties(tag.Type);
        var fill = (format[MarkerFormatDefinition.FillId] ?? format[EditorFormatDefinition.BackgroundBrushId]) as Brush;
        var border = format[MarkerFormatDefinition.BorderId] as Pen;
        if (border is null && format[EditorFormatDefinition.ForegroundBrushId] is Brush line)
        {
            border = new Pen(line, 0.5);
        }

        var outline = new BackgroundGeometryBuilder { AlignToWholePixels = true, CornerRadius = 1 };
        outline.AddSegment(textView, new TextSegment { StartOffset = span.Start, Length = span.Length });
        if (outline.CreateGeometry() is { } geometry)
        {
            drawing.DrawGeometry(fill, border, geometry);
        }
    }
}
