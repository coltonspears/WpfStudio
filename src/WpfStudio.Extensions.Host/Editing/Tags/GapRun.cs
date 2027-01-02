using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using Microsoft.VisualStudio.Text.Tagging;

namespace WpfStudio.Extensions.Host.Editing.Tags;

/// <summary>
/// Keeps a place in a line empty.
/// </summary>
/// <param name="tag">How large it is.</param>
/// <param name="properties">The look of the line.</param>
internal sealed class GapRun(SpaceNegotiatingAdornmentTag tag, TextRunProperties properties) : TextEmbeddedObject
{
    /// <inheritdoc/>
    public override LineBreakCondition BreakBefore => LineBreakCondition.BreakPossible;

    /// <inheritdoc/>
    public override LineBreakCondition BreakAfter => LineBreakCondition.BreakPossible;

    /// <inheritdoc/>
    public override bool HasFixedSize => true;

    /// <inheritdoc/>
    public override CharacterBufferReference CharacterBufferReference => default;

    /// <inheritdoc/>
    public override int Length => 1;

    /// <inheritdoc/>
    public override TextRunProperties Properties => properties;

    /// <inheritdoc/>
    public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) => new(tag.Width, tag.TopSpace + tag.TextHeight + tag.BottomSpace, tag.TopSpace + tag.Baseline);

    /// <inheritdoc/>
    public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) => new(0, -tag.TopSpace - tag.Baseline, tag.Width, tag.TopSpace + tag.TextHeight + tag.BottomSpace);

    /// <inheritdoc/>
    public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways)
    {
        // The extension draws here, on a layer of its own.
    }
}
