using System.Windows;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Layers;

/// <summary>
/// Something that an extension has put over or under the text.
/// </summary>
/// <param name="visualSpan">The text it belongs to, if any.</param>
/// <param name="behavior">How it moves.</param>
/// <param name="tag">What the extension knows it by.</param>
/// <param name="adornment">The element itself.</param>
/// <param name="removedCallback">Called when it goes.</param>
internal sealed class AdornmentElement(SnapshotSpan? visualSpan, AdornmentPositioningBehavior behavior, object? tag, UIElement adornment, AdornmentRemovedCallback? removedCallback)
    : IAdornmentLayerElement
{
    /// <inheritdoc/>
    public SnapshotSpan? VisualSpan { get; private set; } = visualSpan;

    /// <inheritdoc/>
    public AdornmentPositioningBehavior Behavior { get; } = behavior;

    /// <inheritdoc/>
    public object? Tag { get; } = tag;

    /// <inheritdoc/>
    public UIElement Adornment { get; } = adornment;

    /// <inheritdoc/>
    public AdornmentRemovedCallback? RemovedCallback { get; } = removedCallback;

    /// <summary>
    /// Moves the element's text to a later version.
    /// </summary>
    /// <param name="snapshot">The version.</param>
    public void MoveTo(ITextSnapshot snapshot) => VisualSpan = VisualSpan?.TranslateTo(snapshot, SpanTrackingMode.EdgeInclusive);
}
