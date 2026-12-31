using System.Windows;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Tells where the pointer is while a menu is open.
/// </summary>
internal interface IMenuPointer
{
    /// <summary>
    /// The pointer's position in pixels of the screen, asked through an element that is on it.
    /// </summary>
    Point PositionOnScreen(FrameworkElement element);
}
