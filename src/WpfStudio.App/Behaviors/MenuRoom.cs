using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfStudio.App.Services;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Lets a menu be as tall as there is room for on its screen before it scrolls. One that opens under its title ends at the bottom of
/// the screen: were it taller it would be pushed up over the title, and the click that opened it would choose the entry there.
/// </summary>
public static class MenuRoom
{
    private const double Least = 200;
    /// <summary>What the menu's template adds: its distance from the title, border, padding and the margin its shadow is drawn in.</summary>
    private const double Around = 32;
    private static bool s_isFollowing;

    /// <summary>How tall the entries of a menu item's own menu may be.</summary>
    public static readonly DependencyProperty HeightProperty =
        DependencyProperty.RegisterAttached("Height", typeof(double), typeof(MenuRoom), new PropertyMetadata(640.0));

    public static double GetHeight(DependencyObject item) => (double)item.GetValue(HeightProperty);

    public static void SetHeight(DependencyObject item, double value) => item.SetValue(HeightProperty, value);

    /// <summary>Has every menu of the application measure its screen as it opens.</summary>
    public static void FollowScreens()
    {
        if (s_isFollowing) return;
        s_isFollowing = true;
        EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent, new RoutedEventHandler(Measure));
    }

    /// <summary>The room for the entries of a menu, from the room there is for it with its frame.</summary>
    internal static double ForEntries(double room) => Math.Max(Least, Math.Floor(room - Around));

    private static void Measure(object sender, RoutedEventArgs args)
    {
        // The event goes on to the items around the one that opened.
        if (!ReferenceEquals(sender, args.OriginalSource) || sender is not MenuItem item) return;
        if (TitleBarController.WorkArea(item) is not { } screen) return;
        double top = item.Role == MenuItemRole.TopLevelHeader ? item.PointToScreen(new Point(0, item.ActualHeight)).Y : screen.Top;
        SetHeight(item, ForEntries((screen.Bottom - top) / VisualTreeHelper.GetDpi(item).DpiScaleY));
    }
}
