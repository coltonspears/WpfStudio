using System.Windows;
using System.Windows.Media;

namespace Microsoft.VisualStudio.Text.Formatting;

/// <summary>
/// A line that a view still places.
/// </summary>
public interface IFormattedLine : IWpfTextViewLine
{
    /// <summary>
    /// Draws the line.
    /// </summary>
    Visual GetOrCreateVisual();

    /// <summary>
    /// Forgets the drawing.
    /// </summary>
    void RemoveVisual();

    /// <summary>
    /// Says what is visible of the editor.
    /// </summary>
    void SetVisibleArea(Rect visibleArea);
}
