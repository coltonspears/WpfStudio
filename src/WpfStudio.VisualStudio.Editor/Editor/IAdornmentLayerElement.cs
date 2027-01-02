using System.Windows;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// A drawing on a layer.
/// </summary>
public interface IAdornmentLayerElement
{
    /// <summary>
    /// The text that it belongs to.
    /// </summary>
    SnapshotSpan? VisualSpan { get; }

    /// <summary>
    /// What it moves with.
    /// </summary>
    AdornmentPositioningBehavior Behavior { get; }

    /// <summary>
    /// What it is known by.
    /// </summary>
    object Tag { get; }

    /// <summary>
    /// The drawing.
    /// </summary>
    UIElement Adornment { get; }

    /// <summary>
    /// Is called when it is removed.
    /// </summary>
    AdornmentRemovedCallback RemovedCallback { get; }
}
