using WpfStudio.Core.Xaml;

namespace WpfStudio.Core.Tests.BindingBuilder;

/// <summary>Finding the attribute the binding builder edits, and what the form offers around it.</summary>
public sealed class BindingBuilderTargetTests
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" "
        + "xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\" xmlns:local=\"clr-namespace:App\"";

    private static readonly string View =
        $"<Window {Ns} x:Name=\"Root\" d:DataContext=\"{{d:DesignInstance local:MainViewModel}}\">\n"
        + "  <Window.Resources>\n"
        + "    <BooleanToVisibilityConverter x:Key=\"BoolToVis\"/>\n"
        + "    <local:MoneyConverter x:Key=\"Money\"/>\n"
        + "    <CollectionViewSource x:Key=\"Catalog\"/>\n"
        + "  </Window.Resources>\n"
        + "  <Grid x:Name=\"Layout\">\n"
        + "    <Grid.Resources><SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/><local:Other x:Key=\"Money\"/></Grid.Resources>\n"
        + "    <StackPanel>\n"
        + "      <TextBox Name=\"Search\" Text=\"{Binding Path=Name, Mode=TwoWay}\" Grid.Row=\"1\">\n"
        + "        <TextBox.Resources><SolidColorBrush x:Key=\"Own\" Color=\"Blue\"/></TextBox.Resources>\n"
        + "      </TextBox>\n"
        + "      <ItemsControl>\n"
        + "        <ItemsControl.ItemTemplate>\n"
        + "          <DataTemplate>\n"
        + "            <Border x:Name=\"Card\"><TextBlock x:Name=\"Caption\" Text=\"Hello &amp; welcome\"/></Border>\n"
        + "          </DataTemplate>\n"
        + "        </ItemsControl.ItemTemplate>\n"
        + "      </ItemsControl>\n"
        + "    </StackPanel>\n"
        + "  </Grid>\n"
        + "</Window>\n";

    private static BindingBuilderTarget At(string marker, string? text = null, int offset = 1)
    {
        text ??= View;
        var read = BindingBuilderTarget.Read(text, text.IndexOf(marker, StringComparison.Ordinal) + offset);
        Assert.Null(read.Error);
        return read.Target!;
    }

    [Fact]
    public void TheBindingAtTheCaretIsReadWithItsElementAndSpan()
    {
        var target = At("Path=Name");

        Assert.Equal("TextBox", target.Element);
        Assert.Equal("Text", target.Attribute);
        Assert.Equal("TextBox.Text", target.Title);
        Assert.Equal("{Binding Path=Name, Mode=TwoWay}", View[target.ValueStart..target.ValueEnd]);
        Assert.Equal('"', target.Quote);
        Assert.Equal("Name", target.Binding!.Path);
        Assert.Equal("TwoWay", target.Binding.Mode);
        Assert.True(target.HasDataContext);
        Assert.False(target.InTemplate);
        Assert.StartsWith("<TextBox Name=\"Search\"", target.StartTag);
    }

    [Fact]
    public void TheCaretOnTheAttributeNameOrAnAttachedPropertyAlsoCounts()
    {
        var named = At("Text=\"{Binding", offset: 0);
        Assert.Equal("Text", named.Attribute);

        var attached = At("Grid.Row=\"1\"", offset: 10);
        Assert.Equal("Grid.Row", attached.Attribute);
        Assert.Equal("Grid", attached.PropertyOwner);
        Assert.Equal("Row", attached.Property);
        Assert.True(attached.PropertyOwnerIsPresentation);
        Assert.Equal("Grid.Row on TextBox", attached.Title);
        Assert.Null(attached.Binding);
        Assert.Equal("1", attached.Value);
    }

    [Fact]
    public void ALiteralValueIsDecodedAndHasNoBinding()
    {
        var target = At("Hello");
        Assert.Equal("Hello & welcome", target.Value);
        Assert.Null(target.Binding);
        Assert.True(target.InTemplate);
    }

    [Fact]
    public void NamesFollowTheNamescope()
    {
        // Outside templates: every name of the file but those inside a template.
        Assert.Equal(["Root", "Layout", "Search"], At("Path=Name").Names);
        // Inside a data template: its own names first, then those around it, which WPF also searches.
        Assert.Equal(["Card", "Caption", "Root", "Layout", "Search"], At("Hello").Names);

        const string template = $"<Window {Ns} x:Name=\"Root\"><Window.Resources><ControlTemplate x:Key=\"T\"><Border x:Name=\"Frame\" Tag=\"x\"/></ControlTemplate></Window.Resources></Window>";
        Assert.Equal(["Frame"], At("Tag=", template).Names);
    }

    [Fact]
    public void AncestorsAreTheElementsAboveNearestFirst()
    {
        Assert.Equal(["StackPanel", "Grid", "Window"], At("Path=Name").Ancestors);
        // The template and the property element that hold it are not elements at run time; the items control is.
        Assert.Equal(["Border", "ItemsControl", "StackPanel", "Grid", "Window"], At("Hello").Ancestors);
    }

    [Fact]
    public void ResourcesInScopeComeNearestFirstWithoutTheElementsOwn()
    {
        var resources = At("Path=Name").Resources;
        Assert.Equal(["Accent", "Money", "BoolToVis", "Catalog"], resources.Select(resource => resource.Key));
        // The nearer Money hides the window's.
        Assert.Equal("Other", resources.Single(resource => resource.Key == "Money").Type);
        Assert.True(resources.Single(resource => resource.Key == "BoolToVis").IsConverter());
        Assert.False(resources.Single(resource => resource.Key == "Money").IsConverter());
        Assert.True(resources.Single(resource => resource.Key == "Money").IsConverter(new HashSet<string> { "Other" }));
        Assert.DoesNotContain(resources, resource => resource.Key == "Own");

        const string dictionary = $"<ResourceDictionary {Ns}><BooleanToVisibilityConverter x:Key=\"B\"/><Style x:Key=\"S\" TargetType=\"TextBlock\"><Setter Property=\"Text\" Value=\"x\"/></Style></ResourceDictionary>";
        Assert.Equal(["B", "S"], At("Value=", dictionary).Resources.Select(resource => resource.Key));
    }

    [Theory]
    [InlineData("x:Name=\"Search", "XAML directive")]
    [InlineData("xmlns:local", "namespace declaration")]
    [InlineData("d:DataContext", "designer")]
    [InlineData("<StackPanel>", "inside an attribute")]
    public void AttributesThatCannotHoldABindingAreRefused(string marker, string reason)
    {
        var text = marker == "x:Name=\"Search" ? View.Replace("Name=\"Search\"", "x:Name=\"Search\"", StringComparison.Ordinal) : View;
        var read = BindingBuilderTarget.Read(text, text.IndexOf(marker, StringComparison.Ordinal) + 3);
        Assert.Null(read.Target);
        Assert.Contains(reason, read.Error);
    }

    [Fact]
    public void BadlyFormedXamlSaysWhere()
    {
        var read = BindingBuilderTarget.Read("<Window>\n<Grid>\n</Window>", 3);
        Assert.Null(read.Target);
        Assert.Contains("line", read.Error);
    }

    [Fact]
    public void ValuesAreEncodedForTheAttributesQuote()
    {
        var target = At("Path=Name");
        Assert.Equal("{Binding A, ConverterParameter=&quot;x&quot; &amp; &lt;y'}", target.Encode("{Binding A, ConverterParameter=\"x\" & <y'}"));
        Assert.Equal("a&apos;b\"c", (target with { Quote = '\'' }).Encode("a'b\"c"));
    }

    [Fact]
    public void ThePathQueryAsksCompletionUnderThePrefixWithTheSource()
    {
        var target = At("Path=Name");
        var query = target.PathQuery(View, new BindingBuilderMarkup { ElementName = "Layout" }, "DataContext.Customer")!.Value;
        Assert.Equal(View.Replace("{Binding Path=Name, Mode=TwoWay}", "{Binding ElementName=Layout, Path=DataContext.Customer.a}", StringComparison.Ordinal), query.Text);
        Assert.Equal('a', query.Text[query.Position]);
        Assert.Equal('.', query.Text[query.Position - 1]);

        var top = target.PathQuery(View, new BindingBuilderMarkup(), "")!.Value;
        Assert.Contains("Text=\"{Binding Path=a}\"", top.Text);
        Assert.Equal("{Binding Path=".Length, top.Position - top.Text.IndexOf("{Binding Path=a}", StringComparison.Ordinal));

        // A prefix that would need quoting, or a document that changed under the element, asks nothing.
        Assert.Null(target.PathQuery(View, new BindingBuilderMarkup(), "Matrix[0,1]"));
        Assert.Null(target.PathQuery(View.Insert(0, " "), new BindingBuilderMarkup(), ""));
    }

    [Fact]
    public void AFileThatPrefixesWpfsNamespaceGetsBindingsWithThatPrefix()
    {
        const string prefixed = "<p:Window xmlns:p=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">"
            + "<p:TextBlock Text=\"Hello\"/></p:Window>";
        var target = At("Hello", prefixed);
        Assert.Equal("p:", target.PresentationPrefix);
        var query = target.PathQuery(prefixed, new BindingBuilderMarkup(), "")!.Value;
        Assert.Contains("Text=\"{p:Binding Path=a}\"", query.Text);

        // The default namespace wins when both spell it.
        Assert.Equal("", At("Path=Name").PresentationPrefix);
        Assert.Equal("", At("Hello", prefixed.Replace("xmlns:x=", "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=", StringComparison.Ordinal)).PresentationPrefix);
    }
}
