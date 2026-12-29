using System.Windows;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Tests;

public sealed class SharedRowTests
{
    [Theory]
    [InlineData(500, 300, 200)] // Both fit: the second is whole although it is wider than what is reserved for it.
    [InlineData(600, 400, 200)] // What is left over stays between them.
    [InlineData(450, 300, 150)] // The second gives way first,
    [InlineData(350, 250, 100)] // down to what is reserved for it, and then the first does.
    [InlineData(80, 0, 80)]
    public Task TheSecondPartGivesWayFirst(double width, double first, double second) => WpfTest.RunAsync(() =>
    {
        var row = new SharedRow { Reserved = 100 };
        row.Children.Add(new Part(300));
        row.Children.Add(new Part(200));
        row.Measure(new Size(width, 20));
        row.Arrange(new Rect(0, 0, width, 20));
        Assert.Equal((first, second), (row.Children[0].RenderSize.Width, row.Children[1].RenderSize.Width));
        Assert.Equal(width - second, row.Children[1].TranslatePoint(default, row).X);
    });

    /// <summary>A text that is cut off when it gets less than it wants.</summary>
    private sealed class Part(double wanted) : FrameworkElement
    {
        protected override Size MeasureOverride(Size availableSize) => new(Math.Min(wanted, availableSize.Width), 20);
    }
}
