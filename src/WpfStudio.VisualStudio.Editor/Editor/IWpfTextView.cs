using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.VisualStudio.Text.Formatting;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// An editor that is shown with WPF.
/// </summary>
public interface IWpfTextView : ITextView2
{
    /// <summary>
    /// The element that shows the text.
    /// </summary>
    FrameworkElement VisualElement { get; }

    /// <summary>
    /// What is behind the text.
    /// </summary>
    Brush Background { get; set; }

    /// <summary>
    /// The lines that are laid out.
    /// </summary>
    new IWpfTextViewLineCollection TextViewLines { get; }

    /// <summary>
    /// The size of a line and a character.
    /// </summary>
    IFormattedLineSource FormattedLineSource { get; }

    /// <summary>
    /// Says how much room lines need.
    /// </summary>
    ILineTransformSource LineTransformSource { get; }

    /// <summary>
    /// How much the text is magnified, in per cent.
    /// </summary>
    double ZoomLevel { get; set; }

    /// <summary>
    /// The background has changed.
    /// </summary>
    event EventHandler<BackgroundBrushChangedEventArgs> BackgroundBrushChanged;

    /// <summary>
    /// The magnification has changed.
    /// </summary>
    event EventHandler<ZoomLevelChangedEventArgs> ZoomLevelChanged;

    /// <summary>
    /// A layer to draw on.
    /// </summary>
    IAdornmentLayer GetAdornmentLayer(string name);

    /// <summary>
    /// Places pop-ups that must not cover each other.
    /// </summary>
    new ISpaceReservationManager GetSpaceReservationManager(string name);

    /// <summary>
    /// The line with a position, laid out if need be.
    /// </summary>
    new IWpfTextViewLine GetTextViewLineContainingBufferPosition(SnapshotPoint bufferPosition);
}
