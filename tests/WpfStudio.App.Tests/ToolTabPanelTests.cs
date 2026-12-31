using System.Windows;
using System.Windows.Controls;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Tests;

public sealed class ToolTabPanelTests
{
    [Fact]
    public Task TabsAtTheEndDropTheirNamesFirstAndTheSelectedOneNever() => WpfTest.RunAsync(() =>
    {
        var panel = new ToolTabPanel();
        var tabs = Enumerable.Range(0, 4).Select(_ => new Tab()).ToArray();
        foreach (var tab in tabs) panel.Children.Add(tab);
        tabs[3].IsSelected = true;

        Assert.Equal([false, false, false, false], Compact(panel, tabs, 400));
        Assert.Equal([false, false, true, false], Compact(panel, tabs, 330));
        Assert.Equal([false, true, true, false], Compact(panel, tabs, 260));
        Assert.Equal([true, true, true, false], Compact(panel, tabs, 50));

        // Another one is selected, and there is room again.
        tabs[3].IsSelected = false;
        tabs[0].IsSelected = true;
        Assert.Equal([false, true, true, true], Compact(panel, tabs, 190));
        Assert.Equal([false, false, false, false], Compact(panel, tabs, 400));
    });

    private static bool[] Compact(ToolTabPanel panel, Tab[] tabs, double width)
    {
        panel.InvalidateMeasure();
        panel.Measure(new Size(width, 30));
        return [.. tabs.Select(Ui.GetCompact)];
    }

    /// <summary>A tab as wide as its icon, 30, and its name, 70.</summary>
    private sealed class Tab : TabItem
    {
        protected override Size MeasureOverride(Size constraint) => new(Ui.GetCompact(this) ? 30 : 100, 20);
    }
}
