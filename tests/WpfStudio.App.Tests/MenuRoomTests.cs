using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfStudio.App.Behaviors;
using WpfStudio.App.Services;

namespace WpfStudio.App.Tests;

public sealed class MenuRoomTests
{
    [Theory]
    [InlineData(1000, 968)]
    [InlineData(100, 200)] // A window at the bottom of the screen still gets a menu to read.
    public void TheEntriesLeaveRoomForTheMenusFrame(double room, double entries) => Assert.Equal(entries, MenuRoom.ForEntries(room));

    [Fact]
    public Task AMenuEndsWhereItsScreenDoes() => WpfTest.RunAsync(() =>
    {
        MenuRoom.FollowScreens();
        var inner = new MenuItem
        {
            Header = "Inner",
            Items = { new MenuItem { Header = "Entry" } }
        };
        var title = new MenuItem
        {
            Header = "Title",
            Items = { inner }
        };
        var window = new Window
        {
            Content = new Menu
            {
                Items = { title },
                VerticalAlignment = VerticalAlignment.Top
            },
            Width = 300,
            Height = 200,
            ShowInTaskbar = false,
            ShowActivated = false
        };
        window.Show();
        try
        {
            var screen = TitleBarController.WorkArea(window)!.Value;
            double scale = VisualTreeHelper.GetDpi(window).DpiScaleY;
            title.IsSubmenuOpen = true;
            WpfTest.Settle();
            double under = (screen.Bottom - title.PointToScreen(new Point(0, title.ActualHeight)).Y) / scale;
            Assert.Equal(MenuRoom.ForEntries(under), MenuRoom.GetHeight(title));

            // One beside its entry may use the whole screen. Opening it leaves the first as it is.
            inner.IsSubmenuOpen = true;
            WpfTest.Settle();
            Assert.Equal(MenuRoom.ForEntries(screen.Height / scale), MenuRoom.GetHeight(inner));
            Assert.Equal(MenuRoom.ForEntries(under), MenuRoom.GetHeight(title));
        }
        finally
        {
            window.Close();
        }
        return Task.CompletedTask;
    });

    /// <summary>
    /// The theme's template has to use the height that is measured. The window here declares no namespaces: the title bar's view does
    /// not declare the one of <see cref="MenuRoom"/> either, so the template must not depend on it.
    /// </summary>
    [Fact]
    public Task AMenuTallerThanItsRoomScrollsUnderItsTitle() => WpfTest.RunAsync(() =>
    {
        MenuRoom.FollowScreens();

        var title = new MenuItem
        {
            Header = "Title"
        };
        for (int entry = 0; entry < 300; entry++)
        {
            title.Items.Add(new MenuItem
            {
                Header = $"Entry {entry}"
            });
        }

        var window = new Window
        {
            Resources = WpfTest.Theme(),
            Content = new Menu
            {
                Items = { title },
                VerticalAlignment = VerticalAlignment.Top
            },
            Width = 300,
            Height = 200,
            ShowInTaskbar = false,
            ShowActivated = false
        };
        window.Show();
        try
        {
            var screen = Assert.NotNull(TitleBarController.WorkArea(window));

            title.IsSubmenuOpen = true;
            WpfTest.Settle();

            var entries = FindEntriesScroller(title);
            Assert.Equal(MenuRoom.GetHeight(title), entries.MaxHeight);
            Assert.True(entries.ScrollableHeight > 0, "A menu taller than its room should scroll.");

            double under = title.PointToScreen(new Point(0, title.ActualHeight)).Y;
            Assert.InRange(entries.PointToScreen(new Point()).Y, under, screen.Bottom);
            Assert.InRange(entries.PointToScreen(new Point(0, entries.ActualHeight)).Y, under, screen.Bottom);
        }
        finally
        {
            window.Close();
        }
    });

    private static ScrollViewer FindEntriesScroller(MenuItem openMenu)
    {
        DependencyObject? parent = openMenu.ItemContainerGenerator.ContainerFromIndex(0);
        while (parent is not null and not ScrollViewer)
        {
            parent = VisualTreeHelper.GetParent(parent);
        }

        return Assert.IsType<ScrollViewer>(parent);
    }
}
