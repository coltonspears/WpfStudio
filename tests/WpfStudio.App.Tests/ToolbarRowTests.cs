using System.Windows;
using System.Windows.Controls;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Tests;

public sealed class ToolbarRowTests
{
    [Fact]
    public Task ShowsEverythingWhileItFits() => WpfTest.RunAsync(() =>
    {
        var (row, caption, first, second) = Row();
        Arrange(row, 400);
        Assert.False(Ui.GetCompact(first));
        Assert.False(Ui.GetCompact(second));
        Assert.Equal(0, Left(caption, row));
        Assert.Equal(400, Left(second, row) + second.ActualWidth, 1);
    });

    [Fact]
    public Task StepsAsideInOrderAndComesBack() => WpfTest.RunAsync(() =>
    {
        var (row, caption, first, second) = Row();
        Arrange(row, 230);
        Assert.True(Left(caption, row) < 0);
        Assert.False(Ui.GetCompact(first));

        Arrange(row, 150);
        Assert.True(Ui.GetCompact(first));
        Assert.False(Ui.GetCompact(second));

        Arrange(row, 60);
        Assert.True(Ui.GetCompact(second));

        Arrange(row, 400);
        Assert.False(Ui.GetCompact(first));
        Assert.False(Ui.GetCompact(second));
        Assert.Equal(0, Left(caption, row));
    });

    [Fact]
    public Task ACaptionThatFillsIsShownWholeOrNotAtAll() => WpfTest.RunAsync(() =>
    {
        var row = new ToolbarRow();
        var caption = new TextBlock { Text = "47 projects", TextTrimming = TextTrimming.CharacterEllipsis };
        ToolbarRow.SetFills(caption, true);
        ToolbarRow.SetHides(caption, true);
        var end = new Border { Width = 40 };
        row.Children.Add(caption);
        row.Children.Add(end);

        Arrange(row, 300);
        Assert.Equal(0, Left(caption, row));
        Assert.Equal(260, Left(end, row));

        Arrange(row, 70);
        Assert.True(Left(caption, row) < 0);
        Assert.Equal(30, Left(end, row));
    });

    [Fact]
    public Task FillsBetweenItsLimits() => WpfTest.RunAsync(() =>
    {
        var row = new ToolbarRow();
        var box = new Border { MinWidth = 50, MaxWidth = 120 };
        ToolbarRow.SetFills(box, true);
        var space = new FrameworkElement();
        ToolbarRow.SetFills(space, true);
        var end = new Border { Width = 40 };
        row.Children.Add(box);
        row.Children.Add(space);
        row.Children.Add(end);

        Arrange(row, 300);
        Assert.Equal(120, box.ActualWidth);
        Assert.Equal(260, Left(end, row));

        Arrange(row, 130);
        Assert.Equal(90, box.ActualWidth);

        Arrange(row, 60);
        Assert.Equal(50, box.ActualWidth);
    });

    // A caption of 60, two parts of 100 that shrink to 20 when compact, and a space between them.
    private static (ToolbarRow Row, FrameworkElement Caption, FrameworkElement First, FrameworkElement Second) Row()
    {
        var row = new ToolbarRow();
        var caption = new Border { Width = 60 };
        ToolbarRow.SetGivesWay(caption, 1);
        ToolbarRow.SetHides(caption, true);
        var first = new Shrinking();
        ToolbarRow.SetGivesWay(first, 2);
        var space = new FrameworkElement();
        ToolbarRow.SetFills(space, true);
        var second = new Shrinking();
        ToolbarRow.SetGivesWay(second, 3);
        foreach (var child in new[] { caption, first, space, second }) row.Children.Add(child);
        return (row, caption, first, second);
    }

    private static void Arrange(ToolbarRow row, double width)
    {
        row.Measure(new Size(width, 30));
        row.Arrange(new Rect(0, 0, width, 30));
        row.UpdateLayout();
    }

    private static double Left(FrameworkElement child, ToolbarRow row) => child.TranslatePoint(new Point(0, 0), row).X;

    private sealed class Shrinking : FrameworkElement
    {
        protected override Size MeasureOverride(Size availableSize) => new(Ui.GetCompact(this) ? 20 : 100, 10);
    }
}
