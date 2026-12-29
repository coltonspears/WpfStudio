using System.Windows;
using System.Windows.Controls;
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
            double scale = System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleY;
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
}
