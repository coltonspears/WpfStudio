using System;
using System.Collections.ObjectModel;
using System.Windows;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// A layer of an editor that holds drawings.
/// </summary>
public interface IAdornmentLayer
{
    /// <summary>
    /// The editor.
    /// </summary>
    IWpfTextView TextView { get; }

    /// <summary>
    /// The layer is empty.
    /// </summary>
    bool IsEmpty { get; }

    /// <summary>
    /// How much the layer covers what is below it.
    /// </summary>
    double Opacity { get; set; }

    /// <summary>
    /// What is on the layer.
    /// </summary>
    ReadOnlyCollection<IAdornmentLayerElement> Elements { get; }

    /// <summary>
    /// Adds a drawing. Returns false if its text is not on the screen.
    /// </summary>
    bool AddAdornment(AdornmentPositioningBehavior behavior, SnapshotSpan? visualSpan, object tag, UIElement adornment, AdornmentRemovedCallback removedCallback);

    /// <summary>
    /// Adds a drawing that moves with its text. Returns false if that is not on the screen.
    /// </summary>
    bool AddAdornment(SnapshotSpan visualSpan, object tag, UIElement adornment);

    /// <summary>
    /// Removes a drawing.
    /// </summary>
    void RemoveAdornment(UIElement adornment);

    /// <summary>
    /// Removes the drawings with a tag.
    /// </summary>
    void RemoveAdornmentsByTag(object tag);

    /// <summary>
    /// Removes the drawings of a part of the text.
    /// </summary>
    void RemoveAdornmentsByVisualSpan(SnapshotSpan visualSpan);

    /// <summary>
    /// Removes all drawings.
    /// </summary>
    void RemoveAllAdornments();

    /// <summary>
    /// Removes some drawings.
    /// </summary>
    void RemoveMatchingAdornments(Predicate<IAdornmentLayerElement> match);

    /// <summary>
    /// Removes some drawings of a part of the text.
    /// </summary>
    void RemoveMatchingAdornments(SnapshotSpan visualSpan, Predicate<IAdornmentLayerElement> match);
}
