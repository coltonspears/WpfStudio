using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Keeps a submenu open until the pointer has settled on another entry of the same menu. WPF closes it once the pointer has been
/// beside its entry for the time Windows waits before it shows a menu, and the way to the submenu leads past there: over the menu's
/// edge, and over the entries below when the pointer takes the straight line. A PC that is set to show menus at once has a waiting
/// time of zero, and there the submenu closed as soon as the pointer left its entry.
/// </summary>
public static class SubmenuHover
{
    private static readonly DependencyProperty AimProperty =
        DependencyProperty.RegisterAttached("Aim", typeof(SubmenuAim), typeof(SubmenuHover));

    private static bool s_isWatching;

    /// <summary>
    /// The pointer that the menus of an element follow, when it isn't the mouse.
    /// </summary>
    internal static readonly DependencyProperty PointerProperty =
        DependencyProperty.RegisterAttached("Pointer", typeof(IMenuPointer), typeof(SubmenuHover),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>
    /// Has every menu of the application wait for the pointer.
    /// </summary>
    public static void WatchMenus()
    {
        if (s_isWatching)
        {
            return;
        }

        s_isWatching = true;
        EventManager.RegisterClassHandler(typeof(MenuItem), Mouse.PreviewMouseMoveEvent, new MouseEventHandler(OnMove), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(MenuItem), Mouse.MouseEnterEvent, new MouseEventHandler(OnEnter));
        EventManager.RegisterClassHandler(typeof(MenuItem), Mouse.MouseLeaveEvent, new MouseEventHandler(OnLeave));
    }

    private static void OnMove(object sender, MouseEventArgs args)
    {
        if (FindOpenHeader((MenuItem)sender) is { } header)
        {
            AimOf(header).Follow();
        }
    }

    private static void OnEnter(object sender, MouseEventArgs args)
    {
        var entry = (MenuItem)sender;
        if (FindOpenHeader(entry) is { } header && header != entry && AimOf(header).IsPassing(entry))
        {
            args.Handled = true;
        }
    }

    /// <summary>
    /// Leaving an entry never closes its submenu, entering another one does. A press is left to WPF, which has to know that the
    /// entry isn't held down any more.
    /// </summary>
    private static void OnLeave(object sender, MouseEventArgs args)
    {
        if (sender is MenuItem { Role: MenuItemRole.SubmenuHeader, IsSubmenuOpen: true, IsPressed: false })
        {
            args.Handled = true;
        }
    }

    private static MenuItem? FindOpenHeader(MenuItem entry)
    {
        if (ItemsControl.ItemsControlFromItemContainer(entry) is not { } menu)
        {
            return null;
        }

        return Enumerable
            .Range(0, menu.Items.Count)
            .Select(menu.ItemContainerGenerator.ContainerFromIndex)
            .OfType<MenuItem>()
            .FirstOrDefault(item => item is { Role: MenuItemRole.SubmenuHeader, IsSubmenuOpen: true });
    }

    private static SubmenuAim AimOf(MenuItem header)
    {
        if (header.GetValue(AimProperty) is SubmenuAim known)
        {
            return known;
        }

        var pointer = header.GetValue(PointerProperty) as IMenuPointer ?? new MousePointer();
        var aim = new SubmenuAim(header, pointer, TimeProvider.System);
        header.SetValue(AimProperty, aim);

        return aim;
    }
}
