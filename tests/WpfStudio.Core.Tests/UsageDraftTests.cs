using WpfStudio.Contracts;
using WpfStudio.Core.Wpf.Usage;

namespace WpfStudio.Core.Tests;

public sealed class UsageDraftTests
{
    private static readonly PreviewBounds Nowhere = new(0, 0, 10, 10);

    [Fact]
    public void ADraftUsesEveryControlOnceAndPressesTheButtonLast()
    {
        var steps = UsageDraft.Steps("Order form", new(1, true, Targets: [
            new("Save", "Button", [PreviewDemoAction.Click], Nowhere, "Save"),
            new("CustomerBox", "TextBox", [PreviewDemoAction.Type], Nowhere),
            new("Size", "ComboBox", [PreviewDemoAction.Select, PreviewDemoAction.Expand], Nowhere, State: "selected: Small", Options: ["Small", "Large"]),
            new("Amount", "Slider", [PreviewDemoAction.Set], Nowhere, State: "2 of 0 to 10"),
            new("More options", "Expander", [PreviewDemoAction.Expand, PreviewDemoAction.Collapse], Nowhere, "More options", "collapsed"),
            new("Off", "Button", [PreviewDemoAction.Click], Nowhere, "Archive", "disabled"),
            new("Heading", "TextBlock", [PreviewDemoAction.Point], Nowhere, "New order")]));

        Assert.Equal([
            new("Order form."),
            new("Type into the customer box.", PreviewDemoAction.Type, "CustomerBox", Value: "Sample text"),
            new("Choose Large in the size.", PreviewDemoAction.Select, "Size", Value: "Large"),
            new("Move the amount to change its value.", PreviewDemoAction.Set, "Amount", "Value", "6"),
            new("Open More options to see more.", PreviewDemoAction.Expand, "More options"),
            new PreviewDemoStep("Press Save.", PreviewDemoAction.Click, "Save")], steps);
    }

    [Theory]
    [InlineData("OrderForm", "Order form")]
    [InlineData("MainWindow", "Main window")]
    [InlineData("SKUPicker", "SKU picker")]
    [InlineData("rating", "Rating")]
    public void ANameIsReadAsWords(string name, string title) => Assert.Equal(title, UsageDraft.Title(name));

    [Fact]
    public void ASampleIsShownOnAPageWithTheControlsNamespace()
    {
        string page = UsageMarkup.Page(UsageMarkup.For("RatingControl"), "Shop.Controls");
        Assert.Contains("xmlns:c=\"clr-namespace:Shop.Controls\"", page, StringComparison.Ordinal);
        Assert.Contains("<c:RatingControl />", page, StringComparison.Ordinal);
        Assert.Equal("The sample markup is not well-formed: The 'c:RatingControl' start tag on line 4 position 2 does not match the end tag of 'Grid'. (line 3)",
            Assert.Throws<InvalidOperationException>(() => UsageMarkup.Page("<Border/>\n<c:RatingControl>", "Shop")).Message);
        Assert.Throws<InvalidOperationException>(() => UsageMarkup.Page(" ", "Shop"));
        Assert.Equal(("Shop.Controls", "RatingControl"), UsageMarkup.Split("Shop.Controls.RatingControl"));
        Assert.Equal(("", "RatingControl"), UsageMarkup.Split("RatingControl"));
    }
}
