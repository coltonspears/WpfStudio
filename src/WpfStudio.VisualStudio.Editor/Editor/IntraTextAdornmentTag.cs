using System;
using System.Windows;
using Microsoft.VisualStudio.Text.Tagging;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Puts a drawing between the characters of a line, or in place of some.
/// </summary>
public class IntraTextAdornmentTag : ITag
{
    /// <summary>
    /// Creates the tag.
    /// </summary>
    /// <param name="adornment">The drawing.</param>
    /// <param name="removalCallback">Is called when it is removed.</param>
    /// <param name="topSpace">The room above the line, or null for that of the line.</param>
    /// <param name="baseline">The baseline of the drawing, or null for its bottom.</param>
    /// <param name="textHeight">The height of the text part, or null for that of the drawing.</param>
    /// <param name="bottomSpace">The room below the line, or null for that of the line.</param>
    /// <param name="affinity">The character it belongs to, where it stands between two.</param>
    /// <param name="ranking">Its place among drawings at the same position.</param>
    public IntraTextAdornmentTag(UIElement adornment, AdornmentRemovedCallback removalCallback, double? topSpace, double? baseline, double? textHeight, double? bottomSpace, PositionAffinity? affinity, double ranking)
    {
        Adornment = adornment ?? throw new ArgumentNullException(nameof(adornment));
        RemovalCallback = removalCallback;
        TopSpace = topSpace;
        Baseline = baseline;
        TextHeight = textHeight;
        BottomSpace = bottomSpace;
        Affinity = affinity;
        Ranking = ranking;
    }

    /// <summary>
    /// Creates the tag.
    /// </summary>
    /// <param name="adornment">The drawing.</param>
    /// <param name="removalCallback">Is called when it is removed.</param>
    /// <param name="topSpace">The room above the line, or null for that of the line.</param>
    /// <param name="baseline">The baseline of the drawing, or null for its bottom.</param>
    /// <param name="textHeight">The height of the text part, or null for that of the drawing.</param>
    /// <param name="bottomSpace">The room below the line, or null for that of the line.</param>
    /// <param name="affinity">The character it belongs to, where it stands between two.</param>
    public IntraTextAdornmentTag(UIElement adornment, AdornmentRemovedCallback removalCallback, double? topSpace, double? baseline, double? textHeight, double? bottomSpace, PositionAffinity? affinity)
        : this(adornment, removalCallback, topSpace, baseline, textHeight, bottomSpace, affinity, 0)
    {
    }

    /// <summary>
    /// Creates the tag.
    /// </summary>
    /// <param name="adornment">The drawing.</param>
    /// <param name="removalCallback">Is called when it is removed.</param>
    /// <param name="affinity">The character it belongs to, where it stands between two.</param>
    public IntraTextAdornmentTag(UIElement adornment, AdornmentRemovedCallback removalCallback, PositionAffinity? affinity)
        : this(adornment, removalCallback, null, null, null, null, affinity, 0)
    {
    }

    /// <summary>
    /// Creates the tag.
    /// </summary>
    /// <param name="adornment">The drawing.</param>
    /// <param name="removalCallback">Is called when it is removed.</param>
    public IntraTextAdornmentTag(UIElement adornment, AdornmentRemovedCallback removalCallback)
        : this(adornment, removalCallback, null, null, null, null, null, 0)
    {
    }

    /// <summary>
    /// The drawing.
    /// </summary>
    public UIElement Adornment { get; }

    /// <summary>
    /// Is called when the drawing is removed.
    /// </summary>
    public AdornmentRemovedCallback RemovalCallback { get; }

    /// <summary>
    /// The room above the line, or null for that of the line.
    /// </summary>
    public double? TopSpace { get; }

    /// <summary>
    /// The baseline of the drawing, or null for its bottom.
    /// </summary>
    public double? Baseline { get; }

    /// <summary>
    /// The height of the text part, or null for that of the drawing.
    /// </summary>
    public double? TextHeight { get; }

    /// <summary>
    /// The room below the line, or null for that of the line.
    /// </summary>
    public double? BottomSpace { get; }

    /// <summary>
    /// The character it belongs to, where it stands between two.
    /// </summary>
    public PositionAffinity? Affinity { get; }

    /// <summary>
    /// Its place among drawings at the same position.
    /// </summary>
    public double Ranking { get; }
}
