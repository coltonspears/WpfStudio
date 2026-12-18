using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

/// <summary>The caret's element path the navigation bar shows above a XAML editor, while the markup is whole and while it is not.</summary>
public sealed class XamlElementPathTests
{
    private const string Window = """
        <Window x:Class="Shop.MainWindow"
                xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                xmlns:local="clr-namespace:Shop">
          <Window.Resources>
            <SolidColorBrush x:Key="Accent" Color="Red" />
          </Window.Resources>
          <!-- <Button x:Name="Commented" /> -->
          <Grid x:Name="Root">
            <Grid.RowDefinitions><RowDefinition /></Grid.RowDefinitions>
            <StackPanel>
              <Button x:Name="SaveButton" Content="Save" />
              <local:Badge Name="Count"><![CDATA[ <Ignored> ]]></local:Badge>
              <TextBlock Text="Total" />
            </StackPanel>
          </Grid>
        </Window>
        """;

    private static (string Text, int Caret) Marked(string text, string before)
    {
        text = text.ReplaceLineEndings("\n");
        return (text, text.IndexOf(before, StringComparison.Ordinal) + before.Length);
    }

    private static string[] Displays(XamlElementPath path) => path.Segments.Select(segment => segment.Element.Display).ToArray();

    [Fact]
    public void ElementsWithoutANameAreToldApartByTheirHeaderContentTextOrKey()
    {
        const string text = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <TabControl>
                <TabItem Header="Build" Content="ignored, the header comes first">
                  <DataGrid x:Name="Items" Header="ignored, the name comes first" />
                  <TextBlock Text="A very long sentence that would crowd out the rest of the path" />
                </TabItem>
              </TabControl>
            </Window>
            """;
        var path = new XamlElementPathTracker().At(text, text.IndexOf("<DataGrid", StringComparison.Ordinal) + 3);
        Assert.Equal(["Window", "TabControl", "TabItem[Header=Build]", "DataGrid#Items"], Displays(path));
        Assert.Equal(["DataGrid#Items", "TextBlock[Text=A very long sentence that would…]"], path.Segments[^2].Children.Select(child => child.Display));
    }

    [Fact]
    public void ThePathNamesEachElementWithItsName()
    {
        var (text, caret) = Marked(Window, "<Button x:Name=\"Sa");
        var path = new XamlElementPathTracker().At(text, caret);
        Assert.False(path.IsStale);
        Assert.Equal(["Window", "Grid#Root", "StackPanel", "Button#SaveButton"], Displays(path));
        var button = path.Segments[^1].Element;
        Assert.Equal("<Button x:Name=\"SaveButton\" Content=\"Save\" />", text[button.Start..button.StartTagEnd]);
    }

    [Fact]
    public void EachSegmentListsTheElementsDirectlyInsideIt()
    {
        var (text, caret) = Marked(Window, "<StackPanel>");
        var path = new XamlElementPathTracker().At(text, caret);
        Assert.Equal(["Window", "Grid#Root", "StackPanel"], Displays(path));
        Assert.Equal(["Button#SaveButton", "local:Badge#Count", "TextBlock[Text=Total]"], path.Segments[^1].Children.Select(child => child.Display));
        Assert.Equal(["Grid.RowDefinitions", "StackPanel"], path.Segments[1].Children.Select(child => child.Display));
        Assert.Equal(["Window.Resources", "Grid#Root"], path.Segments[0].Children.Select(child => child.Display));
    }

    [Fact]
    public void PropertyElementsKeysAndPrefixesAreShownAsWritten()
    {
        var (text, caret) = Marked(Window, "<RowDefinition ");
        Assert.Equal(["Window", "Grid#Root", "Grid.RowDefinitions", "RowDefinition"], Displays(new XamlElementPathTracker().At(text, caret)));
        (text, caret) = Marked(Window, "<SolidColorBrush ");
        Assert.Equal(["Window", "Window.Resources", "SolidColorBrush[x:Key=Accent]"], Displays(new XamlElementPathTracker().At(text, caret)));
    }

    [Fact]
    public void CommentsAndCDataAreNotElements()
    {
        var (text, caret) = Marked(Window, "<!-- <Button x:Na");
        Assert.Equal(["Window"], Displays(new XamlElementPathTracker().At(text, caret)));
        (text, caret) = Marked(Window, "<![CDATA[ <Ign");
        var path = new XamlElementPathTracker().At(text, caret);
        Assert.Equal("local:Badge#Count", path.Segments[^1].Element.Display);
        Assert.Empty(path.Segments[^1].Children);
    }

    [Fact]
    public void BetweenElementsTheCaretIsInTheirParent()
    {
        var (text, caret) = Marked(Window, "Content=\"Save\" />");
        Assert.Equal(["Window", "Grid#Root", "StackPanel"], Displays(new XamlElementPathTracker().At(text, caret)));
        Assert.Empty(new XamlElementPathTracker().At("", 0).Segments);
    }

    [Fact]
    public void WhileATagIsUnclosedThePathComesFromTheLastWellFormedText()
    {
        var tracker = new XamlElementPathTracker();
        var (text, _) = Marked(Window, "");
        tracker.At(text, 0);
        // Typing a new element inside the StackPanel: its tag is not closed yet.
        var insertAt = text.IndexOf("<TextBlock", StringComparison.Ordinal);
        var typing = text.Insert(insertAt, "<Border x:Name=\"Fr");
        var path = tracker.At(typing, insertAt + "<Border x:Name=\"Fr".Length);
        Assert.True(path.IsStale);
        Assert.Equal(["Window", "Grid#Root", "StackPanel"], Displays(path));
        // Offsets after the edit are carried over into the current text.
        var textBlock = path.Segments[^1].Children[^1];
        Assert.Equal("<TextBlock Text=\"Total\" />", typing[textBlock.Start..textBlock.StartTagEnd]);
        var button = path.Segments[^1].Children[0];
        Assert.StartsWith("<Button x:Name=\"SaveButton\"", typing[button.Start..]);
        // Once the tag is closed, the path is read from the text again.
        var closed = typing.Insert(insertAt + "<Border x:Name=\"Fr".Length, "ame\" />");
        path = tracker.At(closed, insertAt + 3);
        Assert.False(path.IsStale);
        Assert.Equal("Border#Frame", path.Segments[^1].Element.Display);
    }

    [Fact]
    public void WithoutAnyWellFormedTextTheTolerantReadingIsShownAsStale()
    {
        const string text = "<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">\n  <Grid>\n    <Button Content=\"Go\">\n";
        var path = new XamlElementPathTracker().At(text, text.Length);
        Assert.True(path.IsStale);
        Assert.Equal(["Window", "Grid", "Button[Content=Go]"], Displays(path));
    }

    [Fact]
    public void AClosingTagForAnOuterElementLeavesTheMarkupNotWellFormed()
    {
        const string broken = "<Grid><StackPanel><Button /></Grid>";
        var path = new XamlElementPathTracker().At(broken, broken.IndexOf("<Button", StringComparison.Ordinal) + 2);
        Assert.True(path.IsStale);
        Assert.Equal(["Grid", "StackPanel", "Button"], Displays(path));
    }
}
