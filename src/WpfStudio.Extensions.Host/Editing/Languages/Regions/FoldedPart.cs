using ICSharpCode.AvalonEdit.Folding;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Outlining;
using Microsoft.VisualStudio.Text.Tagging;

namespace WpfStudio.Extensions.Host.Editing.Languages.Regions;

/// <summary>
/// A part of the text that can be folded, as extensions know it.
/// </summary>
/// <param name="section">The part.</param>
/// <param name="extent">Its text.</param>
/// <param name="tag">The mark that it comes from.</param>
/// <param name="outline">The outline that it is in.</param>
internal sealed class FoldedPart(FoldingSection section, ITrackingSpan extent, IOutliningRegionTag tag, Outline outline) : ICollapsed
{
    /// <summary>
    /// The part.
    /// </summary>
    public FoldingSection Section => section;

    /// <inheritdoc/>
    public ITrackingSpan Extent => extent;

    /// <inheritdoc/>
    public bool IsCollapsed => section.IsFolded;

    /// <inheritdoc/>
    public bool IsCollapsible => true;

    /// <inheritdoc/>
    public object? CollapsedForm => tag.CollapsedForm;

    /// <inheritdoc/>
    public object? CollapsedHintForm => tag.CollapsedHintForm;

    /// <inheritdoc/>
    public IOutliningRegionTag Tag => tag;

    /// <inheritdoc/>
    public IEnumerable<ICollapsed> CollapsedChildren => outline.Inside(section).Where(part => part.IsCollapsed);
}
