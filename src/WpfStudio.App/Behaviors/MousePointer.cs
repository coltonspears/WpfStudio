using System.Windows;
using System.Windows.Input;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// The pointer of the mouse.
/// </summary>
internal sealed class MousePointer : IMenuPointer
{
    /// <inheritdoc/>
    public Point PositionOnScreen(FrameworkElement element) => element.PointToScreen(Mouse.GetPosition(element));
}
