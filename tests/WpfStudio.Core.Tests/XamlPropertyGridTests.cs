using System.Globalization;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf.XamlPropertyGrid;

namespace WpfStudio.Core.Tests;

/// <summary>The property editor's pure parts: finding the element, its rows and editors, checking values and planning the attribute edits.</summary>
public sealed class XamlPropertyGridTests
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private static string Window(string body) => $"<Window {Ns}>{body}</Window>";

    private static XamlPropertyGridElement At(string text, string marker, int delta = 1)
    {
        var read = XamlPropertyGridReader.ReadAt(text, text.IndexOf(marker, StringComparison.Ordinal) + delta);
        Assert.Null(read.Error);
        return read.Element!;
    }

    private static string Apply(string text, XamlPropertyGridEditPlan plan)
    {
        Assert.Null(plan.Error);
        Assert.NotNull(plan.Edit);
        return WorkspaceEditTransaction.ApplyTextEdits(text, [plan.Edit]);
    }

    [Fact]
    public void FindsTheInnermostElementAtTheCaretAndItsNameParentAndSiblings()
    {
        var text = Window("<Grid><Grid.RowDefinitions><RowDefinition/><RowDefinition/><RowDefinition/></Grid.RowDefinitions>"
            + "<TextBlock Text=\"a\"/><Button x:Name=\"Ok\" Grid.Row=\"1\">Go</Button><Border/></Grid>");
        var button = At(text, "<Button");
        Assert.Equal("Button", button.Name);
        Assert.Equal("Ok", button.XName);
        Assert.Equal("Button · Ok", button.Title);
        Assert.True(button.IsPresentation);
        Assert.True(button.HasContent);
        Assert.Equal("Grid", button.Parent!.Name);
        Assert.Equal(3, button.Parent.RowCount);
        Assert.Equal(1, button.Parent.ColumnCount);
        Assert.Equal(text.IndexOf("<TextBlock", StringComparison.Ordinal), button.PreviousStart);
        Assert.Equal(text.IndexOf("<Border", StringComparison.Ordinal), button.NextStart);
        Assert.Equal(text[button.Start..button.StartTagEnd], button.StartTag);

        // In the content is still the button; just after an end tag is that element unless the next starts there; a property element stands for its owner.
        Assert.Equal("Button", At(text, ">Go<").Name);
        Assert.Equal("Border", At(text, "</Button>", "</Button>".Length).Name);
        Assert.Equal("Border", At(text, "<Border/>", "<Border/>".Length).Name);
        Assert.Equal("Grid", At(text, "<Grid.RowDefinitions>").Name);
        Assert.Equal("RowDefinition", At(text, "<RowDefinition/>").Name);
        Assert.Null(At(text, "<Window").Parent);
    }

    [Fact]
    public void SaysWhyWhenNoElementCanBeRead()
    {
        var outside = XamlPropertyGridReader.ReadAt("<?xml version=\"1.0\"?>\n" + Window(""), 3);
        Assert.Null(outside.Element);
        Assert.Contains("caret", outside.Error);

        var broken = XamlPropertyGridReader.ReadAt(Window("<Button>"), 20);
        Assert.Null(broken.Element);
        Assert.Contains("not well formed", broken.Error);
    }

    [Fact]
    public void GridBoundsComeFromTheDefinitionsOrTheirShorthandAndAreAtLeastOne()
    {
        var shorthand = Window("<Grid RowDefinitions=\"Auto,*,40\" ColumnDefinitions=\"*,*\"><Button/></Grid>");
        var parent = At(shorthand, "<Button").Parent!;
        Assert.Equal((3, 2), (parent.RowCount, parent.ColumnCount));
        var empty = At(Window("<Grid><Button/></Grid>"), "<Button").Parent!;
        Assert.Equal((1, 1), (empty.RowCount, empty.ColumnCount));

        var rows = XamlPropertyGridCatalog.AttachedFor(parent).ToDictionary(item => item.Property.Name, item => item.Editor);
        Assert.Equal((0, 2), (rows["Grid.Row"].Minimum, rows["Grid.Row"].Maximum));
        Assert.Equal((1, 2), (rows["Grid.ColumnSpan"].Minimum, rows["Grid.ColumnSpan"].Maximum));
        var dock = XamlPropertyGridCatalog.AttachedFor(At(Window("<DockPanel><Button/></DockPanel>"), "<Button").Parent).Single();
        Assert.Equal(["Left", "Top", "Right", "Bottom"], dock.Editor.Choices);
        Assert.Equal(4, XamlPropertyGridCatalog.AttachedFor(At(Window("<Canvas><Button/></Canvas>"), "<Button").Parent).Count);
        Assert.Empty(XamlPropertyGridCatalog.AttachedFor(At(Window("<StackPanel><Button/></StackPanel>"), "<Button").Parent));

        // A definition inside Grid.RowDefinitions belongs to the Grid but is not one of its children.
        var definitions = Window("<Grid><Grid.RowDefinitions><RowDefinition/></Grid.RowDefinitions></Grid>");
        var definition = At(definitions, "<RowDefinition");
        Assert.True(definition.IsInPropertyElement);
        Assert.DoesNotContain(XamlPropertyGridCatalog.Rows(definition, []), row => row.Name.StartsWith("Grid.", StringComparison.Ordinal));
        Assert.Contains(XamlPropertyGridCatalog.Rows(At(Window("<Grid><Button/></Grid>"), "<Button"), []), row => row.Name == "Grid.Row");
    }

    [Theory]
    [InlineData("System.Boolean", "IsEnabled", XamlPropertyGridEditorKind.Boolean)]
    [InlineData("System.Nullable`1[[System.Boolean, System.Private.CoreLib]]", "IsChecked", XamlPropertyGridEditorKind.Boolean)]
    [InlineData("System.Double", "Opacity", XamlPropertyGridEditorKind.Number)]
    [InlineData("System.Int32", "TabIndex", XamlPropertyGridEditorKind.Integer)]
    [InlineData("System.Windows.Thickness", "Margin", XamlPropertyGridEditorKind.Thickness)]
    [InlineData("System.Windows.CornerRadius", "CornerRadius", XamlPropertyGridEditorKind.CornerRadius)]
    [InlineData("System.Windows.Media.Brush", "Background", XamlPropertyGridEditorKind.Brush)]
    [InlineData("System.Windows.Media.Color", "Color", XamlPropertyGridEditorKind.Color)]
    [InlineData("System.Windows.Media.FontFamily", "FontFamily", XamlPropertyGridEditorKind.FontFamily)]
    [InlineData("System.Windows.FontWeight", "FontWeight", XamlPropertyGridEditorKind.Choice)]
    [InlineData("System.String", "Text", XamlPropertyGridEditorKind.Text)]
    [InlineData("System.Object", "Content", XamlPropertyGridEditorKind.Text)]
    [InlineData(null, "Mystery", XamlPropertyGridEditorKind.Text)]
    public void EachTypeGetsTheEditorThatFitsIt(string? type, string name, XamlPropertyGridEditorKind kind)
        => Assert.Equal(kind, XamlPropertyGridCatalog.EditorFor(new(name, type)).Kind);

    [Fact]
    public void EnumsAreDropdownsAndOnlyWidthAndHeightOfferAuto()
    {
        var alignment = XamlPropertyGridCatalog.EditorFor(new("HorizontalAlignment", "System.Windows.HorizontalAlignment", ["Left", "Center", "Right", "Stretch"]));
        Assert.Equal(XamlPropertyGridEditorKind.Choice, alignment.Kind);
        Assert.Equal(["Left", "Center", "Right", "Stretch"], alignment.Choices);
        Assert.Contains("SemiBold", XamlPropertyGridCatalog.EditorFor(new("FontWeight", "System.Windows.FontWeight")).Choices);
        Assert.True(XamlPropertyGridCatalog.EditorFor(new("Width", "System.Double")).AllowsAuto);
        Assert.False(XamlPropertyGridCatalog.EditorFor(new("MinWidth", "System.Double")).AllowsAuto);
        Assert.False(XamlPropertyGridCatalog.EditorFor(new("Opacity", "System.Double")).AllowsAuto);
    }

    [Fact]
    public void RowsListSetPropertiesFirstThenTheFixedGroupsAndMarkElementSyntaxAndMarkup()
    {
        var text = Window("<StackPanel><Button x:Name=\"Ok\" Width=\"80\" Content=\"{Binding Title}\" d:Foo=\"1\" xmlns:d=\"urn:d\">"
            + "<Button.Background><SolidColorBrush Color=\"Red\"/></Button.Background></Button></StackPanel>");
        var button = At(text, "<Button");
        IReadOnlyList<XamlPropertyGridPropertyType> types =
        [
            new("Width", "System.Double"), new("Content", "System.Object"), new("Background", "System.Windows.Media.Brush"),
            new("FontSize", "System.Double"), new("IsEnabled", "System.Boolean"), new("Name", "System.String"), new("Uid", "System.String"),
            new("HorizontalAlignment", "System.Windows.HorizontalAlignment", ["Left", "Right"]),
        ];
        var rows = XamlPropertyGridCatalog.Rows(button, types);

        Assert.Equal(["Background", "Content", "d:Foo", "Width"], rows.TakeWhile(row => row.IsSet).Select(row => row.Name));
        Assert.Equal(["HorizontalAlignment", "FontSize", "IsEnabled", "Uid"], rows.Where(row => !row.IsSet).Select(row => row.Name));
        Assert.Equal(["Layout", "Text", "Common", "Other"], rows.Where(row => !row.IsSet).Select(row => row.Group).Distinct());
        Assert.DoesNotContain(rows, row => row.Name is "Name" or "x:Name");

        var background = rows.Single(row => row.Name == "Background");
        Assert.Null(background.Value);
        Assert.Equal(text.IndexOf("<Button.Background>", StringComparison.Ordinal), background.ElementStart);
        Assert.True(rows.Single(row => row.Name == "Content").IsMarkup);
        Assert.Equal("80", rows.Single(row => row.Name == "Width").Value);
        Assert.Equal(XamlPropertyGridEditorKind.Text, rows.Single(row => row.Name == "d:Foo").Editor.Kind);
    }

    [Fact]
    public void ContentSetByChildrenIsShownAsSetInTheElement()
    {
        var text = Window("<Button>Go</Button>");
        var rows = XamlPropertyGridCatalog.Rows(At(text, "<Button"), [new("Content", "System.Object")]);
        Assert.Equal(text.IndexOf("<Button", StringComparison.Ordinal), rows.Single().ElementStart);
    }

    [Theory]
    [InlineData("Layout", "Margin", "System.Windows.Thickness")]
    [InlineData("Layout", "Grid.Row", "System.Int32")]
    [InlineData("Appearance", "Background", "System.Windows.Media.Brush")]
    [InlineData("Appearance", "SelectionTextBrush", "System.Windows.Media.Brush")]
    [InlineData("Text", "FontSize", "System.Double")]
    [InlineData("Text", "TextWrapping", "System.Windows.TextWrapping")]
    [InlineData("Common", "IsEnabled", "System.Boolean")]
    [InlineData("Other", "AllowDrop", "System.Boolean")]
    public void GroupsFollowTheNameThenTheType(string group, string name, string type) => Assert.Equal(group, XamlPropertyGridCatalog.GroupOf(name, type));

    [Fact]
    public void NumbersAreInvariantFiniteAndAutoOnlyWhereAllowed()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.True(XamlPropertyGridValues.TryNumber(" 12.50 ", false, out var value, out _));
            Assert.Equal("12.5", value);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
        Assert.False(XamlPropertyGridValues.TryNumber("NaN", true, out _, out var nan));
        Assert.NotNull(nan);
        Assert.False(XamlPropertyGridValues.TryNumber("Infinity", false, out _, out _));
        Assert.False(XamlPropertyGridValues.TryNumber("12px", false, out _, out _));
        Assert.False(XamlPropertyGridValues.TryNumber("Auto", false, out _, out _));
        Assert.True(XamlPropertyGridValues.TryNumber("auto", true, out var auto, out _));
        Assert.Equal("Auto", auto);

        Assert.True(XamlPropertyGridValues.TryInteger("2", 0, 2, out var row, out _));
        Assert.Equal("2", row);
        Assert.False(XamlPropertyGridValues.TryInteger("3", 0, 2, out _, out var bounds));
        Assert.Equal("Use a whole number from 0 to 2.", bounds);
        Assert.False(XamlPropertyGridValues.TryInteger("1.5", 0, 2, out _, out _));
    }

    [Theory]
    [InlineData("4", 4, 4, 4, 4, "4")]
    [InlineData("4,2", 4, 2, 4, 2, "4,2")]
    [InlineData("1 2 3 4", 1, 2, 3, 4, "1,2,3,4")]
    [InlineData("3,3,3,3", 3, 3, 3, 3, "3")]
    [InlineData("1,2,1,2", 1, 2, 1, 2, "1,2")]
    public void ThicknessReadsOneTwoOrFourNumbersAndWritesTheShortestForm(string text, double left, double top, double right, double bottom, string shortest)
    {
        Assert.Equal([left, top, right, bottom], XamlPropertyGridValues.ParseThickness(text)!);
        Assert.Equal(shortest, XamlPropertyGridValues.FormatThickness(left, top, right, bottom));
    }

    [Fact]
    public void ThicknessAndCornerRadiusRefuseOtherShapes()
    {
        Assert.Null(XamlPropertyGridValues.ParseThickness("1,2,3"));
        Assert.Null(XamlPropertyGridValues.ParseThickness("{StaticResource Pad}"));
        Assert.Null(XamlPropertyGridValues.ParseThickness("a"));
        Assert.Null(XamlPropertyGridValues.ParseCornerRadius("1,2"));
        Assert.Equal([2, 2, 2, 2], XamlPropertyGridValues.ParseCornerRadius("2")!);
        Assert.Equal("4", XamlPropertyGridValues.FormatCornerRadius(4, 4, 4, 4));
        Assert.Equal("4,0,4,0", XamlPropertyGridValues.FormatCornerRadius(4, 0, 4, 0));
    }

    [Fact]
    public void ColoursAreHexOrNamedAndHexGivesTheSwatch()
    {
        Assert.True(XamlPropertyGridValues.TryColor("#ff8800", out var hex, out _));
        Assert.Equal("#FF8800", hex);
        Assert.True(XamlPropertyGridValues.TryColor("cornflowerblue", out var named, out _));
        Assert.Equal("CornflowerBlue", named);
        Assert.False(XamlPropertyGridValues.TryColor("#12345", out _, out var error));
        Assert.NotNull(error);
        Assert.False(XamlPropertyGridValues.TryColor("Reddish", out _, out _));
        Assert.Equal(0xFFFF8800u, XamlPropertyGridValues.HexArgb("#FF8800"));
        Assert.Equal(0x80FF0000u, XamlPropertyGridValues.HexArgb("#80FF0000"));
        Assert.Equal(0xFFFF0000u, XamlPropertyGridValues.HexArgb("#F00"));
        Assert.Null(XamlPropertyGridValues.HexArgb("Red"));
    }

    [Fact]
    public void ResourceReferencesAreRecognisedAndWritten()
    {
        Assert.Equal(new XamlPropertyGridResourceReference("Accent", false), XamlPropertyGridValues.ResourceReference("{StaticResource Accent}"));
        Assert.Equal(new XamlPropertyGridResourceReference("Accent", true), XamlPropertyGridValues.ResourceReference(" {DynamicResource ResourceKey=Accent} "));
        Assert.Null(XamlPropertyGridValues.ResourceReference("{Binding Accent}"));
        Assert.Null(XamlPropertyGridValues.ResourceReference("Red"));
        Assert.Equal("{DynamicResource Accent}", new XamlPropertyGridResourceReference("Accent", true).Markup);
        Assert.True(XamlPropertyGridValues.IsMarkup("{x:Static SystemColors.ControlBrush}"));
        Assert.False(XamlPropertyGridValues.IsMarkup("{}{literal}"));
    }

    [Fact]
    public void ReplacingAnAttributeChangesOnlyItsValue()
    {
        var text = Window("<Button Width='80' Content=\"Go\"/>");
        var button = At(text, "<Button");
        var plan = XamlPropertyGridEdits.Plan(text, button, "Width", "120");
        Assert.Equal(Window("<Button Width='120' Content=\"Go\"/>"), Apply(text, plan));
        Assert.Equal("120", plan.Element!.Attribute("Width")!.Value);

        // The same value writes nothing.
        var same = XamlPropertyGridEdits.Plan(text, button, "Width", "80");
        Assert.Null(same.Edit);
        Assert.Null(same.Error);
    }

    [Fact]
    public void ANewAttributeOnOneLineStaysOnThatLine()
    {
        var text = Window("<Button Content=\"Go\" />");
        var plan = XamlPropertyGridEdits.Plan(text, At(text, "<Button"), "IsDefault", "True");
        Assert.Equal(Window("<Button Content=\"Go\" IsDefault=\"True\" />"), Apply(text, plan));

        var bare = Window("<Border/>");
        Assert.Equal(Window("<Border Padding=\"4\"/>"), Apply(bare, XamlPropertyGridEdits.Plan(bare, At(bare, "<Border"), "Padding", "4")));
        var single = Window("<Border Tag='a'/>");
        Assert.Equal(Window("<Border Tag='a' Padding='4'/>"), Apply(single, XamlPropertyGridEdits.Plan(single, At(single, "<Border"), "Padding", "4")));
    }

    [Fact]
    public void ANewAttributeOnAnAttributePerLineElementGetsItsOwnLineWithTheSameIndentation()
    {
        var text = Window("\r\n  <Button Content=\"Go\"\r\n          Width=\"80\"\r\n          Height=\"20\">x</Button>\r\n");
        var plan = XamlPropertyGridEdits.Plan(text, At(text, "<Button"), "Margin", "4");
        Assert.Equal(Window("\r\n  <Button Content=\"Go\"\r\n          Width=\"80\"\r\n          Height=\"20\"\r\n          Margin=\"4\">x</Button>\r\n"), Apply(text, plan));
    }

    [Fact]
    public void ResetRemovesTheAttributeAndItsLeadingSpaceOrLine()
    {
        var text = Window("<Button Content=\"Go\"\n        Width=\"80\"\n        Height=\"20\"/>");
        var plan = XamlPropertyGridEdits.Plan(text, At(text, "<Button"), "Width", null);
        Assert.Equal(Window("<Button Content=\"Go\"\n        Height=\"20\"/>"), Apply(text, plan));
        Assert.Null(plan.Element!.Attribute("Width"));

        var unset = XamlPropertyGridEdits.Plan(text, At(text, "<Button"), "Margin", null);
        Assert.Null(unset.Edit);
        Assert.Null(unset.Error);
    }

    [Fact]
    public void ValuesAreEscapedForTheQuoteAndMarkupIsWrittenAsIs()
    {
        var text = Window("<TextBlock Text=\"a\"/>");
        var block = At(text, "<TextBlock");
        Assert.Equal(Window("<TextBlock Text=\"&quot;Tom &amp; Jerry&quot; &lt;3\"/>"), Apply(text, XamlPropertyGridEdits.Plan(text, block, "Text", "\"Tom & Jerry\" <3")));
        Assert.Equal(Window("<TextBlock Text=\"{Binding Name}\"/>"), Apply(text, XamlPropertyGridEdits.Plan(text, block, "Text", "{Binding Name}")));
    }

    [Fact]
    public void AStaleElementIsReadAgainAndTheEditRefused()
    {
        var text = Window("<StackPanel><Button Width=\"80\"/></StackPanel>");
        var button = At(text, "<Button");

        // Text typed before the element moves it: it is found again by its place in the tree, and nothing is written.
        var moved = text.Replace("<StackPanel>", "<StackPanel Margin=\"2\">", StringComparison.Ordinal);
        var plan = XamlPropertyGridEdits.Plan(moved, button, "Width", "100");
        Assert.True(plan.IsStale);
        Assert.Null(plan.Edit);
        Assert.Equal(XamlPropertyGridEdits.StaleMessage, plan.Error);
        Assert.Equal(moved.IndexOf("<Button", StringComparison.Ordinal), plan.Element!.Start);

        // The element itself changed: refused too, then the re-read element takes the edit.
        var changed = text.Replace("Width=\"80\"", "Width=\"90\"", StringComparison.Ordinal);
        var again = XamlPropertyGridEdits.Plan(changed, button, "Width", "100");
        Assert.True(again.IsStale);
        Assert.Equal("90", again.Element!.Attribute("Width")!.Value);
        Assert.Contains("Width=\"100\"", Apply(changed, XamlPropertyGridEdits.Plan(changed, again.Element, "Width", "100")));

        // Gone: no element in its place.
        var gone = XamlPropertyGridEdits.Plan(Window("<StackPanel/>"), button, "Width", "100");
        Assert.Null(gone.Element);
        Assert.Equal(XamlPropertyGridEdits.GoneMessage, gone.Error);

        // Broken text: nothing is written.
        var broken = XamlPropertyGridEdits.Plan(text.Replace("</StackPanel>", "", StringComparison.Ordinal), button, "Width", "100");
        Assert.True(broken.IsStale);
        Assert.Contains("not well formed", broken.Error);
    }

    [Fact]
    public void APropertySetInAnElementIsNotWrittenAsAnAttribute()
    {
        var text = Window("<Button><Button.Background><SolidColorBrush Color=\"Red\"/></Button.Background></Button>");
        var plan = XamlPropertyGridEdits.Plan(text, At(text, "<Button>"), "Background", "Blue");
        Assert.Null(plan.Edit);
        Assert.Contains("set in an element", plan.Error);
    }

    [Fact]
    public void AnElementIsRelocatedOnlyWhenItKeepsItsName()
    {
        var text = Window("<StackPanel><Button/><Border/></StackPanel>");
        var border = At(text, "<Border");
        var renamed = text.Replace("<Border/>", "<Grid/>", StringComparison.Ordinal);
        Assert.Null(XamlPropertyGridReader.Relocate(renamed, border));
        var shifted = text.Replace("<Button/>", "<Button Width=\"1\"/>", StringComparison.Ordinal);
        Assert.Equal(shifted.IndexOf("<Border", StringComparison.Ordinal), XamlPropertyGridReader.Relocate(shifted, border)!.Start);
    }

    [Fact]
    public void TheMemberQueryKeepsOnlyTheNameAndNamespacesOfTheStartTag()
    {
        var text = Window("<local:Card xmlns:local=\"clr-namespace:Demo\" Title=\"a\" Width=\"3\"><TextBlock/></local:Card>");
        var card = At(text, "<local:Card");
        var query = XamlPropertyGridReader.MemberQuery(text, card)!.Value;
        Assert.Equal(Window("<local:Card   xmlns:local=\"clr-namespace:Demo\"><TextBlock/></local:Card>"), query.Text);
        Assert.Equal(text.IndexOf("<local:Card", StringComparison.Ordinal) + "<local:Card ".Length, query.Position);
        Assert.Null(XamlPropertyGridReader.MemberQuery(text.Replace("Width=\"3\"", "", StringComparison.Ordinal), card));
    }

    [Fact]
    public void AttachedPropertiesUseThePrefixThePresentationNamespaceHasAtTheElement()
    {
        const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var text = $"<p:Window xmlns:p=\"{Presentation}\"><p:Grid ShowGridLines=\"True\"><p:Grid.RowDefinitions><p:RowDefinition/><p:RowDefinition/></p:Grid.RowDefinitions>"
            + "<p:Button p:Grid.Row=\"1\" Width=\"4\"/></p:Grid></p:Window>";
        var button = At(text, "<p:Button");
        Assert.Equal("p", button.PresentationPrefix);
        Assert.Equal(2, button.Parent!.RowCount);

        // The existing p:Grid.Row fills the typed row; there is no unprefixed twin and no separate text row.
        var rows = XamlPropertyGridCatalog.Rows(button, [new("Width", "System.Double")]);
        var row = rows.Single(candidate => candidate.Name == "p:Grid.Row");
        Assert.Equal("1", row.Value);
        Assert.Equal(XamlPropertyGridEditorKind.Integer, row.Editor.Kind);
        Assert.Equal(1, row.Editor.Maximum);
        Assert.Equal("Layout", row.Group);
        Assert.DoesNotContain(rows, candidate => candidate.Name == "Grid.Row");
        Assert.Contains(rows, candidate => candidate.Name == "p:Grid.Column" && candidate.Editor.Kind == XamlPropertyGridEditorKind.Integer);

        // Changing it replaces the existing attribute; a new one is written with the prefix; a plain property stays unprefixed.
        Assert.Contains("<p:Button p:Grid.Row=\"0\" Width=\"4\"/>", Apply(text, XamlPropertyGridEdits.Plan(text, button, row.Name, "0")));
        Assert.Contains("<p:Button p:Grid.Row=\"1\" Width=\"4\" p:Grid.Column=\"0\"/>", Apply(text, XamlPropertyGridEdits.Plan(text, button, "p:Grid.Column", "0")));
        Assert.Contains("Width=\"8\"", Apply(text, XamlPropertyGridEdits.Plan(text, button, "Width", "8")));

        // With the presentation namespace as the default one, the names stay bare.
        Assert.Equal("", At(Window("<Grid><Button/></Grid>"), "<Button").PresentationPrefix);
        Assert.Contains(XamlPropertyGridCatalog.Rows(At(Window("<Grid><Button/></Grid>"), "<Button"), []), candidate => candidate.Name == "Grid.Row");
    }
}
