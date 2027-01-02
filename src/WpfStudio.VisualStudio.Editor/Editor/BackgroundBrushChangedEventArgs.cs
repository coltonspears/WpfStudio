using System;
using System.Windows.Media;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// The background of an editor has changed.
/// </summary>
/// <param name="newBackgroundBrush">The new background.</param>
public class BackgroundBrushChangedEventArgs(Brush newBackgroundBrush) : EventArgs
{
    /// <summary>
    /// The new background.
    /// </summary>
    public Brush NewBackgroundBrush { get; } = newBackgroundBrush;
}
