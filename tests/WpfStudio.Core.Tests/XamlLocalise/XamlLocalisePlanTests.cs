using System.Xml.Linq;
using WpfStudio.Core.Resx;
using WpfStudio.Core.Wpf.XamlLocalise;

namespace WpfStudio.Core.Tests.XamlLocalise;

/// <summary>The exact text each move writes: XAML rewritten to read the generated class, and the .resx with its new entries.</summary>
public sealed class XamlLocalisePlanTests
{
    // Forwarded rather than imported with "using static": a name imported that way loses to a namespace of the same name
    // (WpfStudio.Core.Xaml is one), so a new namespace elsewhere could break these tests.
    private const string Head = XamlLocaliseScannerTests.Head;
    private static string Markup(string body) => XamlLocaliseScannerTests.Markup(body);

    private static readonly ResourceClassReference Target = new("Shop.Localization", "Strings", "Shop", IsPublic: true);
    private const string Declaration = " xmlns:p=\"clr-namespace:Shop.Localization\"";
    private static readonly string HeadWithPrefix = Head[..^1] + Declaration + ">";

    private static string Expected(string body) => HeadWithPrefix + "\n" + body + "\n</Window>";

    /// <summary>Moves every text that can move, with the suggested names, and returns the rewritten file.</summary>
    private static string MoveAll(string text, ResourceClassReference? target = null, bool share = true, string assembly = "Shop")
    {
        var findings = XamlLocaliseScanner.Scan("View.xaml", text).Findings;
        var keys = XamlLocaliseKeys.Suggest(findings, [], share);
        var moves = findings.Select((finding, i) => (finding, key: keys[i])).Where(pair => pair.key is not null)
            .Select(pair => new XamlLocaliseMove(pair.finding, pair.key!.Key)).ToArray();
        return XamlLocalisePlan.Rewrite(text, moves, target ?? Target, assembly);
    }

    private static string Move(string body) => MoveAll(Markup(body));

    // ------------------------------------------------------------------ Attributes and setters
    [Fact]
    public void AnAttributeValueBecomesAStaticReferenceAndTheRootGetsThePrefix() =>
        Assert.Equal(Expected("<Button Margin=\"2\" Content=\"{x:Static p:Strings.SaveAll}\" />"), Move("<Button Margin=\"2\" Content=\"Save all\" />"));

    [Fact]
    public void AnEscapedValueIsReplacedWhole() =>
        Assert.Equal(Expected("<Button Content=\"{x:Static p:Strings.DraftCopy}\" />"), Move("<Button Content=\"{}{Draft} copy\" />"));

    [Fact]
    public void AnAttachedPropertyValueIsReplacedInPlace() =>
        Assert.Equal(Expected("<Button AutomationProperties.Name=\"{x:Static p:Strings.SaveTheFile}\" />"), Move("<Button AutomationProperties.Name=\"Save the file\" />"));

    [Fact]
    public void ASingleQuotedValueKeepsItsQuotes() =>
        Assert.Equal(Expected("<Button Content='{x:Static p:Strings.SaveAll}' />"), Move("<Button Content='Save all' />"));

    [Fact]
    public void ASetterValueIsReplacedInPlace() =>
        Assert.Equal(Expected("<Window.Resources><Style><Setter Property=\"Content\" Value=\"{x:Static p:Strings.SaveAll}\" /></Style></Window.Resources>"),
            Move("<Window.Resources><Style><Setter Property=\"Content\" Value=\"Save all\" /></Style></Window.Resources>"));

    [Fact]
    public void AnExistingPrefixForTheNamespaceIsReused()
    {
        var head = Head[..^1] + " xmlns:loc=\"clr-namespace:Shop.Localization\">";
        var text = head + "\n<Button Content=\"Save all\" />\n</Window>";
        Assert.Equal(head + "\n<Button Content=\"{x:Static loc:Strings.SaveAll}\" />\n</Window>", MoveAll(text));
    }

    [Fact]
    public void AClassInAnotherAssemblyIsDeclaredWithItsAssembly()
    {
        var target = Target with { AssemblyName = "Shop.Resources" };
        var text = Markup("<Button Content=\"Save all\" />");
        Assert.Equal(Head[..^1] + " xmlns:p=\"clr-namespace:Shop.Localization;assembly=Shop.Resources\">\n<Button Content=\"{x:Static p:Strings.SaveAll}\" />\n</Window>", MoveAll(text, target));
    }

    [Fact]
    public void ATakenPrefixIsNotReusedForAnotherNamespace()
    {
        var head = Head[..^1] + " xmlns:p=\"clr-namespace:Shop.Other\">";
        var text = head + "\n<Button Content=\"Save all\" />\n</Window>";
        Assert.Equal(head[..^1] + " xmlns:res=\"clr-namespace:Shop.Localization\">\n<Button Content=\"{x:Static res:Strings.SaveAll}\" />\n</Window>", MoveAll(text));
    }

    [Fact]
    public void ARootWithoutTheXamlNamespaceGetsItToo()
    {
        var text = "<UserControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">\n<Button Content=\"Save all\" />\n</UserControl>";
        Assert.Equal("<UserControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"" + Declaration
            + ">\n<Button Content=\"{x:Static p:Strings.SaveAll}\" />\n</UserControl>", MoveAll(text));
    }

    [Fact]
    public void ADeclarationOnItsOwnLineIsAddedOnItsOwnLine()
    {
        var text = "<Window\n    xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n    Title=\"Main window\">\n</Window>";
        Assert.Equal("<Window\n    xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n    Title=\"{x:Static p:Strings.MainWindow}\"\n    xmlns:p=\"clr-namespace:Shop.Localization\">\n</Window>",
            MoveAll(text));
    }

    [Fact]
    public void TheRootsTitleAndTextsInsideAreAllRewrittenAroundTheDeclaration()
    {
        var text = Head.Replace("<Window ", "<Window Title=\"Main window\" ") + "\n<Button Content=\"Save all\">\n</Button>\n<TextBlock>Ready to go</TextBlock>\n</Window>";
        var expected = HeadWithPrefix.Replace("<Window ", "<Window Title=\"{x:Static p:Strings.MainWindow}\" ")
            + "\n<Button Content=\"{x:Static p:Strings.SaveAll}\">\n</Button>\n<TextBlock Text=\"{x:Static p:Strings.ReadyToGo}\" />\n</Window>";
        Assert.Equal(expected, MoveAll(text));
    }

    [Fact]
    public void ASelfClosingRootGetsItsDeclarationBeforeTheSlash()
    {
        var text = "<Button xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" Content=\"Save all\"/>";
        Assert.Equal("<Button xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" Content=\"{x:Static p:Strings.SaveAll}\"" + Declaration + "/>", MoveAll(text));
    }

    // ------------------------------------------------------------------ Element text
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
    public void ElementTextBecomesTheContentPropertyAttribute(string element, string property, string before, string after) =>
        Assert.Equal(Expected($"{before}<{element} Margin=\"2\" {property}=\"{{x:Static p:Strings.OpenTheFile}}\" />{after}"),
            Move($"{before}<{element} Margin=\"2\">Open the file</{element}>{after}"));

    [Fact]
    public void AnElementWithoutAttributesGetsTheAttributeAfterItsName() =>
        Assert.Equal(Expected("<Button Content=\"{x:Static p:Strings.OK}\" />"), Move("<Button>OK</Button>"));

    [Fact]
    public void WhiteSpaceBeforeTheClosingMarkerIsKept() =>
        Assert.Equal(Expected("<Label Margin=\"2\" Content=\"{x:Static p:Strings.YourName}\" />"), Move("<Label Margin=\"2\" >Your name</Label>"));

    [Fact]
    public void AttributesOnTheirOwnLinesGetTheNewAttributeOnALineOfItsOwn() =>
        Assert.Equal(Expected("<TextBlock\n    Margin=\"2\"\n    FontSize=\"12\"\n    Text=\"{x:Static p:Strings.SaveAll}\" />"),
            Move("<TextBlock\n    Margin=\"2\"\n    FontSize=\"12\">\n      Save all\n    </TextBlock>"));

    [Fact]
    public void ElementTextAndAnAttributeOfTheSameElementMoveTogether() =>
        Assert.Equal(Expected("<Button ToolTip=\"{x:Static p:Strings.SaveTheFile}\" Content=\"{x:Static p:Strings.Save}\" />"),
            Move("<Button ToolTip=\"Save the file\">Save</Button>"));

    [Fact]
    public void OtherAttributesAreKeptExactly() =>
        Assert.Equal(Expected("<TextBlock  Margin = '2,0'   Foreground=\"{DynamicResource TextBrush}\" Text=\"{x:Static p:Strings.Ready}\" />"),
            Move("<TextBlock  Margin = '2,0'   Foreground=\"{DynamicResource TextBrush}\">Ready</TextBlock>"));

    [Fact]
    public void PreservedTextBecomesAnAttributeAndTheResxKeepsItsSpaces()
    {
        var body = "<TextBlock xml:space=\"preserve\">  Save\n  all </TextBlock>";
        Assert.Equal(Expected("<TextBlock xml:space=\"preserve\" Text=\"{x:Static p:Strings.SaveAll}\" />"), Move(body));
        var finding = XamlLocaliseScanner.Scan("View.xaml", Markup(body)).Findings[0];
        var resx = XamlLocalisePlan.AddEntries("<root>\n</root>\n", [("SaveAll", finding.Text)]);
        Assert.Equal("  Save\n  all ", ResxFile.Parse(resx).Find("SaveAll")!.Value);
    }

    [Fact]
    public void CDataTextIsReplacedWithItsSection() =>
        Assert.Equal(Expected("<TextBlock Text=\"{x:Static p:Strings.ABC}\" />"), Move("<TextBlock><![CDATA[a < b & c]]></TextBlock>"));

    // ------------------------------------------------------------------ Property elements
    [Fact]
    public void APropertyElementBecomesAnAttributeAndItsLineGoes() =>
        Assert.Equal(Expected("<Button Margin=\"2\" Content=\"{x:Static p:Strings.SaveAll}\">\n</Button>"),
            Move("<Button Margin=\"2\">\n  <Button.Content>Save all</Button.Content>\n</Button>"));

    [Fact]
    public void APropertyElementSharingItsLineLeavesTheRestOfTheLine() =>
        Assert.Equal(Expected("<Button Content=\"{x:Static p:Strings.SaveAll}\"><Image /></Button>"),
            Move("<Button><Button.Content>Save all</Button.Content><Image /></Button>"));

    [Fact]
    public void ASetterValueElementBecomesTheValueAttribute() =>
        Assert.Equal(Expected("<Window.Resources><Style>\n<Setter Property=\"ToolTip\" Value=\"{x:Static p:Strings.SaveTheFile}\">\n</Setter></Style></Window.Resources>"),
            Move("<Window.Resources><Style>\n<Setter Property=\"ToolTip\">\n  <Setter.Value>Save the file</Setter.Value>\n</Setter></Style></Window.Resources>"));

    [Fact]
    public void AHeaderElementBecomesTheHeaderAttributeAndTheContentStays() =>
        Assert.Equal(Expected("<GroupBox Header=\"{x:Static p:Strings.Options}\">\n  <CheckBox Content=\"{x:Static p:Strings.Enabled}\" />\n</GroupBox>"),
            Move("<GroupBox>\n  <GroupBox.Header>Options</GroupBox.Header>\n  <CheckBox Content=\"Enabled\" />\n</GroupBox>"));

    [Fact]
    public void AnAttachedPropertyElementKeepsItsOwnerName() =>
        Assert.Equal(Expected("<Button ToolTipService.ToolTip=\"{x:Static p:Strings.SaveTheFile}\">\n</Button>"),
            Move("<Button>\n  <ToolTipService.ToolTip>Save the file</ToolTipService.ToolTip>\n</Button>"));

    [Fact]
    public void APropertyElementWithItsOwnNamespaceIsLeftAsItIs()
    {
        // Moved to an attribute, "local" would mean another namespace on the parent (or none), so the text stays.
        var body = "<Button><local:SearchPlaceholder.Value xmlns:local=\"clr-namespace:App\">Search here</local:SearchPlaceholder.Value></Button>";
        var text = Markup(body);
        Assert.Same(text, MoveAll(text));
    }

    [Fact]
    public void AnAttachedPropertyElementWithAnInheritedPrefixMoves() =>
        Assert.Equal(Expected("<Button local:SearchPlaceholder.Value=\"{x:Static p:Strings.SearchHere}\"></Button>"),
            Move("<Button><local:SearchPlaceholder.Value>Search here</local:SearchPlaceholder.Value></Button>"));

    [Fact]
    public void TwoPropertyElementsOfOneElementKeepTheirOrder() =>
        Assert.Equal(Expected("<Expander Header=\"{x:Static p:Strings.Details}\" ToolTip=\"{x:Static p:Strings.ShowTheDetails}\">\n</Expander>"),
            Move("<Expander>\n  <Expander.Header>Details</Expander.Header>\n  <Expander.ToolTip>Show the details</Expander.ToolTip>\n</Expander>"));

    [Fact]
    public void APropertyElementOfARootElementIsMovedBesideTheDeclaration()
    {
        var text = Head + "\n  <Window.Title>Main window</Window.Title>\n</Window>";
        // The attribute goes after the root's last attribute, which the declaration now follows.
        Assert.Equal(Head[..^1] + Declaration + " Title=\"{x:Static p:Strings.MainWindow}\">\n</Window>", MoveAll(text));
    }

    // ------------------------------------------------------------------ The file as a whole
    [Fact]
    public void CarriageReturnLineFeedsAreKept()
    {
        var text = Markup("<StackPanel>\n  <TextBlock\n    Margin=\"2\">Save all</TextBlock>\n  <Button>\n    <Button.Content>Open it</Button.Content>\n  </Button>\n</StackPanel>").Replace("\n", "\r\n");
        var result = MoveAll(text);
        Assert.Equal(Expected("<StackPanel>\n  <TextBlock\n    Margin=\"2\"\n    Text=\"{x:Static p:Strings.SaveAll}\" />\n  <Button Content=\"{x:Static p:Strings.OpenIt}\">\n  </Button>\n</StackPanel>").Replace("\n", "\r\n"), result);
        Assert.DoesNotContain("\n", result.Replace("\r\n", ""));
    }

    [Fact]
    public void TextAfterMultiByteCharactersIsReplacedExactly()
    {
        var body = "<StackPanel Tag=\"Café 😀\">\n  <Button Tag=\"日本語😀\" Content=\"Grüße 😀 an alle\" />\n  <TextBlock>Ünïcode 😀 text</TextBlock>\n</StackPanel>";
        Assert.Equal(Expected("<StackPanel Tag=\"Café 😀\">\n  <Button Tag=\"日本語😀\" Content=\"{x:Static p:Strings.GrüßeAnAlle}\" />\n  <TextBlock Text=\"{x:Static p:Strings.ÜnïcodeText}\" />\n</StackPanel>"), Move(body));
    }

    [Fact]
    public void IdenticalTextsShareTheReference() =>
        Assert.Equal(Expected("<StackPanel><Button Content=\"{x:Static p:Strings.SaveAll}\" /><MenuItem Header=\"{x:Static p:Strings.SaveAll}\" /></StackPanel>"),
            Move("<StackPanel><Button Content=\"Save all\" /><MenuItem Header=\"Save all\" /></StackPanel>"));

    [Fact]
    public void TextsThatCannotMoveAreLeftAsTheyAre() =>
        Assert.Equal(Expected("<StackPanel><ComboBoxItem>Red apples</ComboBoxItem><TextBlock>Hello <Bold>you</Bold></TextBlock><Button Content=\"{x:Static p:Strings.SaveAll}\" /></StackPanel>"),
            Move("<StackPanel><ComboBoxItem>Red apples</ComboBoxItem><TextBlock>Hello <Bold>you</Bold></TextBlock><Button Content=\"Save all\" /></StackPanel>"));

    [Fact]
    public void ANamedElementUsesItsNameForTheKey() =>
        Assert.Equal(Expected("<Button x:Name=\"SaveButton\" Content=\"{x:Static p:Strings.SaveButton_Content}\" />"),
            Move("<Button x:Name=\"SaveButton\">Save all</Button>"));

    [Fact]
    public void NothingToMoveLeavesTheTextAlone()
    {
        var text = Markup("<Button Content=\"{Binding Caption}\" />");
        Assert.Same(text, XamlLocalisePlan.Rewrite(text, [], Target, "Shop"));
    }

    [Fact]
    public void TheRewrittenFileIsWellFormedXaml()
    {
        var result = Move(AllShapes);
        var root = XDocument.Parse(result).Root!;
        Assert.Equal("clr-namespace:Shop.Localization", root.GetNamespaceOfPrefix("p")?.NamespaceName);
    }

    [Fact]
    public void ASecondScanOfTheRewrittenFileFindsNothingToTick()
    {
        var result = Move(AllShapes);
        var findings = XamlLocaliseScanner.Scan("View.xaml", result).Findings;
        Assert.DoesNotContain(findings, finding => finding.IsSuggested);
        Assert.All(findings, finding => Assert.False(finding.CanMove));
    }

    private const string AllShapes = """
        <Window.Resources>
          <Style TargetType="Button">
            <Setter Property="ToolTip" Value="Click to save" />
            <Setter Property="Content">
              <Setter.Value>Default text</Setter.Value>
            </Setter>
          </Style>
        </Window.Resources>
        <StackPanel>
          <TextBlock Margin="4">Welcome back</TextBlock>
          <TextBlock>Hello <Bold>there</Bold></TextBlock>
          <Button x:Name="SaveButton" AutomationProperties.Name="Save the order">Save</Button>
          <GroupBox>
            <GroupBox.Header>Shipping address</GroupBox.Header>
            <TextBox Text="{Binding Street}" />
          </GroupBox>
          <Menu><MenuItem Header="_File"><MenuItem InputGestureText="Ctrl+O">Open file</MenuItem></MenuItem></Menu>
        </StackPanel>
        """;

    // ------------------------------------------------------------------ The .resx
    private const string ResxBefore = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n  <data name=\"Greeting\" xml:space=\"preserve\">\n    <value>Hello</value>\n  </data>\n</root>\n";

    [Fact]
    public void EntriesAreAddedAfterTheLastOne() =>
        Assert.Equal("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n  <data name=\"Greeting\" xml:space=\"preserve\">\n    <value>Hello</value>\n  </data>\n"
            + "  <data name=\"SaveAll\" xml:space=\"preserve\">\n    <value>Save &amp; close</value>\n  </data>\n"
            + "  <data name=\"Ready\" xml:space=\"preserve\">\n    <value>Ready</value>\n  </data>\n</root>\n",
            XamlLocalisePlan.AddEntries(ResxBefore, [("SaveAll", "Save & close"), ("Ready", "Ready")]));

    [Fact]
    public void AnEntryTheResxHoldsWithTheSameTextIsNotAddedTwice() =>
        Assert.Equal(ResxBefore, XamlLocalisePlan.AddEntries(ResxBefore, [("Greeting", "Hello")]));

    [Fact]
    public void AnEntryTheResxHoldsWithOtherTextIsRefused() =>
        Assert.Throws<InvalidOperationException>(() => XamlLocalisePlan.AddEntries(ResxBefore, [("Greeting", "Hi")]));

    [Fact]
    public void AnEntryAddedTwiceInOneBatchIsWrittenOnce() =>
        Assert.Single(ResxFile.Parse(XamlLocalisePlan.AddEntries(ResxBefore, [("SaveAll", "Save all"), ("SaveAll", "Save all")])).Entries, entry => entry.Name == "SaveAll");
}
