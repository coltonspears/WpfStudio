using WpfStudio.Core.Xaml;

namespace WpfStudio.Core.Tests.BindingBuilder;

/// <summary>Reading a {Binding} and writing it back in one order, in the shortest form XAML reads the same way.</summary>
public sealed class BindingBuilderMarkupTests
{
    private static string RoundTrip(string text) => BindingBuilderMarkup.Parse(text)!.Write();

    [Theory]
    [InlineData("{Binding}")]
    [InlineData("{Binding Name}")]
    [InlineData("{Binding .}")]
    [InlineData("{Binding Name, Mode=TwoWay}")]
    [InlineData("{Binding Customer.Address.City, UpdateSourceTrigger=PropertyChanged}")]
    [InlineData("{Binding Text, ElementName=Search}")]
    [InlineData("{Binding Width, RelativeSource={RelativeSource Self}}")]
    [InlineData("{Binding DataContext.Save, RelativeSource={RelativeSource AncestorType=Window}}")]
    [InlineData("{Binding Tag, RelativeSource={RelativeSource AncestorType=local:Card, AncestorLevel=2}}")]
    [InlineData("{Binding Items, Source={StaticResource Catalog}}")]
    [InlineData("{Binding IsBusy, Converter={StaticResource BoolToVis}, ConverterParameter=Inverse}")]
    [InlineData("{Binding Price, StringFormat={}{0:N2}}")]
    [InlineData("{Binding Price, StringFormat='{}{0:#,0.00} items'}")]
    [InlineData("{Binding Total, StringFormat=Total: {0:C}}")]
    [InlineData("{Binding Total, StringFormat='Total: {0:C}, due'}")]
    [InlineData("{Binding Name, FallbackValue=(none), TargetNullValue=''}")]
    [InlineData("{Binding Name, FallbackValue={x:Null}}")]
    [InlineData("{Binding Query, Delay=300, ValidatesOnDataErrors=True, ValidatesOnNotifyDataErrors=False, NotifyOnValidationError=True}")]
    [InlineData("{Binding Path=(Validation.Errors)[0].ErrorContent, RelativeSource={RelativeSource Self}}")]
    [InlineData("{Binding Name, IsAsync=True, XPath=@Name}")]
    [InlineData("{p:Binding Name}")]
    public void CanonicalTextComesBackUnchanged(string text) => Assert.Equal(text, RoundTrip(text));

    [Theory]
    [InlineData("{Binding Path=Name, Mode=TwoWay}", "{Binding Name, Mode=TwoWay}")]
    [InlineData("{Binding Mode=OneWay, ElementName=Box, Path=Text}", "{Binding Text, ElementName=Box, Mode=OneWay}")]
    [InlineData("{Binding  Name ,   Mode = twoway }", "{Binding Name, Mode=TwoWay}")]
    [InlineData("{Binding Price, StringFormat='{}{0:N2}'}", "{Binding Price, StringFormat={}{0:N2}}")]
    [InlineData("{Binding Name, ValidatesOnDataErrors=true}", "{Binding Name, ValidatesOnDataErrors=True}")]
    [InlineData("{Binding Name, ConverterParameter=\"a, b\"}", "{Binding Name, ConverterParameter='a, b'}")]
    [InlineData("{Binding Path='Matrix[0,1]'}", "{Binding 'Matrix[0,1]'}")]
    public void OtherFormsAreWrittenInTheStableOrder(string text, string expected) => Assert.Equal(expected, RoundTrip(text));

    [Fact]
    public void DefaultsAreLeftOut()
    {
        Assert.Equal("{Binding Name}", RoundTrip("{Binding Mode=Default, Path=Name, UpdateSourceTrigger=Default, Delay=0, ValidatesOnDataErrors=False, ValidatesOnNotifyDataErrors=True, NotifyOnValidationError=False}"));
        Assert.Equal("{Binding}", new BindingBuilderMarkup { Path = "", Mode = "Default", Converter = "", StringFormat = "" }.Write());
        // An empty string is a value for these three, so it is written.
        Assert.Equal("{Binding Name, ConverterParameter='', FallbackValue='', TargetNullValue=''}",
            new BindingBuilderMarkup { Path = "Name", ConverterParameter = "", FallbackValue = "", TargetNullValue = "" }.Write());
    }

    [Fact]
    public void UnknownPartsAreKeptAsWrittenAfterTheKnownOnes()
    {
        var markup = BindingBuilderMarkup.Parse("{Binding Name, IsAsync=True, Mode=OneWay, BindingGroupName='Group A', ConverterCulture=de-DE}")!;
        Assert.Equal(["IsAsync=True", "BindingGroupName='Group A'", "ConverterCulture=de-DE"], markup.Others);
        Assert.Equal("{Binding Name, Mode=OneWay, IsAsync=True, BindingGroupName='Group A', ConverterCulture=de-DE}", markup.Write());
        // A second path is not the builder's to drop: it is kept, and XAML reports it.
        Assert.Equal("{Binding Name, Path=Other}", RoundTrip("{Binding Name, Path=Other}"));
    }

    [Theory]
    [InlineData("{0:N2}", "StringFormat={}{0:N2}")]
    [InlineData("{0:#,0.00}", "StringFormat='{}{0:#,0.00}'")]
    [InlineData("N2", "StringFormat=N2")]
    [InlineData("Total: {0:C}", "StringFormat=Total: {0:C}")]
    [InlineData("{0:N2} of {1:N2}", "StringFormat={}{0:N2} of {1:N2}")]
    [InlineData("{0:C}, {1}", "StringFormat='{}{0:C}, {1}'")]
    [InlineData("It's {0}", "StringFormat='It\\'s {0}'")]
    [InlineData("{{literal}} {0}", "StringFormat={}{{literal}} {0}")]
    [InlineData("a=b {0}", "StringFormat='a=b {0}'")]
    [InlineData("{0} ", "StringFormat='{}{0} '")]
    public void StringFormatIsEscapedOnlyAsMuchAsXamlNeeds(string format, string written)
    {
        var text = new BindingBuilderMarkup { Path = "Price", StringFormat = BindingBuilderMarkup.StringFormatValue(format) }.Write();
        Assert.Equal("{Binding Price, " + written + "}", text);
        // Read back, it is the same format.
        Assert.Equal(format, BindingBuilderMarkup.FormatOf(BindingBuilderMarkup.Parse(text)!.StringFormat));
    }

    [Theory]
    [InlineData("a, b", "'a, b'")]
    [InlineData("x=y", "'x=y'")]
    [InlineData(" lead", "' lead'")]
    [InlineData(@"C:\Temp", @"'C:\\Temp'")]
    [InlineData("{x:Null}", "{x:Null}")]
    [InlineData("{abc", "'{}{abc'")]
    [InlineData("{0}", "{}{0}")]
    [InlineData("plain text", "plain text")]
    public void ValuesAreQuotedOnlyWhenNeededAndReadBackTheSame(string value, string written)
    {
        Assert.Equal(written, BindingBuilderMarkup.Value(value));
        var parsed = BindingBuilderMarkup.Parse("{Binding Name, ConverterParameter=" + written + "}")!;
        Assert.Equal(value.StartsWith('{') && !BindingBuilderMarkup.IsMarkup(value) ? "{}" + value : value, parsed.ConverterParameter);
    }

    [Theory]
    [InlineData("Hello")]
    [InlineData("")]
    [InlineData("{StaticResource Key}")]
    [InlineData("{TemplateBinding Width}")]
    [InlineData("{}{Binding Name}")]
    [InlineData("{Binding Name")]
    [InlineData("{Binding Name} tail")]
    [InlineData("{MultiBinding}")]
    public void TextThatIsNotOneBindingIsNotRead(string text) => Assert.Null(BindingBuilderMarkup.Parse(text));

    [Fact]
    public void NestedRelativeSourceSurvivesAndReadsAsTheFormEditsIt()
    {
        const string text = "{Binding Tag, RelativeSource={RelativeSource Mode=FindAncestor, AncestorType={x:Type local:Card}, AncestorLevel=2}}";
        var markup = BindingBuilderMarkup.Parse(text)!;
        Assert.Equal(text, markup.Write());
        Assert.Equal("{RelativeSource Mode=FindAncestor, AncestorType={x:Type local:Card}, AncestorLevel=2}", markup.RelativeSource);

        var relative = BindingBuilderRelativeSource.Parse(markup.RelativeSource)!;
        Assert.Equal(new BindingBuilderRelativeSource(BindingBuilderRelativeMode.FindAncestor, "local:Card", 2), relative);
        Assert.Equal("{RelativeSource AncestorType=local:Card, AncestorLevel=2}", relative.Write());

        Assert.Equal(BindingBuilderRelativeMode.Self, BindingBuilderRelativeSource.Parse("{RelativeSource Self}")!.Mode);
        Assert.Equal(BindingBuilderRelativeMode.TemplatedParent, BindingBuilderRelativeSource.Parse("{RelativeSource Mode=TemplatedParent}")!.Mode);
        Assert.Equal("Window", BindingBuilderRelativeSource.Parse("{RelativeSource FindAncestor, AncestorType={x:Type TypeName=Window}}")!.AncestorType);
        // What the form cannot edit is left for the markup to keep as written.
        Assert.Null(BindingBuilderRelativeSource.Parse("{RelativeSource PreviousData}"));
        Assert.Null(BindingBuilderRelativeSource.Parse("{RelativeSource FindAncestor}"));
        Assert.Null(BindingBuilderRelativeSource.Parse("{RelativeSource Self, AncestorLevel=2}"));
    }

    [Fact]
    public void ResourceKeysAreReadFromStaticResourceOnly()
    {
        Assert.Equal("BoolToVis", BindingBuilderMarkup.StaticResourceKey("{StaticResource BoolToVis}"));
        Assert.Equal("Key", BindingBuilderMarkup.StaticResourceKey("{StaticResource ResourceKey=Key}"));
        Assert.Null(BindingBuilderMarkup.StaticResourceKey("{DynamicResource BoolToVis}"));
        Assert.Null(BindingBuilderMarkup.StaticResourceKey("{x:Static local:Converters.Bool}"));
        Assert.Equal("{StaticResource BoolToVis}", BindingBuilderMarkup.StaticResource("BoolToVis"));
        Assert.Equal("{StaticResource 'My, Key'}", BindingBuilderMarkup.StaticResource("My, Key"));
        Assert.Equal("My, Key", BindingBuilderMarkup.StaticResourceKey("{StaticResource 'My, Key'}"));
    }

    [Fact]
    public void PrefixedResourceAndRelativeSourceAreReadAndWrittenWithTheirPrefix()
    {
        Assert.Equal("Accent", BindingBuilderMarkup.StaticResourceKey("{p:StaticResource Accent}"));
        Assert.Null(BindingBuilderMarkup.StaticResourceKey("{a:b:StaticResource Accent}"));
        Assert.Null(BindingBuilderMarkup.StaticResourceKey("{:StaticResource Accent}"));
        Assert.Equal("{p:StaticResource Accent}", BindingBuilderMarkup.StaticResource("Accent", "p:"));

        Assert.Equal(BindingBuilderRelativeMode.Self, BindingBuilderRelativeSource.Parse("{p:RelativeSource Self}")!.Mode);
        Assert.Equal("{p:RelativeSource Self}", new BindingBuilderRelativeSource(BindingBuilderRelativeMode.Self).Write("p:"));
        Assert.Equal("{p:RelativeSource AncestorType=p:Grid}", new BindingBuilderRelativeSource(BindingBuilderRelativeMode.FindAncestor, "p:Grid").Write("p:"));
        Assert.Equal("{p:Binding Name}", new BindingBuilderMarkup { Name = "p:Binding", Path = "Name" }.Write());
    }
}
