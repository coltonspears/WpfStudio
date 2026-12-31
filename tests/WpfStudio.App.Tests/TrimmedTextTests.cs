using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using WpfStudio.App.Behaviors;

namespace WpfStudio.App.Tests;

public sealed class TrimmedTextTests
{
    private const string Long = "A text that is far too long for the room it is given here";

    [Fact]
    public Task TrimmedTextShowsAllOfItselfAndTextThatFitsNothing() => WpfTest.RunAsync(() =>
    {
        TrimmedText.ShowEverywhere();
        var text = new TextBlock { Text = Long, TextTrimming = TextTrimming.CharacterEllipsis };
        Arrange(text, 60);
        PointAt(text);
        Assert.Equal(Long, text.ToolTip);

        // The same row can show another item later, and the same text can get more room.
        text.Text = "Short";
        Arrange(text, 60);
        PointAt(text);
        Assert.Null(text.ToolTip);

        text.Text = Long;
        Arrange(text, 2000);
        PointAt(text);
        Assert.Null(text.ToolTip);
    });

    [Fact]
    public Task ATooltipThatIsThereAlreadyStays() => WpfTest.RunAsync(() =>
    {
        TrimmedText.ShowEverywhere();
        var own = new TextBlock { Text = Long, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = "Its own" };
        Arrange(own, 60);
        PointAt(own);
        Assert.Equal("Its own", own.ToolTip);

        var bound = new TextBlock { Text = Long, TextTrimming = TextTrimming.CharacterEllipsis };
        bound.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Missing"));
        Arrange(bound, 60);
        PointAt(bound);
        Assert.NotNull(BindingOperations.GetBinding(bound, FrameworkElement.ToolTipProperty));

        var inside = new TextBlock { Text = Long, TextTrimming = TextTrimming.CharacterEllipsis };
        Arrange(new Border { Child = inside, ToolTip = "Of what it is in" }, 60);
        PointAt(inside);
        Assert.Null(inside.ToolTip);
    });

    private static void Arrange(FrameworkElement element, double width)
    {
        element.Measure(new Size(width, 30));
        element.Arrange(new Rect(0, 0, width, 30));
        element.UpdateLayout();
    }

    private static void PointAt(UIElement element) =>
        element.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
}
