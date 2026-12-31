using System.Windows;
using System.Windows.Controls;
using WpfStudio.App.Behaviors;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Tests;

public sealed class OverlayCoverTests
{
    [Fact]
    public Task AnOpenOverlayCoversTheTerminals() => WpfTest.RunAsync(() =>
    {
        var terminal = new TerminalSurface();
        var work = new Border
        {
            Child = terminal
        };
        var settings = Overlay();
        var palette = Overlay();
        OverlayCover.SetIsWatched(work, true);
        var window = Show(work, settings, palette);
        try
        {
            Assert.False(TerminalSurface.GetIsCovered(terminal));

            settings.Visibility = Visibility.Visible;
            Assert.True(TerminalSurface.GetIsCovered(terminal));

            // One overlay can open another and close itself.
            palette.Visibility = Visibility.Visible;
            settings.Visibility = Visibility.Collapsed;
            Assert.True(TerminalSurface.GetIsCovered(terminal));

            palette.Visibility = Visibility.Collapsed;
            Assert.False(TerminalSurface.GetIsCovered(terminal));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task ANeighbourThatLiesBesideTheTerminalsDoesNotCoverThem() => WpfTest.RunAsync(() =>
    {
        var terminal = new TerminalSurface();
        var work = new Border
        {
            Child = terminal
        };
        OverlayCover.SetIsWatched(work, true);
        var window = Show(work, new Border());
        try
        {
            Assert.False(TerminalSurface.GetIsCovered(terminal));
        }
        finally
        {
            window.Close();
        }
    });

    private static Border Overlay()
    {
        var overlay = new Border
        {
            Visibility = Visibility.Collapsed
        };
        Panel.SetZIndex(overlay, 20);

        return overlay;
    }

    private static Window Show(params UIElement[] elements)
    {
        var root = new Grid();
        foreach (var element in elements)
        {
            root.Children.Add(element);
        }

        var window = new Window
        {
            Content = root,
            Width = 300,
            Height = 200,
            ShowInTaskbar = false,
            ShowActivated = false
        };
        window.Show();
        WpfTest.Settle();

        return window;
    }
}
