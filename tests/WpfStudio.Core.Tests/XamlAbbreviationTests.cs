using WpfStudio.Core.Wpf.XamlAbbreviation;

namespace WpfStudio.Core.Tests;

public sealed class XamlAbbreviationTests
{
    /// <summary>The markup an abbreviation writes, with four spaces a level and '\n'.</summary>
    private static string X(string abbreviation)
    {
        var (expansion, error) = XamlAbbreviationExpander.Expand(abbreviation);
        Assert.True(error is null, error?.Describe(abbreviation));
        return expansion!.Render(XamlAbbreviationFormat.Default).Text;
    }

    private static XamlAbbreviationError Error(string abbreviation)
    {
        var (expansion, error) = XamlAbbreviationExpander.Expand(abbreviation);
        Assert.Null(expansion);
        return Assert.IsType<XamlAbbreviationError>(error);
    }

    private static string Lines(params string[] lines) => string.Join("\n", lines);

    // ------------------------------------------------------------------ Operators

    [Fact]
    public void AnElementWithoutChildrenIsSelfClosed() => Assert.Equal("<Button />", X("Button"));

    [Fact]
    public void ChildGoesInsideOnItsOwnLine() =>
        Assert.Equal(Lines("<StackPanel>", "    <Button />", "</StackPanel>"), X("sp>btn"));

    [Fact]
    public void SiblingsFollowEachOther() => Assert.Equal(Lines("<Button />", "<TextBlock />"), X("btn+tb"));

    [Fact]
    public void ChildrenAfterAChildChainNestDeeper() =>
        Assert.Equal(Lines("<Border>", "    <StackPanel>", "        <Button />", "    </StackPanel>", "</Border>"), X("bd>sp>btn"));

    [Fact]
    public void SiblingAfterAChildStaysAtTheChildsLevel() =>
        Assert.Equal(Lines("<StackPanel>", "    <Button />", "    <TextBlock />", "</StackPanel>"), X("sp>btn+tb"));

    [Fact]
    public void ClimbGoesBackOneLevel() =>
        Assert.Equal(Lines("<StackPanel>", "    <Button />", "</StackPanel>", "<TextBlock />"), X("sp>btn^tb"));

    [Fact]
    public void TwoClimbsGoBackTwoLevels() =>
        Assert.Equal(Lines("<Grid>", "    <Border>", "        <Button />", "    </Border>", "</Grid>", "<TextBlock />"), X("g>bd>btn^^tb"));

    [Fact]
    public void ClimbingPastTheRootStaysAtTheTop() =>
        Assert.Equal(Lines("<StackPanel>", "    <Button />", "</StackPanel>", "<TextBlock />"), X("sp>btn^^^^tb"));

    [Fact]
    public void ClimbFromTheTopStaysAtTheTop() => Assert.Equal(Lines("<Button />", "<TextBlock />"), X("btn^tb"));

    [Fact]
    public void GroupKeepsItsChildrenAndTheNextSiblingFollowsIt() =>
        Assert.Equal(Lines("<StackPanel>", "    <Button />", "</StackPanel>", "<TextBlock />"), X("(sp>btn)+tb"));

    [Fact]
    public void GroupInsideAnElement() =>
        Assert.Equal(Lines("<Grid>", "    <Border>", "        <Button />", "    </Border>", "    <TextBlock />", "</Grid>"), X("g>(bd>btn)+tb"));

    [Fact]
    public void NestedGroups() =>
        Assert.Equal(Lines("<Border>", "    <Button />", "</Border>", "<TextBlock />", "<Image />"), X("((bd>btn)+tb)+img"));

    [Fact]
    public void RepeatWritesCopies() => Assert.Equal(Lines("<Button />", "<Button />", "<Button />"), X("btn*3"));

    [Fact]
    public void RepeatedElementRepeatsItsChildren() =>
        Assert.Equal(Lines("<Border>", "    <Button />", "</Border>", "<Border>", "    <Button />", "</Border>"), X("bd*2>btn"));

    [Fact]
    public void RepeatedGroupRepeatsItsWholeContent() =>
        Assert.Equal(Lines("<TextBlock />", "<TextBox />", "<TextBlock />", "<TextBox />"), X("(tb+tbx)*2"));

    [Fact]
    public void RepeatInsideAChildThenClimb() =>
        Assert.Equal(Lines("<StackPanel>", "    <Button />", "    <Button />", "</StackPanel>", "<Separator />"), X("sp>btn*2^sep"));

    [Fact]
    public void RepeatAndDecoratorsMayComeInAnyOrder() => Assert.Equal(X("btn*2{Go}"), X("btn{Go}*2"));

    // ------------------------------------------------------------------ Names, styles and attributes

    [Fact]
    public void HashGivesXName() => Assert.Equal("<TextBox x:Name=\"query\" />", X("tbx#query"));

    [Fact]
    public void DotGivesAStaticResourceStyle() => Assert.Equal("<Button Style=\"{StaticResource Primary}\" />", X("btn.Primary"));

    [Fact]
    public void XNameIsWrittenFirstAndTheRestInTheOrderTyped() =>
        Assert.Equal("<Button x:Name=\"save\" Style=\"{StaticResource Accent}\" Margin=\"8\" />", X("btn.Accent[Margin=8]#save"));

    [Fact]
    public void AttributesAreSeparatedBySpaces() =>
        Assert.Equal("<Button Margin=\"8\" Padding=\"4,2\" />", X("btn[Margin=8 Padding=4,2]"));

    [Fact]
    public void QuotedValuesKeepTheirSpaces() =>
        Assert.Equal("<Button Content=\"Save all\" ToolTip=\"It's done\" />", X("btn[Content=\"Save all\" ToolTip=\"It's done\"]"));

    [Fact]
    public void SingleQuotesWorkToo() => Assert.Equal("<TextBlock Text=\"say &quot;hi&quot;\" />", X("tb[Text='say \"hi\"']"));

    [Fact]
    public void ABareNameGetsAnEmptyValueToFillIn()
    {
        var (expansion, _) = XamlAbbreviationExpander.Expand("btn[IsEnabled Margin=2 Tag]");
        var text = expansion!.Render(XamlAbbreviationFormat.Default);
        Assert.Equal("<Button IsEnabled=\"\" Margin=\"2\" Tag=\"\" />", text.Text);
        Assert.Equal([text.Text.IndexOf("IsEnabled=\"", StringComparison.Ordinal) + 11, text.Text.IndexOf("Tag=\"", StringComparison.Ordinal) + 5], text.Fields);
    }

    [Fact]
    public void AnEqualsSignWithNothingAfterItIsAlsoAFieldToFillIn()
    {
        var (expansion, _) = XamlAbbreviationExpander.Expand("tb[Text=]");
        Assert.Single(expansion!.Render(XamlAbbreviationFormat.Default).Fields);
    }

    [Fact]
    public void AnUnquotedValueMayHoldAMarkupExtensionWithSpaces() =>
        Assert.Equal("<TextBlock Foreground=\"{DynamicResource AccentBrush}\" />", X("tb[Foreground={DynamicResource AccentBrush}]"));

    [Fact]
    public void AttributeNamesMayBeAttachedOrPrefixed() =>
        Assert.Equal("<Border Grid.Row=\"1\" d:DataContext=\"x\" x:Key=\"Card\" />", X("bd[Grid.Row=1 d:DataContext=x x:Key=Card]"));

    [Fact]
    public void EmptyAttributeBracketsWriteNothing() => Assert.Equal("<Button />", X("btn[]"));

    [Fact]
    public void AtGivesABinding() => Assert.Equal("<TextBlock Text=\"{Binding Name}\" />", X("tb[Text=@Name]"));

    [Fact]
    public void CommandBindingsWork() =>
        Assert.Equal("<Button Command=\"{Binding SaveCommand}\" Content=\"Save\" />", X("btn[Command=@SaveCommand]{Save}"));

    [Fact]
    public void BindingPathsMayHoldDotsAndIndexers() =>
        Assert.Equal("<TextBlock Text=\"{Binding Items[0].Name}\" />", X("tb[Text=@Items[0].Name]"));

    [Fact]
    public void QuotedAtIsLiteralText() => Assert.Equal("<TextBlock Text=\"@Name\" />", X("tb[Text=\"@Name\"]"));

    [Fact]
    public void AttributeValuesAreEscapedButEntitiesAreKept() =>
        Assert.Equal("<TextBlock Text=\"a &lt; b &amp; c &amp; d\" />", X("tb[Text=\"a < b & c &amp; d\"]"));

    // ------------------------------------------------------------------ Text and content properties

    [Theory]
    [InlineData("tb", "TextBlock", "Text")]
    [InlineData("tbx", "TextBox", "Text")]
    [InlineData("Run", "Run", "Text")]
    [InlineData("ti", "TabItem", "Header")]
    [InlineData("gb", "GroupBox", "Header")]
    [InlineData("exp", "Expander", "Header")]
    [InlineData("mi", "MenuItem", "Header")]
    [InlineData("btn", "Button", "Content")]
    [InlineData("lbl", "Label", "Content")]
    [InlineData("chk", "CheckBox", "Content")]
    [InlineData("rb", "RadioButton", "Content")]
    [InlineData("uc", "UserControl", "Content")]
    public void TextSetsTheContentProperty(string abbreviation, string type, string property) =>
        Assert.Equal($"<{type} {property}=\"Save\" />", X(abbreviation + "{Save}"));

    [Fact]
    public void TextGoesBetweenTheTagsOfOtherElements() => Assert.Equal("<Paragraph>Hello there</Paragraph>", X("Paragraph{Hello there}"));

    [Fact]
    public void TextBetweenTagsIsEscaped() => Assert.Equal("<Bold>a &lt; b &gt; c &amp; d</Bold>", X("Bold{a < b > c & d}"));

    [Fact]
    public void TextInAnAttributeIsEscaped() => Assert.Equal("<Button Content=\"Save &amp; close &quot;now&quot;\" />", X("btn{Save & close \"now\"}"));

    [Fact]
    public void TextThatStartsWithABraceIsNotReadAsAMarkupExtension() => Assert.Equal("<TextBlock Text=\"{}{0} items\" />", X("tb{{0} items}"));

    [Fact]
    public void TextAndChildrenOfAHeaderedElement() =>
        Assert.Equal(Lines("<Expander Header=\"Details\">", "    <StackPanel />", "</Expander>"), X("exp{Details}>sp"));

    [Fact]
    public void ElementTextComesBeforeChildren() =>
        Assert.Equal(Lines("<Paragraph>", "    Hello", "    <Run Text=\"x\" />", "</Paragraph>"), X("Paragraph{Hello}>Run{x}"));

    // ------------------------------------------------------------------ Numbering

    [Fact]
    public void DollarNumbersCopiesFromOne() =>
        Assert.Equal(Lines("<TextBlock x:Name=\"label1\" />", "<TextBlock x:Name=\"label2\" />", "<TextBlock x:Name=\"label3\" />"), X("tb#label$*3"));

    [Fact]
    public void DoubleDollarPads() => Assert.Equal(Lines("<Button Content=\"Item 09\" />", "<Button Content=\"Item 10\" />"), X("btn{Item $$@9}*2"));

    [Fact]
    public void AtStartsTheCountElsewhere() =>
        Assert.Equal(Lines("<RowDefinition Tag=\"3\" />", "<RowDefinition Tag=\"4\" />"), X("RowDefinition[Tag=$@3]*2"));

    [Fact]
    public void AtMinusCountsDown() =>
        Assert.Equal(Lines("<TextBlock Text=\"3\" />", "<TextBlock Text=\"2\" />", "<TextBlock Text=\"1\" />"), X("tb{$@-}*3"));

    [Fact]
    public void AtMinusWithAStartCountsDownToIt() =>
        Assert.Equal(Lines("<TextBlock Text=\"6\" />", "<TextBlock Text=\"5\" />"), X("tb{$@-5}*2"));

    [Fact]
    public void ChildrenNumberWithTheirRepeatedParent() =>
        Assert.Equal(Lines("<Border>", "    <TextBlock Text=\"1\" />", "</Border>", "<Border>", "    <TextBlock Text=\"2\" />", "</Border>"), X("bd*2>tb{$}"));

    [Fact]
    public void ARepeatedGroupNumbersItsElements() =>
        Assert.Equal(Lines("<Label Content=\"Name 1\" />", "<TextBox x:Name=\"field1\" />", "<Label Content=\"Name 2\" />", "<TextBox x:Name=\"field2\" />"), X("(lbl{Name $}+tbx#field$)*2"));

    [Fact]
    public void DollarOutsideARepeatIsOne() => Assert.Equal("<TextBlock Text=\"1\" />", X("tb{$}"));

    [Fact]
    public void BackslashDollarIsADollarSign() => Assert.Equal("<TextBlock Text=\"$5\" />", X("tb{\\$5}"));

    [Fact]
    public void NumberingInAStyleKeyAndBinding() =>
        Assert.Equal(Lines("<TextBlock Style=\"{StaticResource H1}\" Text=\"{Binding Line1}\" />", "<TextBlock Style=\"{StaticResource H2}\" Text=\"{Binding Line2}\" />"), X("tb.H$[Text=@Line$]*2"));

    [Fact]
    public void NumberingInGridRowsFromZero() =>
        Assert.Equal(Lines("<TextBlock Grid.Row=\"0\" />", "<TextBlock Grid.Row=\"1\" />"), X("tb@r$@0*2"));

    [Theory]
    [InlineData("$", 0, 1, "1")]
    [InlineData("$$$", 4, 5, "005")]
    [InlineData("a$@10b", 2, 3, "a12b")]
    [InlineData("$@-", 0, 4, "4")]
    [InlineData("$@-2", 3, 4, "2")]
    [InlineData("x$@y", 1, 2, "x2@y")]
    [InlineData("\\$$", 1, 2, "$2")]
    public void NumberForms(string value, int index, int count, string expected) => Assert.Equal(expected, XamlAbbreviationExpander.Number(value, index, count));

    // ------------------------------------------------------------------ Grid and dock help

    [Fact]
    public void GridRowsAndColumnsWriteDefinitions() => Assert.Equal(Lines(
        "<Grid>",
        "    <Grid.RowDefinitions>",
        "        <RowDefinition Height=\"Auto\" />",
        "        <RowDefinition Height=\"*\" />",
        "        <RowDefinition Height=\"2*\" />",
        "    </Grid.RowDefinitions>",
        "    <Grid.ColumnDefinitions>",
        "        <ColumnDefinition Width=\"*\" />",
        "        <ColumnDefinition Width=\"200\" />",
        "    </Grid.ColumnDefinitions>",
        "</Grid>"), X("Grid[rows=Auto,*,2* cols=*,200]"));

    [Fact]
    public void GridShortNameWithOnlyColumnsAndOtherAttributes() => Assert.Equal(Lines(
        "<Grid Margin=\"8\">",
        "    <Grid.ColumnDefinitions>",
        "        <ColumnDefinition Width=\"Auto\" />",
        "    </Grid.ColumnDefinitions>",
        "</Grid>"), X("g[cols=Auto Margin=8]"));

    [Fact]
    public void RowsOnAnythingButAGridAreAnOrdinaryAttribute() => Assert.Equal("<UniformGrid rows=\"3\" />", X("UniformGrid[rows=3]"));

    [Theory]
    [InlineData("@r1", "Grid.Row=\"1\"")]
    [InlineData("@c2", "Grid.Column=\"2\"")]
    [InlineData("@rs2", "Grid.RowSpan=\"2\"")]
    [InlineData("@cs3", "Grid.ColumnSpan=\"3\"")]
    [InlineData("@dTop", "DockPanel.Dock=\"Top\"")]
    [InlineData("@dbottom", "DockPanel.Dock=\"Bottom\"")]
    public void AtFormsWriteAttachedProperties(string form, string attribute) => Assert.Equal($"<Button {attribute} />", X("btn" + form));

    [Fact]
    public void TheWholeLayoutFromTheTask() => Assert.Equal(Lines(
        "<Grid>",
        "    <Grid.RowDefinitions>",
        "        <RowDefinition Height=\"Auto\" />",
        "        <RowDefinition Height=\"*\" />",
        "    </Grid.RowDefinitions>",
        "    <Grid.ColumnDefinitions>",
        "        <ColumnDefinition Width=\"*\" />",
        "        <ColumnDefinition Width=\"200\" />",
        "    </Grid.ColumnDefinitions>",
        "    <StackPanel Grid.Row=\"1\">",
        "        <Button Content=\"Save\" />",
        "        <Button Content=\"Cancel\" />",
        "    </StackPanel>",
        "</Grid>"), X("Grid[rows=Auto,* cols=*,200]>sp@r1>btn{Save}+btn{Cancel}"));

    [Fact]
    public void RowAndColumnTogether() => Assert.Equal("<Border Grid.Row=\"1\" Grid.Column=\"2\" Grid.ColumnSpan=\"2\" />", X("bd@r1@c2@cs2"));

    // ------------------------------------------------------------------ Names: short, real, prefixed, property elements

    [Theory]
    [InlineData("g", "Grid")]
    [InlineData("dp", "DockPanel")]
    [InlineData("wp", "WrapPanel")]
    [InlineData("sv", "ScrollViewer")]
    [InlineData("vb", "Viewbox")]
    [InlineData("cb", "ComboBox")]
    [InlineData("lb", "ListBox")]
    [InlineData("lv", "ListView")]
    [InlineData("dg", "DataGrid")]
    [InlineData("ic", "ItemsControl")]
    [InlineData("tc", "TabControl")]
    [InlineData("img", "Image")]
    [InlineData("sep", "Separator")]
    [InlineData("rect", "Rectangle")]
    [InlineData("el", "Ellipse")]
    [InlineData("pb", "ProgressBar")]
    [InlineData("sl", "Slider")]
    public void ShortNames(string abbreviation, string type) => Assert.Equal($"<{type} />", X(abbreviation));

    [Fact]
    public void EveryShortNameIsAShortLowerCaseWord() =>
        Assert.All(XamlAbbreviationNames.ShortNames, pair => Assert.Matches("^[a-z]{1,4}$", pair.Key));

    [Fact]
    public void HorizontalStackPanel() => Assert.Equal("<StackPanel Orientation=\"Horizontal\" />", X("sph"));

    [Fact]
    public void AnOrientationTypedReplacesTheShortNamesOwn() => Assert.Equal("<StackPanel Orientation=\"Vertical\" />", X("sph[Orientation=Vertical]"));

    [Theory]
    [InlineData("Btn")]
    [InlineData("BTN")]
    [InlineData("Sp")]
    [InlineData("button")]
    public void ShortNamesAreMatchedExactly(string name) => Assert.Equal($"<{name} />", X(name));

    [Fact]
    public void RealTypeNamesAreUsedAsWritten() => Assert.Equal("<Grid />", X("Grid"));

    [Fact]
    public void PrefixedNamesAreUsedAsWritten() =>
        Assert.Equal(Lines("<local:OrderView x:Name=\"orders\">", "    <controls:Badge />", "</local:OrderView>"), X("local:OrderView#orders>controls:Badge"));

    [Fact]
    public void PropertyElementsKeepTheirDot() => Assert.Equal(Lines(
        "<Grid.RowDefinitions>",
        "    <RowDefinition />",
        "    <RowDefinition />",
        "    <RowDefinition />",
        "</Grid.RowDefinitions>"), X("Grid.RowDefinitions>RowDefinition*3"));

    [Fact]
    public void PropertyElementInsideItsOwner() => Assert.Equal(Lines(
        "<Border>",
        "    <Border.Background>",
        "        <SolidColorBrush Color=\"Red\" />",
        "    </Border.Background>",
        "</Border>"), X("bd>Border.Background>SolidColorBrush[Color=Red]"));

    [Fact]
    public void PrefixedPropertyElement() => Assert.Equal("<local:Card.Header />", X("local:Card.Header"));

    // ------------------------------------------------------------------ Errors, with positions counted from 1

    [Theory]
    [InlineData("Grid>>Button", "Expected an element name at 6")]
    [InlineData(">btn", "Expected an element name at 1")]
    [InlineData("btn>", "Expected an element name at 5")]
    [InlineData("btn+", "Expected an element name at 5")]
    [InlineData("btn^", "Expected an element name at 5")]
    [InlineData("1btn", "Expected an element name at 1")]
    [InlineData("btn[Content=Save", "Expected ] to close the attributes opened at 4")]
    [InlineData("btn{Save", "Expected } to close the text opened at 4")]
    [InlineData("(sp>btn", "Expected ) to close the group opened at 1")]
    [InlineData("()", "Expected an element name at 2")]
    [InlineData("btn)", "Unexpected ) at 4")]
    [InlineData("btn*", "Expected a number after * at 5")]
    [InlineData("btn*0", "Repeat at least once at 4")]
    [InlineData("btn*2*3", "The repeat is set twice at 6")]
    [InlineData("btn#", "Expected a name after # at 5")]
    [InlineData("btn.", "Expected a resource key after . at 5")]
    [InlineData("btn[=x]", "Expected an attribute name at 5")]
    [InlineData("btn[Content=\"Save]", "Expected \" to close the value opened at 13")]
    [InlineData("btn[Content=@]", "Expected a binding path after @ at 14")]
    [InlineData("btn[A=\"1\"x]", "Expected a space or ] after the value at 10")]
    [InlineData("btn@z1", "Expected r, c, rs, cs or d after @ at 5")]
    [InlineData("btn@r", "Expected a number after @r at 6")]
    [InlineData("btn@d", "Expected Left, Top, Right or Bottom after @d at 6")]
    [InlineData("btn@dUp", "Dock is Left, Top, Right or Bottom, not Up, at 6")]
    [InlineData("(sp+tb)>btn", "A group has no children of its own: put them inside its parentheses at 8")]
    [InlineData("sp btn", "Unexpected space at 3")]
    [InlineData("btn!", "Unexpected ! at 4")]
    [InlineData("btn#a#b", "x:Name is set twice at 6")]
    [InlineData("btn.A[Style=B]", "Style is set twice at 7")]
    [InlineData("btn[Margin=1 Margin=2]", "Margin is set twice at 14")]
    [InlineData("btn[Content=x]{y}", "Content is set twice at 15")]
    [InlineData("btn{a}{b}", "The text is set twice at 7")]
    [InlineData("btn@r1@r2", "Grid.Row is set twice at 7")]
    [InlineData("g[rows=Auto,,*]", "Expected a height for every row at 3")]
    public void MalformedAbbreviationsSayWhereAndWhy(string abbreviation, string message)
    {
        var error = Error(abbreviation);
        Assert.Equal(message, error.Message);
        Assert.Equal($"{message} in `{abbreviation}`", error.Describe(abbreviation));
    }

    [Fact]
    public void TheStatusExampleFromTheTask() => Assert.Equal("Expected an element name at 6 in `Grid>>Button`", Error("Grid>>Button").Describe("Grid>>Button"));

    [Fact]
    public void TooManyElementsAreRefusedBeforeAnyIsWritten()
    {
        Assert.Contains("more than 10000 elements", Error("g*200>btn*100").Message, StringComparison.Ordinal);
        Assert.Contains("Repeat at most", Error("btn*99999999999").Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyAbbreviationIsAnError() => Assert.Equal(1, Error("").Position);

    // ------------------------------------------------------------------ Layout: indentation, line breaks, snippet bodies

    [Fact]
    public void RenderUsesTheLinesIndentationAndTheEditorsUnitAfterTheFirstLine()
    {
        var (expansion, _) = XamlAbbreviationExpander.Expand("sp>btn");
        Assert.Equal("<StackPanel>\r\n\t\t<Button />\r\n\t</StackPanel>", expansion!.Render(new("\t", "\r\n", "\t")).Text);
        Assert.Equal("<StackPanel>\n      <Button />\n    </StackPanel>", expansion.Render(new("  ", "\n", "    ")).Text);
    }

    [Fact]
    public void SnippetBodyHasFieldsEscapedDollarsAndTheCaretAtTheEnd()
    {
        var (expansion, _) = XamlAbbreviationExpander.Expand("sp>btn[Tag]{\\$1}+tb[Text]");
        Assert.Equal("<StackPanel>\n    <Button Tag=\"$field1=$\" Content=\"$$1\" />\n    <TextBlock Text=\"$field2=$\" />\n</StackPanel>$end$", expansion!.SnippetBody());
        var parts = WpfStudio.Core.Text.SnippetCatalog.Parse(expansion.SnippetBody());
        Assert.Equal(2, parts.OfType<WpfStudio.Core.Text.SnippetField>().Count());
        Assert.Contains(parts, part => part is WpfStudio.Core.Text.SnippetLiteral literal && literal.Text.Contains("Content=\"$1\"", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ Finding the abbreviation before the caret

    private static string? Found(string marked)
    {
        int caret = marked.IndexOf('|', StringComparison.Ordinal);
        var text = marked.Remove(caret, 1);
        return XamlAbbreviationFinder.Find(text, caret) is { } span ? text.Substring(span.Start, span.Length) : null;
    }

    [Theory]
    [InlineData("    sp>btn*2|", "sp>btn*2")]
    [InlineData("<Grid>sp>btn|", "sp>btn")]
    [InlineData("<StackPanel Margin=\"8\">btn*2|", "btn*2")]
    [InlineData("<Button Content=\"x\" />tb|", "tb")]
    [InlineData("<Button/>tb|", "tb")]
    [InlineData("<TextBlock Text=\"a\"></TextBlock>sp>tb|", "sp>tb")]
    [InlineData("<Run>Hi</Run>tb|", "tb")]
    [InlineData("<!-- note -->tb|", "tb")]
    [InlineData("x btn[Content=\"Save all\" IsEnabled]|", "btn[Content=\"Save all\" IsEnabled]")]
    [InlineData("  tb{Hello there > world}|", "tb{Hello there > world}")]
    [InlineData("  (sp>btn)+tb|", "(sp>btn)+tb")]
    [InlineData("<Grid>\n    g>btn|\n</Grid>", "g>btn")]
    [InlineData("btn| tail", "btn")]
    [InlineData("  tb[Text=@Name]|", "tb[Text=@Name]")]
    public void FindsTheAbbreviationThatEndsAtTheCaret(string marked, string expected) => Assert.Equal(expected, Found(marked));

    [Theory]
    [InlineData("|btn")]
    [InlineData("btn |")]
    [InlineData("<Grid>|")]
    [InlineData("<Button Content=\"x|")]
    [InlineData("<Button Margin=sp|")]
    public void NothingWhenTheCaretDoesNotFollowAnAbbreviation(string marked) => Assert.Null(Found(marked));

    // ------------------------------------------------------------------ Wrapping existing markup

    private static string Wrap(string abbreviation, string text, int start, int length)
    {
        var (expansion, error) = XamlAbbreviationExpander.Wrap(abbreviation, XamlAbbreviationFinder.ContentLines(text, start, length));
        Assert.Null(error);
        return expansion!.Render(new("    ", "\n", XamlAbbreviationFinder.LineIndentation(text, start))).Text;
    }

    [Fact]
    public void WrapsOneElementInsideTheInnermostElement()
    {
        const string text = "<Grid>\n    <Button Content=\"Save\" />\n</Grid>";
        var element = XamlAbbreviationFinder.ElementAt(text, text.IndexOf("Content", StringComparison.Ordinal))!.Value;
        Assert.Equal("<Button Content=\"Save\" />", text.Substring(element.Start, element.Length));
        Assert.Equal("<Border Padding=\"4\">\n        <StackPanel>\n            <Button Content=\"Save\" />\n        </StackPanel>\n    </Border>",
            Wrap("bd[Padding=4]>sp", text, element.Start, element.Length));
    }

    [Fact]
    public void WrapsSeveralSelectedElementsKeepingTheirRelativeIndentation()
    {
        const string text = "<Grid>\n    <Button />\n    <StackPanel>\n        <TextBlock />\n    </StackPanel>\n</Grid>";
        int start = text.IndexOf("<Button", StringComparison.Ordinal), end = text.IndexOf("</StackPanel>", StringComparison.Ordinal) + "</StackPanel>".Length;
        var selection = XamlAbbreviationFinder.Trim(text, start - 4, end - start + 5)!.Value;
        Assert.Equal((start, end - start), selection);
        Assert.Equal("<Border>\n        <Button />\n        <StackPanel>\n            <TextBlock />\n        </StackPanel>\n    </Border>",
            Wrap("bd", text, selection.Start, selection.Length));
    }

    [Fact]
    public void WrapGoesAfterTheInnermostElementsOwnChildrenAndIntoTheLastBranch()
    {
        const string text = "<Button />";
        Assert.Equal(Lines(
            "<Grid>",
            "    <Grid.RowDefinitions>",
            "        <RowDefinition Height=\"*\" />",
            "    </Grid.RowDefinitions>",
            "    <TextBlock />",
            "    <Border>",
            "        <Button />",
            "    </Border>",
            "</Grid>"), Wrap("g[rows=*]>tb+bd", text, 0, text.Length));
    }

    [Fact]
    public void WrapIntoARepeatedElementPutsTheContentInEachCopy() =>
        Assert.Equal(Lines("<Border>", "    <Button />", "</Border>", "<Border>", "    <Button />", "</Border>"), Wrap("bd*2", "<Button />", 0, 10));

    [Fact]
    public void WrapKeepsBlankLinesEmptyAndDollarSignsAsTheyAre()
    {
        const string text = "  <TextBlock Text=\"$5\" />\n\n  <Image />";
        Assert.Equal("<StackPanel>\n      <TextBlock Text=\"$5\" />\n\n      <Image />\n  </StackPanel>",
            Wrap("sp", text, 2, text.Length - 2));
    }

    [Fact]
    public void WrapWithABadAbbreviationReportsIt() => Assert.Equal("Expected an element name at 4", XamlAbbreviationExpander.Wrap("sp>", ["<Button />"]).Error!.Message);

    [Theory]
    [InlineData("<Grid>\n    <Button>\n        <TextBlock />\n    </Button>\n</Grid>", "<TextBlock", "<TextBlock />")]
    [InlineData("<Grid>\n    <Button>\n        <TextBlock />\n    </Button>\n</Grid>", "</Button", "<Button>\n        <TextBlock />\n    </Button>")]
    [InlineData("<Grid>\n    <Button Content=\"a > b\" />\n</Grid>", "a > b", "<Button Content=\"a > b\" />")]
    [InlineData("<Grid>\n    <!-- <Button> -->\n    <Image />\n</Grid>", "<Image", "<Image />")]
    public void ElementAtTheCaret(string text, string at, string expected)
    {
        var element = XamlAbbreviationFinder.ElementAt(text, text.IndexOf(at, StringComparison.Ordinal) + 1)!.Value;
        Assert.Equal(expected, text.Substring(element.Start, element.Length));
    }

    [Fact]
    public void ACaretInTheIndentationOfALineMeansTheElementOnIt()
    {
        const string text = "<Grid>\n    <Image />\n</Grid>";
        var element = XamlAbbreviationFinder.ElementAt(text, text.IndexOf("<Image", StringComparison.Ordinal) - 2)!.Value;
        Assert.Equal("<Image />", text.Substring(element.Start, element.Length));
    }

    [Theory]
    [InlineData("<Grid><Button/>|<TextBlock/></Grid>", "<TextBlock/>")]
    [InlineData("<Grid><Button/>|</Grid>", "<Button/>")]
    [InlineData("<Grid><Button/></Grid>|", "<Grid><Button/></Grid>")]
    [InlineData("<Grid>|<Button/></Grid>", "<Button/>")]
    [InlineData("<Grid><Button/> | <Image/></Grid>", "<Grid><Button/>  <Image/></Grid>")]
    public void AnElementThatStartsAtTheCaretWinsOverOneThatEndsThere(string marked, string expected)
    {
        int caret = marked.IndexOf('|', StringComparison.Ordinal);
        var text = marked.Remove(caret, 1);
        var element = XamlAbbreviationFinder.ElementAt(text, caret)!.Value;
        Assert.Equal(expected, text.Substring(element.Start, element.Length));
    }

    [Fact]
    public void GridDefinitionsCountTowardsTheElementLimit()
    {
        var rows = string.Join(",", Enumerable.Repeat("*", 1000));
        Assert.Contains("more than 10000 elements", Error($"g[rows={rows}]*10000").Message, StringComparison.Ordinal);
        Assert.Contains("more than 10000 elements", Error($"g[cols={rows}]*10").Message, StringComparison.Ordinal);
        X($"g[rows={string.Join(",", Enumerable.Repeat("*", 100))}]*10");
    }

    [Fact]
    public void NoElementOutsideAnyMarkup() => Assert.Null(XamlAbbreviationFinder.ElementAt("just text", 3));

    [Fact]
    public void TrimOfWhiteSpaceOnlyIsNothing() => Assert.Null(XamlAbbreviationFinder.Trim("a   b", 1, 3));
}
