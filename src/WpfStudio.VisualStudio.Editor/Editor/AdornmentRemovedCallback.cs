using System.Windows;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Is called when a drawing has been removed from its layer.
/// </summary>
/// <param name="tag">What the drawing was known by.</param>
/// <param name="element">The drawing.</param>
public delegate void AdornmentRemovedCallback(object tag, UIElement element);
