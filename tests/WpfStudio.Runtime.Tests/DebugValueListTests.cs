using WpfStudio.Runtime.Debugging;

namespace WpfStudio.Runtime.Tests;

public sealed class DebugValueListTests
{
    [Fact]
    public void TheColumnsStandInLineWhateverTheIndentation()
    {
        // A row three levels in starts 42 further to the right and is as much narrower.
        var outer = ValueRowPanel.Columns(600, 0, 0.3, 0.25);
        var inner = ValueRowPanel.Columns(558, 3, 0.3, 0.25);

        Assert.Equal((180, 270, 150), outer);
        Assert.Equal(outer.Name, 42 + inner.Name);
        Assert.Equal(outer.Value, inner.Value);
        Assert.Equal(outer.Type, inner.Type);
    }

    [Theory]
    [InlineData(300, 12)]
    [InlineData(80, 2)]
    [InlineData(20, 0)]
    [InlineData(0, 4)]
    public void NoColumnGoesBeyondTheRow(double width, int depth)
    {
        var (name, value, type) = ValueRowPanel.Columns(width, depth, 0.7, 0.8);

        Assert.True(name >= 0 && value >= 0 && type >= 0);
        Assert.Equal(width, name + value + type, 6);
    }

    [Theory]
    [InlineData("System.Collections.Generic.Dictionary<System.String, Shop.Orders.Order[]>", "Dictionary<String, Order[]>")]
    [InlineData("int?", "int?")]
    [InlineData("Shop.Order.Line", "Line")]
    [InlineData(null, "")]
    public void ATypeIsShownWithoutItsNamespaces(string? type, string shown) => Assert.Equal(shown, new DebugVariableViewModel("order", "", type, 0).ShortType);
}
