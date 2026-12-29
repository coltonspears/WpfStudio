using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AvalonDock.Controls;

namespace WpfStudio.App.Controls;

/// <summary>
/// The tabs of a tool pane. When they do not all fit, those at the end drop their name and keep their icon, with the name in a
/// tooltip, rather than every tab being cut off. The selected tab always shows its name.
/// </summary>
public sealed class ToolTabPanel : AnchorablePaneTabPanel
{
    public ToolTabPanel() => AddHandler(Selector.SelectedEvent, new RoutedEventHandler((_, _) => InvalidateMeasure()));

    protected override Size MeasureOverride(Size availableSize)
    {
        var tabs = InternalChildren.OfType<TabItem>().Where(tab => tab.Visibility != Visibility.Collapsed).ToArray();
        var unbounded = new Size(double.PositiveInfinity, availableSize.Height);
        double taken = 0;
        foreach (var tab in tabs)
        {
            Ui.SetCompact(tab, false);
            tab.Measure(unbounded);
            taken += tab.DesiredSize.Width;
        }
        foreach (var tab in tabs.Reverse().Where(tab => !tab.IsSelected))
        {
            if (taken <= availableSize.Width) break;
            taken -= tab.DesiredSize.Width;
            Ui.SetCompact(tab, true);
            tab.Measure(unbounded);
            taken += tab.DesiredSize.Width;
        }
        return base.MeasureOverride(availableSize);
    }
}
