using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WpfStudio.App.Behaviors;

namespace WpfStudio.App.Tests;

public sealed class SubmenuHoverTests
{
    // Longer than a menu of WPF waits before it opens or closes a submenu.
    private static readonly TimeSpan LongerThanMenusWait = TimeSpan.FromMilliseconds(SystemParameters.MenuShowDelay + 500);

    [Fact]
    public Task ASubmenuStaysOpenWhileThePointerIsBesideItsEntry() => RunWithOpenSubmenuAsync(async menu =>
    {
        menu.MovePointerTo(menu.Header, menu.Header.ActualWidth - 6, 10);
        menu.MovePointerTo(menu.Header, menu.Header.ActualWidth + 1, 10);
        await Task.Delay(LongerThanMenusWait);

        Assert.False(menu.Header.IsMouseOver);
        Assert.True(menu.Header.IsSubmenuOpen);
    });

    [Fact]
    public Task AnEntryOnTheWayToTheSubmenuWaits() => RunWithOpenSubmenuAsync(async menu =>
    {
        double start = menu.Header.ActualWidth - 80;
        menu.MovePointerTo(menu.Header, start, 10);
        for (int step = 0; step < 60; step += 6)
        {
            menu.MovePointerTo(menu.Header, start + step, 10 + (step * 0.8));
            await Task.Delay(15);
        }

        Assert.True(menu.Other.IsMouseOver);
        Assert.False(menu.Other.IsHighlighted);
        Assert.True(menu.Header.IsSubmenuOpen);
    });

    [Fact]
    public Task AnEntryThePointerStaysOnClosesTheSubmenu() => RunWithOpenSubmenuAsync(async menu =>
    {
        double start = menu.Header.ActualWidth - 80;
        menu.MovePointerTo(menu.Header, start, 10);
        menu.MovePointerTo(menu.Other, start + 30, 10);
        Assert.True(menu.Header.IsSubmenuOpen);

        await Task.Delay(LongerThanMenusWait);

        Assert.True(menu.Other.IsHighlighted);
        Assert.False(menu.Header.IsSubmenuOpen);
    });

    [Fact]
    public Task AnEntryThatIsNotOnTheWayIsEnteredAtOnce() => RunWithOpenSubmenuAsync(menu =>
    {
        menu.MovePointerTo(menu.Header, 30, 10);
        menu.MovePointerTo(menu.Other, 30, 10);

        Assert.True(menu.Other.IsHighlighted);

        return Task.CompletedTask;
    });

    private static Task RunWithOpenSubmenuAsync(Func<OpenMenu, Task> test) => WpfTest.RunAsync(async () =>
    {
        SubmenuHover.WatchMenus();
        using var menu = new OpenMenu();
        await menu.OpenSubmenuAsync();

        await test(menu);
    });

    /// <summary>
    /// A context menu on the screen, with one entry that has a submenu and one that has none.
    /// </summary>
    private sealed class OpenMenu : IDisposable
    {
        private readonly FakePointer _pointer = new();
        private readonly Window _window;
        private readonly ContextMenu _menu;

        public OpenMenu()
        {
            Header = new MenuItem
            {
                Header = "Recent"
            };
            for (int entry = 0; entry < 6; entry++)
            {
                Header.Items.Add(new MenuItem
                {
                    Header = $"File {entry}"
                });
            }

            Other = new MenuItem
            {
                Header = "Close"
            };
            _window = new Window
            {
                Content = new Border(),
                Width = 300,
                Height = 200,
                ShowInTaskbar = false,
                ShowActivated = false
            };
            _window.Show();
            _menu = new ContextMenu
            {
                Resources = WpfTest.Theme(),
                Items = { Header, Other },
                PlacementTarget = (UIElement)_window.Content,
                Placement = PlacementMode.Center
            };
            _menu.SetValue(SubmenuHover.PointerProperty, _pointer);
        }

        public MenuItem Header { get; }

        public MenuItem Other { get; }

        public async Task OpenSubmenuAsync()
        {
            _menu.IsOpen = true;

            // A menu ignores the pointer until it is on the screen and the pointer has moved over it.
            for (int attempt = 0; attempt < 50 && !Header.IsSubmenuOpen; attempt++)
            {
                await Task.Delay(100);
                MovePointerTo(Header, 30 + (attempt % 2), 10);
            }

            Assert.True(Header.IsSubmenuOpen);
        }

        public void MovePointerTo(MenuItem entry, double x, double y) => _pointer.MoveTo(entry.PointToScreen(new Point(x, y)));

        public void Dispose()
        {
            _menu.IsOpen = false;
            _window.Close();
            _pointer.Dispose();
        }
    }
}
