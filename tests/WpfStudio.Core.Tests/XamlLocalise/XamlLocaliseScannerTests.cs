using WpfStudio.Core.Wpf.XamlLocalise;

namespace WpfStudio.Core.Tests.XamlLocalise;

/// <summary>Which XAML texts "Find XAML text to move to resources" lists, how it shows them, and where they are.</summary>
public sealed class XamlLocaliseScannerTests
{
    internal const string Head = "<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\" xmlns:local=\"clr-namespace:Shop\" xmlns:sys=\"clr-namespace:System;assembly=mscorlib\">";

    internal static string Markup(string body) => Head + "\n" + body + "\n</Window>";

    private static IReadOnlyList<XamlLocaliseFinding> Find(string body) => XamlLocaliseScanner.Scan("View.xaml", Markup(body)).Findings;

    private static XamlLocaliseFinding Single(string body) => Assert.Single(Find(body));

    // ------------------------------------------------------------------ Attributes
    [Fact]
    public void AnAttributeOfADisplayPropertyIsFoundAndItsNeighbourIsNot()
    {
        var finding = Single("<Button Margin=\"Save all\" Content=\"Save all\" />");
        Assert.Equal("Content", finding.Property);
        Assert.Equal("Save all", finding.Text);
        Assert.Equal(XamlLocaliseShape.Attribute, finding.Shape);
        Assert.Equal("Button", finding.Element);
        Assert.True(finding.IsSuggested);
        Assert.True(finding.CanMove);
        Assert.False(finding.ChangesShape);
    }

    [Theory]
    [InlineData("Text")]
    [InlineData("Content")]
    [InlineData("Header")]
    [InlineData("Title")]
    [InlineData("ToolTip")]
    [InlineData("Watermark")]
    [InlineData("Placeholder")]
    [InlineData("Label")]
    [InlineData("Description")]
    [InlineData("Caption")]
    [InlineData("Subtitle")]
    [InlineData("Message")]
    public void EveryDisplayPropertyIsFound(string property)
    {
        var finding = Single($"<local:Card {property}=\"Read me\" />");
        Assert.Equal(property, finding.Property);
        Assert.Equal("Read me", finding.Text);
    }

    [Theory]
    [InlineData("Tag")]
    [InlineData("Name")]
    [InlineData("Style")]
    [InlineData("TextAlignment")]
    [InlineData("HeaderTemplate")]
    public void PropertiesThatAreNotDisplayTextAreNotFound(string property) =>
        Assert.Empty(Find($"<local:Card {property}=\"Read me\" />"));

    [Theory]
    [InlineData("AutomationProperties.Name")]
    [InlineData("AutomationProperties.HelpText")]
    [InlineData("ToolTipService.ToolTip")]
    [InlineData("local:SearchPlaceholder.Value")]
    [InlineData("local:FieldWatermark.Text")]
    [InlineData("local:PageTitle.Value")]
    [InlineData("local:ColumnHeader.Value")]
    [InlineData("local:HelpToolTip.Value")]
    public void TextAttachedPropertiesAreFound(string property)
    {
        var finding = Single($"<Button {property}=\"Save the file\" />");
        Assert.Equal(property.Replace("local:", ""), finding.Property);
    }

    [Theory]
    [InlineData("AutomationProperties.AutomationId")]
    [InlineData("ToolTipService.Placement")]
    [InlineData("local:SearchHelper.Value")]
    [InlineData("Grid.Row")]
    public void OtherAttachedPropertiesAreNotFound(string property) => Assert.Empty(Find($"<Button {property}=\"Save the file\" />"));

    [Fact]
    public void AMarkupExtensionIsNotFoundButEscapedBracesAreLiteralText()
    {
        var findings = Find("<StackPanel><Button Content=\"{Binding Caption}\" /><Button Content=\"{}{Draft} copy\" /></StackPanel>");
        var finding = Assert.Single(findings);
        Assert.Equal("{Draft} copy", finding.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1234")]
    [InlineData("-- : --")]
    public void ValuesWithoutWordsAreNotFound(string value) => Assert.Empty(Find($"<Button Content=\"{value}\" />"));

    [Fact]
    public void DesignTimeAttributesAreNotFoundButTheRealValueIs()
    {
        var finding = Single("<TextBlock d:Text=\"Sample customer\" Text=\"Customer\" />");
        Assert.Equal("Customer", finding.Text);
    }

    [Fact]
    public void XamlLanguageAttributesAreNotFound() =>
        Assert.Empty(Find("<TextBlock x:Uid=\"Greeting label\" x:Name=\"Greeting\" x:FieldModifier=\"public\" />"));

    [Fact]
    public void ReferencesAreDecodedAndAttributeWhiteSpaceIsNormalised()
    {
        var findings = Find("<StackPanel><Button Content=\"Save &amp; close\" /><Button Content=\"&#x41;bout &lt;app&gt;\" /><Button Content=\"Two\tlines\nhere\" /></StackPanel>");
        Assert.Equal(["Save & close", "About <app>", "Two lines here"], findings.Select(finding => finding.Text));
    }

    [Fact]
    public void SingleQuotedValuesAreFound() => Assert.Equal("Say \"hi\"", Single("<Button Content='Say \"hi\"' />").Text);

    // ------------------------------------------------------------------ Not ticked by default
    [Fact]
    public void InputGestureTextIsListedButNotTicked()
    {
        var findings = Find("<Menu><MenuItem Header=\"Save all\" InputGestureText=\"Ctrl+Shift+S\" /></Menu>");
        Assert.Equal(2, findings.Count);
        Assert.True(findings[0].IsSuggested);
        Assert.False(findings[1].IsSuggested);
        Assert.True(findings[1].CanMove);
        Assert.Contains("Shortcut", findings[1].Note);
    }

    [Theory]
    [InlineData("Views/Main.xaml")]
    [InlineData("C:\\Temp")]
    [InlineData("https://example.com")]
    [InlineData("Save_File")]
    [InlineData("#Header")]
    [InlineData("12px")]
    [InlineData("N2.Format")]
    public void IdentifiersPathsAndNumbersAreListedButNotTicked(string value)
    {
        var finding = Single($"<Button Content=\"{value}\" />");
        Assert.False(finding.IsSuggested);
        Assert.True(finding.CanMove);
        Assert.NotNull(finding.Note);
    }

    [Theory]
    [InlineData("Save file.xaml")]
    [InlineData("Page 2 of 3")]
    [InlineData("Ready")]
    public void SentencesWithDotsOrDigitsAreTickedWhenTheyHaveSpaces(string value) => Assert.True(Single($"<Button Content=\"{value}\" />").IsSuggested);

    [Fact]
    public void ASingleCharacterIsListedButNotTicked()
    {
        var finding = Single("<Button Content=\"X\" />");
        Assert.Equal("A single character.", finding.Note);
        Assert.False(finding.IsSuggested);
    }

    // ------------------------------------------------------------------ Element text
    [Fact]
    public void ElementTextIsFoundWithTheContentProperty()
    {
        var finding = Single("<TextBlock Margin=\"2\">Save</TextBlock>");
        Assert.Equal(XamlLocaliseShape.ElementText, finding.Shape);
        Assert.Equal("Text", finding.Property);
        Assert.Equal("Text", finding.AttributeName);
        Assert.Equal("Save", finding.Text);
        Assert.True(finding.ChangesShape);
        Assert.True(finding.IsSuggested);
    }

    [Theory]
    [InlineData("TextBlock", "Text", "", "")]
    [InlineData("Run", "Text", "<TextBlock>", "</TextBlock>")]
    [InlineData("AccessText", "Text", "", "")]
    [InlineData("Label", "Content", "", "")]
    [InlineData("Button", "Content", "", "")]
    [InlineData("CheckBox", "Content", "", "")]
    [InlineData("RadioButton", "Content", "", "")]
    [InlineData("ToggleButton", "Content", "", "")]
    [InlineData("RepeatButton", "Content", "", "")]
    [InlineData("MenuItem", "Header", "<Menu>", "</Menu>")]
    [InlineData("ToolTip", "Content", "<Button><Button.ToolTip>", "</Button.ToolTip></Button>")]
    public void EachKnownElementPutsItsTextInItsContentProperty(string element, string property, string before, string after)
    {
        var finding = Single($"{before}<{element}>Open the file</{element}>{after}");
        Assert.Equal(property, finding.Property);
        Assert.Equal(element, finding.Element);
        Assert.True(finding.CanMove);
    }

    [Theory]
    [InlineData("<ComboBoxItem>Red apples</ComboBoxItem>", "ComboBoxItem")]
    [InlineData("<sys:String x:Key=\"Greeting\">Hello there</sys:String>", "sys:String")]
    [InlineData("<TextBlock><Hyperlink>Read more</Hyperlink></TextBlock>", "Hyperlink")]
    public void TextOfAnElementWhoseContentPropertyIsUnknownIsListedButCannotMove(string body, string element)
    {
        var finding = Single(body);
        Assert.False(finding.CanMove);
        Assert.False(finding.IsSuggested);
        Assert.Equal("text", finding.Property);
        Assert.Contains(element, finding.Blocked);
    }

    [Theory]
    [InlineData("GroupBox")]
    [InlineData("Expander")]
    [InlineData("TabItem")]
    public void TheContentOfHeaderedElementsIsLeftAloneButTheirHeaderElementMoves(string element)
    {
        var findings = Find($"<{element}><{element}.Header>Options for you</{element}.Header></{element}><{element}>Some content</{element}>");
        Assert.Equal(2, findings.Count);
        Assert.True(findings[0].CanMove);
        Assert.Equal("Header", findings[0].AttributeName);
        Assert.Equal(XamlLocaliseShape.PropertyElement, findings[0].Shape);
        Assert.False(findings[1].CanMove);
        Assert.Contains(".Header", findings[1].Blocked);
    }

    [Fact]
    public void TextMixedWithChildElementsIsListedButCannotMove()
    {
        var findings = Find("<TextBlock>Hello <Bold>dear</Bold> reader</TextBlock>");
        Assert.Equal(["Hello", "dear", "reader"], findings.Select(finding => finding.Text));
        Assert.All(findings, finding => Assert.False(finding.CanMove));
        Assert.Equal(XamlLocaliseShape.MixedText, findings[0].Shape);
        Assert.Contains("Bold", findings[0].Blocked);
    }

    [Fact]
    public void ElementTextWhiteSpaceIsCollapsedAsXamlCollapsesIt() =>
        Assert.Equal("Save all files", Single("<TextBlock>\n      Save\n      all \t files\n   </TextBlock>").Text);

    [Fact]
    public void PreservedWhiteSpaceIsKept() =>
        Assert.Equal("  Save\n  all ", Single("<TextBlock xml:space=\"preserve\">  Save\n  all </TextBlock>").Text);

    [Fact]
    public void PreservedWhiteSpaceIsInheritedFromAnAncestor() =>
        Assert.Equal(" Save  all", Single("<StackPanel xml:space=\"preserve\"><TextBlock> Save  all</TextBlock></StackPanel>").Text);

    [Fact]
    public void AnAncestorCanTurnPreservationOffAgain() =>
        Assert.Equal("Save all", Single("<StackPanel xml:space=\"preserve\"><TextBlock xml:space=\"default\"> Save  all</TextBlock></StackPanel>").Text);

    [Fact]
    public void CDataTextIsReadAsWritten() => Assert.Equal("a < b & c", Single("<TextBlock><![CDATA[a < b & c]]></TextBlock>").Text);

    [Fact]
    public void ReferencesInElementTextAreDecoded() => Assert.Equal("Save & close <now>", Single("<Button>Save &amp; close &lt;now&gt;</Button>").Text);

    [Fact]
    public void WhiteSpaceOnlyContentIsNotFound() => Assert.Empty(Find("<TextBlock>\n   \t\n</TextBlock>"));

    [Fact]
    public void AnElementThatAlsoSetsTheContentPropertyCannotMove() =>
        Assert.False(Single("<TextBlock Text=\"\">Hello there</TextBlock>").CanMove);

    [Fact]
    public void ACommentInsideElementTextMeansItIsMovedByHand()
    {
        var finding = Single("<Button>Save <!-- for now --> all</Button>");
        Assert.False(finding.CanMove);
        Assert.Contains("comment", finding.Blocked);
    }

    // ------------------------------------------------------------------ Setters and property elements
    [Fact]
    public void ASetterOfADisplayPropertyIsFound()
    {
        var finding = Single("<Window.Resources><Style TargetType=\"Button\"><Setter Property=\"Content\" Value=\"Save all\" /><Setter Property=\"Margin\" Value=\"Save all\" /></Style></Window.Resources>");
        Assert.Equal(XamlLocaliseShape.SetterValue, finding.Shape);
        Assert.Equal("Content", finding.Property);
        Assert.Equal("Setter", finding.Element);
    }

    [Theory]
    [InlineData("Button.Content", "Button.Content")]
    [InlineData("(AutomationProperties.Name)", "AutomationProperties.Name")]
    [InlineData("AutomationProperties.HelpText", "AutomationProperties.HelpText")]
    public void SetterPropertiesCanBeQualified(string property, string shown) =>
        Assert.Equal(shown, Single($"<Window.Resources><Style><Setter Property=\"{property}\" Value=\"Read me\" /></Style></Window.Resources>").Property);

    [Fact]
    public void ASetterValueThatIsABindingIsNotFound() =>
        Assert.Empty(Find("<Window.Resources><Style><Setter Property=\"Content\" Value=\"{Binding Name}\" /></Style></Window.Resources>"));

    [Fact]
    public void ASetterValuePropertyElementIsFound()
    {
        var finding = Single("<Window.Resources><Style><Setter Property=\"ToolTip\">\n  <Setter.Value>Save the file</Setter.Value>\n</Setter></Style></Window.Resources>");
        Assert.Equal(XamlLocaliseShape.PropertyElement, finding.Shape);
        Assert.Equal("ToolTip", finding.Property);
        Assert.Equal("Value", finding.AttributeName);
    }

    [Fact]
    public void ADisplayPropertyElementIsFoundAndAnotherPropertyElementIsNot()
    {
        var finding = Single("<StackPanel><Button><Button.Content>Save all</Button.Content></Button><Button><Button.Tag>Save all</Button.Tag></Button></StackPanel>");
        Assert.Equal("Content", finding.Property);
        Assert.Equal("Content", finding.AttributeName);
        Assert.Equal("Button", finding.Element);
        Assert.True(finding.ChangesShape);
    }

    [Fact]
    public void AnAttachedPropertyElementKeepsItsOwner()
    {
        var finding = Single("<Button><ToolTipService.ToolTip>Save the file</ToolTipService.ToolTip></Button>");
        Assert.Equal("ToolTipService.ToolTip", finding.AttributeName);
        Assert.Equal("ToolTipService.ToolTip", finding.Property);
    }

    [Fact]
    public void APropertyElementThatDeclaresItsOwnNamespaceIsMovedByHand()
    {
        var finding = Single("<Button><app:SearchPlaceholder.Value xmlns:app=\"clr-namespace:App\">Search here</app:SearchPlaceholder.Value></Button>");
        Assert.False(finding.CanMove);
        Assert.Contains("declares a namespace", finding.Blocked);
    }

    [Fact]
    public void APropertyElementWhosePrefixTheParentAlsoHasStillMoves() =>
        Assert.True(Single("<Button><local:SearchPlaceholder.Value>Search here</local:SearchPlaceholder.Value></Button>").CanMove);

    [Fact]
    public void APropertyElementWithAnElementInsideIsNotText() =>
        Assert.Empty(Find("<Button><Button.Content><Image /></Button.Content></Button>"));

    // ------------------------------------------------------------------ Never scanned
    [Fact]
    public void DesignTimeAndXamlLanguageElementsAreSkipped() =>
        Assert.Empty(Find("<x:Code><![CDATA[ void Hello() { } ]]></x:Code><d:DesignProperties.Sample><TextBlock Text=\"Sample text\" /></d:DesignProperties.Sample>"));

    [Fact]
    public void XamlThatDoesNotParseIsSkippedWithTheParsersMessage()
    {
        var scan = XamlLocaliseScanner.Scan("Broken.xaml", Head + "<Button Content=\"Save\"></Window>");
        Assert.Empty(scan.Findings);
        Assert.False(string.IsNullOrEmpty(scan.Skipped));
    }

    [Fact]
    public void TheNamespaceDeclarationsOfTheRootAreNotFound() => Assert.Empty(XamlLocaliseScanner.Scan("View.xaml", Markup("")).Findings);

    [Theory]
    [InlineData("obj/Debug/View.g.xaml", true)]
    [InlineData("bin/Release/net10.0/Theme.xaml", true)]
    [InlineData("Views/OBJ/View.xaml", true)]
    [InlineData("Views/Main.xaml", false)]
    [InlineData("Objects/Main.xaml", false)]
    public void BuildOutputIsRecognised(string relative, bool output)
    {
        var project = Path.Combine(Path.GetTempPath(), "Shop");
        Assert.Equal(output, XamlLocaliseScanner.IsBuildOutput(project, Path.Combine(project, relative.Replace('/', Path.DirectorySeparatorChar))));
    }

    // ------------------------------------------------------------------ Names and positions
    [Fact]
    public void TheElementsNameIsKept()
    {
        var findings = Find("<StackPanel><Button x:Name=\"SaveButton\" Content=\"Save it\" /><Button Name=\"OpenButton\">Open it</Button></StackPanel>");
        Assert.Equal(["SaveButton", "OpenButton"], findings.Select(finding => finding.ElementName));
    }

    [Fact]
    public void ThePositionIsTheValueOnItsLineAndColumn()
    {
        var text = Markup("<StackPanel>\n  <Button Content=\"Save it\" />\n  <TextBlock>\n    Open it\n  </TextBlock>\n</StackPanel>");
        var findings = XamlLocaliseScanner.Scan("View.xaml", text).Findings;
        Assert.Equal((3, 20), (findings[0].Line, findings[0].Column));
        Assert.Equal((5, 5), (findings[1].Line, findings[1].Column));
        Assert.Equal("Save it", text.Substring(findings[0].Offset, 7));
        Assert.Equal("Open it", text.Substring(findings[1].Offset, 7));
    }

    [Fact]
    public void PositionsCountCarriageReturnLineFeedAsOneLineBreak()
    {
        var text = Markup("<StackPanel>\r\n  <Button Content=\"Save it\" />\r\n  <TextBlock>Line\r\n  two</TextBlock>\r\n</StackPanel>").Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
        var findings = XamlLocaliseScanner.Scan("View.xaml", text).Findings;
        Assert.Equal((3, 20), (findings[0].Line, findings[0].Column));
        Assert.Equal((4, 14), (findings[1].Line, findings[1].Column));
        Assert.Equal("Line two", findings[1].Text);
    }

    [Fact]
    public void PositionsAreExactAfterMultiByteCharacters()
    {
        var text = Markup("<StackPanel Tag=\"Café 😀 ünïcode\">\n  <Button Tag=\"日本語😀\" Content=\"Grüße 😀 an alle\" />\n</StackPanel>");
        var finding = Assert.Single(XamlLocaliseScanner.Scan("View.xaml", text).Findings);
        Assert.Equal("Grüße 😀 an alle", text.Substring(finding.Offset, finding.Text.Length));
        Assert.Equal(3, finding.Line);
        // Columns count UTF-16 code units, as the editor does: the emoji before the value counts twice.
        Assert.Equal(32, finding.Column);
    }

    [Fact]
    public void TheRootsOwnTitleIsFound()
    {
        var text = Head.Replace("<Window ", "<Window Title=\"Main window\" ") + "\n</Window>";
        var finding = Assert.Single(XamlLocaliseScanner.Scan("View.xaml", text).Findings);
        Assert.Equal("Main window", finding.Text);
        Assert.Equal(1, finding.Line);
    }

    [Fact]
    public void CollapsingWhiteSpaceJoinsRunsAndTrimsTheEnds() =>
        Assert.Equal("a b c", XamlLocaliseScanner.CollapseWhiteSpace(" \t a \r\n b\n\n c  "));
}
