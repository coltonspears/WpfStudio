using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AvalonDock;
using AvalonDock.Layout;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;

namespace WpfStudio.App.Tests;

public sealed class LonePaneTabTests
{
    [Fact]
    public Task APaneThatIsAloneInItsGroupHasNoTab() => WpfTest.RunAsync(() =>
    {
        var output = new LayoutAnchorable
        {
            Title = "Output"
        };
        var problems = new LayoutAnchorable
        {
            Title = "Problems"
        };
        var group = new LayoutAnchorablePane(output);
        var manager = new DockingManager
        {
            Theme = new StudioDockTheme(Palette.Dark),
            Layout = new LayoutRoot
            {
                RootPanel = new LayoutPanel(group)
            }
        };
        manager.SetResourceReference(DockingManager.AnchorablePaneControlStyleProperty, "StudioAnchorablePaneStyle");
        var window = new Window
        {
            Content = manager,
            Width = 400,
            Height = 300,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false
        };
        window.Show();
        try
        {
            WpfTest.Settle();
            Assert.Equal([Visibility.Collapsed], TabsShown(manager));

            group.Children.Add(problems);
            WpfTest.Settle();
            Assert.Equal([Visibility.Visible, Visibility.Visible], TabsShown(manager));

            group.Children.Remove(output);
            WpfTest.Settle();
            Assert.Equal([Visibility.Collapsed], TabsShown(manager));
        }
        finally
        {
            window.Close();
        }
    });

    private static Visibility[] TabsShown(DependencyObject parent) => [.. Descendants(parent).OfType<TabItem>().Select(tab => tab.Visibility)];

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var inner in Descendants(child))
            {
                yield return inner;
            }
        }
    }
}
