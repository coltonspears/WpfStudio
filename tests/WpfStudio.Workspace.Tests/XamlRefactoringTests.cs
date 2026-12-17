using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;
using Kinds = WpfStudio.Contracts.XamlRefactoringKinds;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// XAML refactorings, pinned as text before and after. The caret is written as <c>|</c>; a selection as <c>[</c> and <c>]</c>.
/// These read markup only, so no project types are given and WPF properties are known by name.
/// </summary>
public sealed class XamlRefactoringTests
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private const string ViewPath = "/work/App/Views/OrderView.xaml";

    // ------------------------------------------------------------------ Extract to resource

    [Fact]
    public void ABrushGoesToNewWindowResourcesAndTheValueBecomesAStaticResource()
    {
        var before = Lines($"""
            <Window {Ns}>
                <Grid>
                    <Button Background="#FF2D2D30|" Content="Save" />
                </Grid>
            </Window>
            """);
        var offer = Offer(before, Kinds.ExtractResource);
        Assert.Equal("ButtonBackgroundBrush", offer.Form!.SuggestedKey);
        Assert.Equal(["element", "root"], offer.Form.Targets!.Select(target => target.Id));
        Assert.Null(offer.Form.Targets![1].DynamicOnlyReason);
        Assert.NotNull(offer.Form.Targets[0].DynamicOnlyReason);

        Assert.Equal(Lines($$"""
            <Window {{Ns}}>
                <Window.Resources>
                    <SolidColorBrush x:Key="ButtonBackgroundBrush" Color="#FF2D2D30" />
                </Window.Resources>
                <Grid>
                    <Button Background="{StaticResource ButtonBackgroundBrush}" Content="Save" />
                </Grid>
            </Window>
            """), Apply(before, Kinds.ExtractResource, new(Key: "ButtonBackgroundBrush", Target: "root")));
    }

    [Fact]
    public void ANumberWithItsTwinsGoesToExistingResourcesWithTheSystemNamespaceAddedInTheAuthorsLayout()
    {
        var before = Lines("""
            <UserControl
                xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <UserControl.Resources>
                    <Style x:Key="Caption" TargetType="TextBlock">
                        <Setter Property="FontSize" Value="13" />
                    </Style>
                </UserControl.Resources>
                <StackPanel>
                    <TextBlock FontSize="13|" Text="One" />
                    <TextBlock FontSize="13" Text="Two" />
                    <TextBlock FontSize="14" Text="Three" />
                </StackPanel>
            </UserControl>
            """);
        var offer = Offer(before, Kinds.ExtractResource);
        Assert.Equal(2, offer.Form!.Targets!.Single(target => target.Id == "root").OtherUses);

        // The Setter in the style uses it too, so the number is declared before that style, never after.
        Assert.Equal(Lines("""
            <UserControl
                xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                xmlns:sys="clr-namespace:System;assembly=mscorlib">
                <UserControl.Resources>
                    <sys:Double x:Key="BodySize">13</sys:Double>
                    <Style x:Key="Caption" TargetType="TextBlock">
                        <Setter Property="FontSize" Value="{StaticResource BodySize}" />
                    </Style>
                </UserControl.Resources>
                <StackPanel>
                    <TextBlock FontSize="{StaticResource BodySize}" Text="One" />
                    <TextBlock FontSize="{StaticResource BodySize}" Text="Two" />
                    <TextBlock FontSize="14" Text="Three" />
                </StackPanel>
            </UserControl>
            """), Apply(before, Kinds.ExtractResource, new(Key: "BodySize", Target: "root", ReplaceAll: true)));
    }

    [Fact]
    public void ResourcesWrittenAfterTheContentForceDynamicResourceAndSayWhy()
    {
        var before = Lines($"""
            <Window {Ns}>
                <Border Padding="8,4|" />
                <Window.Resources>
                    <SolidColorBrush x:Key="Accent" Color="Red" />
                </Window.Resources>
            </Window>
            """);
        var root = Offer(before, Kinds.ExtractResource).Form!.Targets!.Single(target => target.Id == "root");
        Assert.Contains("DynamicResource", root.DynamicOnlyReason);
        Assert.Equal(["Accent"], root.Keys);

        var result = Result(before, Kinds.ExtractResource, new(Key: "CardPadding", Target: "root"));
        Assert.Equal(Lines($$"""
            <Window {{Ns}}>
                <Border Padding="{DynamicResource CardPadding}" />
                <Window.Resources>
                    <SolidColorBrush x:Key="Accent" Color="Red" />
                    <Thickness x:Key="CardPadding">8,4</Thickness>
                </Window.Resources>
            </Window>
            """), Applied(before, result, ViewPath));
        Assert.Contains(result.Edit!.Warnings, warning => warning.Contains("DynamicResource", StringComparison.Ordinal));
    }

    [Fact]
    public void AKeyThatIsTakenOrMalformedIsRefused()
    {
        var before = $"<Window {Ns}><Window.Resources><SolidColorBrush x:Key=\"Accent\" Color=\"Red\" /></Window.Resources><Button Foreground=\"Blue|\" /></Window>";
        Assert.Contains("already has", Result(before, Kinds.ExtractResource, new(Key: "Accent", Target: "root")).Error);
        Assert.Contains("starts with a letter", Result(before, Kinds.ExtractResource, new(Key: "1 bad", Target: "root")).Error);
        Assert.Contains("Type a key", Result(before, Kinds.ExtractResource, new(Key: " ", Target: "root")).Error);
    }

    [Fact]
    public void ApplicationAndMergedDictionariesAreTargetsInTheirOwnFiles()
    {
        var app = Lines($"""
            <Application {Ns} StartupUri="MainWindow.xaml">
                <Application.Resources>
                    <ResourceDictionary>
                        <ResourceDictionary.MergedDictionaries>
                            <ResourceDictionary Source="Themes/Colors.xaml" />
                        </ResourceDictionary.MergedDictionaries>
                    </ResourceDictionary>
                </Application.Resources>
            </Application>
            """);
        var colors = "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\r\n\txmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\r\n\t<Color x:Key=\"Ink\">Black</Color>\r\n</ResourceDictionary>\r\n";
        XamlResourceFile[] files = [new("/work/App/App.xaml", app, 3, "App.xaml", true), new("/work/App/Themes/Colors.xaml", colors, 0, "Themes/Colors.xaml (merged into App.xaml)", false)];
        var before = $"<Window {Ns}><TextBlock Text=\"Ready|\" FontSize=\"12\" /></Window>";

        var offer = Offer(before, Kinds.ExtractResource, files);
        Assert.Equal(["element", "root", "app", "file:/work/App/Themes/Colors.xaml"], offer.Form!.Targets!.Select(target => target.Id));
        Assert.Equal(["Ink"], offer.Form.Targets![3].Keys);

        var toApp = Result(before, Kinds.ExtractResource, new(Key: "ReadyText", Target: "app"), files);
        Assert.Equal($"<Window {Ns}><TextBlock Text=\"{{StaticResource ReadyText}}\" FontSize=\"12\" /></Window>", Applied(before, toApp, ViewPath));
        Assert.Equal(Lines($"""
            <Application {Ns} xmlns:sys="clr-namespace:System;assembly=mscorlib" StartupUri="MainWindow.xaml">
                <Application.Resources>
                    <ResourceDictionary>
                        <ResourceDictionary.MergedDictionaries>
                            <ResourceDictionary Source="Themes/Colors.xaml" />
                        </ResourceDictionary.MergedDictionaries>
                        <sys:String x:Key="ReadyText">Ready</sys:String>
                    </ResourceDictionary>
                </Application.Resources>
            </Application>
            """), Applied(app, toApp, "/work/App/App.xaml"));
        Assert.Equal(3, toApp.Edit!.Documents.Single(document => document.Path.EndsWith("App.xaml", StringComparison.Ordinal)).Version);

        var size = before.Replace("Ready|", "Ready", StringComparison.Ordinal).Replace("\"12\"", "\"12|\"", StringComparison.Ordinal);
        var toColors = Result(size, Kinds.ExtractResource, new(Key: "Small", Target: "file:/work/App/Themes/Colors.xaml"), files);
        Assert.Equal("<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\r\n\txmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\r\n\txmlns:sys=\"clr-namespace:System;assembly=mscorlib\">\r\n\t<Color x:Key=\"Ink\">Black</Color>\r\n\t<sys:Double x:Key=\"Small\">12</sys:Double>\r\n</ResourceDictionary>\r\n",
            Applied(colors, toColors, "/work/App/Themes/Colors.xaml"));
    }

    [Fact]
    public void ARelativePathStaysInFilesOfItsOwnFolder()
    {
        var app = $"<Application {Ns}><Application.Resources /></Application>";
        XamlResourceFile[] files = [new("/work/App/App.xaml", app, 3, "App.xaml", true)];
        Assert.Equal(["element", "root"], Offer($"<Window {Ns}><TextBlock FontFamily=\"../Fonts/#Inter|\" /></Window>", Kinds.ExtractResource, files).Form!.Targets!.Select(target => target.Id));
        Assert.Equal(["element", "root", "app"], Offer($"<Window {Ns}><TextBlock FontFamily=\"Segoe UI|\" /></Window>", Kinds.ExtractResource, files).Form!.Targets!.Select(target => target.Id));
        Assert.Equal(["element", "root", "app"], Offer($"<Window {Ns}><TextBlock FontFamily=\"/Shop;component/Fonts/#Inter|\" /></Window>", Kinds.ExtractResource, files).Form!.Targets!.Select(target => target.Id));

        var image = $"<Window {Ns}><StackPanel><|Image Source=\"Images/logo.png\" Stretch=\"None\" /></StackPanel></Window>";
        Assert.Equal("Source=\"Images/logo.png\" is a path relative to this file, and App.xaml (the whole application) is in another folder, where it would point elsewhere. Choose a place in this file, or leave Source out.",
            Result(image, Kinds.ExtractStyle, new(Key: "Logo", Target: "app", Properties: ["Source", "Stretch"]), files).Error);
        Assert.Null(Result(image, Kinds.ExtractStyle, new(Key: "Logo", Target: "app", Properties: ["Stretch"]), files).Error);
        Assert.Null(Result(image, Kinds.ExtractStyle, new(Key: "Logo", Target: "root", Properties: ["Source", "Stretch"]), files).Error);
        var sameFolder = new XamlRefactoringInput("/work/App/MainWindow.xaml", image.Replace("|", "", StringComparison.Ordinal), 7, image.IndexOf('|', StringComparison.Ordinal), 0, 0, files);
        Assert.Null(XamlRefactorings.Apply(sameFolder, Kinds.ExtractStyle, new(Key: "Logo", Target: "app", Properties: ["Source", "Stretch"])).Error);
    }

    [Fact]
    public void AnElementUnderAPropertyElementBecomesAResourceAndThePropertyAnAttribute()
    {
        var before = Lines($"""
            <Window {Ns}>
                <Button Content="Go">
                    <Button.Background>
                        <|LinearGradientBrush EndPoint="0,1">
                            <GradientStop Color="White" />
                            <GradientStop Color="Gray" Offset="1" />
                        </LinearGradientBrush>
                    </Button.Background>
                </Button>
            </Window>
            """);
        Assert.Equal("ButtonBackgroundBrush", Offer(before, Kinds.ExtractResource).Form!.SuggestedKey);
        Assert.Equal(Lines($$"""
            <Window {{Ns}}>
                <Window.Resources>
                    <LinearGradientBrush x:Key="ButtonBackgroundBrush" EndPoint="0,1">
                        <GradientStop Color="White" />
                        <GradientStop Color="Gray" Offset="1" />
                    </LinearGradientBrush>
                </Window.Resources>
                <Button Content="Go" Background="{StaticResource ButtonBackgroundBrush}">
                </Button>
            </Window>
            """), Apply(before, Kinds.ExtractResource, new(Key: "ButtonBackgroundBrush", Target: "root")));
    }

    [Theory]
    [InlineData("<Button Content=\"{Binding Title|}\" />")]
    [InlineData("<Button x:Name=\"Sa|ve\" />")]
    [InlineData("<Button Grid.Row=\"1|\" />")]
    [InlineData("<Button Width=\"Au|to\" />")]
    [InlineData("<Button Background=\"Linear|Gradient\" />")]
    [InlineData("<Button Click=\"On|Save\" />")]
    public void LiteralsWithoutAResourceSpellingAreNotOffered(string button) =>
        Assert.DoesNotContain(Offers($"<Window {Ns}><Grid>{button}</Grid></Window>"), offer => offer.Kind == Kinds.ExtractResource);

    // ------------------------------------------------------------------ Extract to style

    [Fact]
    public void AStyleTakesTheTickedAttributesAndTheMatchingSiblings()
    {
        var before = "<Window " + Ns + ">\r\n\t<StackPanel>\r\n\t\t<|Button Margin=\"4\"\r\n\t\t\tBackground=\"Navy\"\r\n\t\t\tForeground=\"White\"\r\n\t\t\tContent=\"One\" />\r\n\t\t<Button Background=\"Navy\" Foreground=\"White\" Content=\"Two\" />\r\n\t\t<Button Background=\"Navy\" Content=\"Three\" />\r\n\t</StackPanel>\r\n</Window>\r\n";
        var offer = Offer(before, Kinds.ExtractStyle);
        Assert.Equal("ButtonStyle", offer.Form!.SuggestedKey);
        Assert.Equal([("Margin", false), ("Background", true), ("Foreground", true), ("Content", false)], offer.Form.Setters!.Select(setter => (setter.Property, setter.Selected)));
        Assert.Equal(1, XamlStyleSiblings.Count(offer.Form.Siblings, ["Background=Navy", "Foreground=White"], offer.Form.BasedOn));

        Assert.Equal("<Window " + Ns + ">\r\n\t<Window.Resources>\r\n\t\t<Style x:Key=\"Primary\" TargetType=\"Button\">\r\n\t\t\t<Setter Property=\"Background\" Value=\"Navy\" />\r\n\t\t\t<Setter Property=\"Foreground\" Value=\"White\" />\r\n\t\t</Style>\r\n\t</Window.Resources>\r\n\t<StackPanel>\r\n\t\t<Button Margin=\"4\"\r\n\t\t\tStyle=\"{StaticResource Primary}\"\r\n\t\t\tContent=\"One\" />\r\n\t\t<Button Style=\"{StaticResource Primary}\" Content=\"Two\" />\r\n\t\t<Button Background=\"Navy\" Content=\"Three\" />\r\n\t</StackPanel>\r\n</Window>\r\n",
            Apply(before, Kinds.ExtractStyle, new(Key: "Primary", Target: "root", Properties: ["Background", "Foreground"], ApplyToSiblings: true)));
    }

    [Fact]
    public void AnImplicitStyleRemovesTheValuesAndAnExistingStyleBecomesItsBase()
    {
        var before = $"<Window {Ns}><Window.Resources><Style x:Key=\"Base\" TargetType=\"Button\" /></Window.Resources><StackPanel><|Button Style=\"{{StaticResource Base}}\" FontSize=\"14\" /></StackPanel></Window>";
        Assert.Contains("own Style", Result(before, Kinds.ExtractStyle, new(Key: "", Target: "root", Properties: ["FontSize"])).Error);
        Assert.Equal($"<Window {Ns}><Window.Resources><Style x:Key=\"Base\" TargetType=\"Button\" />\n    <Style x:Key=\"Big\" TargetType=\"Button\" BasedOn=\"{{StaticResource Base}}\">\n        <Setter Property=\"FontSize\" Value=\"14\" />\n    </Style></Window.Resources><StackPanel><Button Style=\"{{StaticResource Big}}\" /></StackPanel></Window>",
            Apply(before, Kinds.ExtractStyle, new(Key: "Big", Target: "root", Properties: ["FontSize"])));

        var plain = $"<Window {Ns}><StackPanel><|Button FontSize=\"14\" Content=\"A\" /></StackPanel></Window>";
        Assert.Equal($"<Window {Ns}><Window.Resources>\n    <Style TargetType=\"Button\">\n        <Setter Property=\"FontSize\" Value=\"14\" />\n    </Style>\n</Window.Resources><StackPanel><Button Content=\"A\" /></StackPanel></Window>",
            Apply(plain, Kinds.ExtractStyle, new(Key: "", Target: "root", Properties: ["FontSize"])));
    }

    [Fact]
    public void ANewStyleKeepsTheImplicitStyleTheElementHadOrIsRefused()
    {
        var before = $"<Window {Ns}><Window.Resources><Style TargetType=\"Button\"><Setter Property=\"Padding\" Value=\"8\" /></Style></Window.Resources><StackPanel><|Button Background=\"Red\" /></StackPanel></Window>";
        Assert.Equal($"<Window {Ns}><Window.Resources><Style TargetType=\"Button\"><Setter Property=\"Padding\" Value=\"8\" /></Style>\n    <Style x:Key=\"Danger\" TargetType=\"Button\" BasedOn=\"{{StaticResource {{x:Type Button}}}}\">\n        <Setter Property=\"Background\" Value=\"Red\" />\n    </Style></Window.Resources><StackPanel><Button Style=\"{{StaticResource Danger}}\" /></StackPanel></Window>",
            Apply(before, Kinds.ExtractStyle, new(Key: "Danger", Target: "root", Properties: ["Background"])));

        var nearer = $"<Window {Ns}><StackPanel><StackPanel.Resources><Style TargetType=\"Button\" /></StackPanel.Resources><|Button Background=\"Red\" /></StackPanel></Window>";
        Assert.Equal("This Button takes the implicit Button style from the StackPanel's resources, which Window.Resources in this file cannot see, so a style there could not keep it. Choose a place nearer the Button.",
            Result(nearer, Kinds.ExtractStyle, new(Key: "Danger", Target: "root", Properties: ["Background"])).Error);

        var app = $"<Application {Ns}><Application.Resources><Style TargetType=\"Button\" /></Application.Resources></Application>";
        XamlResourceFile[] files = [new("/work/App/App.xaml", app, 3, "App.xaml", true)];
        var plain = $"<Window {Ns}><StackPanel><|Button FontSize=\"14\" Content=\"A\" /></StackPanel></Window>";
        Assert.Equal($"<Window {Ns}><Window.Resources>\n    <Style TargetType=\"Button\" BasedOn=\"{{StaticResource {{x:Type Button}}}}\">\n        <Setter Property=\"FontSize\" Value=\"14\" />\n    </Style>\n</Window.Resources><StackPanel><Button Content=\"A\" /></StackPanel></Window>",
            Applied(plain, Result(plain, Kinds.ExtractStyle, new(Key: "", Target: "root", Properties: ["FontSize"]), files), ViewPath));
    }

    [Fact]
    public void AStyleStaysWhereTheResourcesItsValuesUseCanBeSeen()
    {
        var before = $"<Window {Ns}><Grid><Grid.Resources><SolidColorBrush x:Key=\"Panel\" Color=\"Red\" /></Grid.Resources><|Button Background=\"{{StaticResource Panel}}\" FontSize=\"14\" /></Grid></Window>";
        var refused = Result(before, Kinds.ExtractStyle, new(Key: "Card", Target: "root", Properties: ["Background", "FontSize"])).Error;
        Assert.Equal("Background uses the resource 'Panel' from the Grid's resources, which Window.Resources in this file cannot see. Choose a place nearer the Button, or leave Background out.", refused);
        Assert.Equal($"<Window {Ns}><Window.Resources>\n    <Style x:Key=\"Card\" TargetType=\"Button\">\n        <Setter Property=\"FontSize\" Value=\"14\" />\n    </Style>\n</Window.Resources><Grid><Grid.Resources><SolidColorBrush x:Key=\"Panel\" Color=\"Red\" /></Grid.Resources><Button Background=\"{{StaticResource Panel}}\" Style=\"{{StaticResource Card}}\" /></Grid></Window>",
            Apply(before, Kinds.ExtractStyle, new(Key: "Card", Target: "root", Properties: ["FontSize"])));
        Assert.Equal($"<Window {Ns}><Grid><Grid.Resources><SolidColorBrush x:Key=\"Panel\" Color=\"Red\" /></Grid.Resources><Button Style=\"{{DynamicResource Card}}\" FontSize=\"14\"><Button.Resources>\n    <Style x:Key=\"Card\" TargetType=\"Button\">\n        <Setter Property=\"Background\" Value=\"{{StaticResource Panel}}\" />\n    </Style>\n</Button.Resources></Button></Grid></Window>",
            Apply(before, Kinds.ExtractStyle, new(Key: "Card", Target: "element", Properties: ["Background"])));
    }

    // ------------------------------------------------------------------ Wrap and unwrap

    [Fact]
    public void WrappingMovesWhereTheElementSitsToTheWrapperAndIndentsIt()
    {
        var before = Lines($$"""
            <Grid {{Ns}}>
                <!-- the list -->
                <|ListBox Grid.Row="1"
                         Margin="8"
                         ItemsSource="{Binding Items}">
                    <ListBox.ItemTemplate>
                        <DataTemplate><TextBlock /></DataTemplate>
                    </ListBox.ItemTemplate>
                </ListBox>
            </Grid>
            """);
        Assert.Equal(XamlRefactorings.SingleChildContainers, Offer(before, Kinds.Wrap).Form!.Choices);
        Assert.Equal(Lines($$"""
            <Grid {{Ns}}>
                <!-- the list -->
                <Border Grid.Row="1" Margin="8">
                    <ListBox
                             ItemsSource="{Binding Items}">
                        <ListBox.ItemTemplate>
                            <DataTemplate><TextBlock /></DataTemplate>
                        </ListBox.ItemTemplate>
                    </ListBox>
                </Border>
            </Grid>
            """), Apply(before, Kinds.Wrap, new(Container: "Border")));
    }

    [Fact]
    public void SelectedNeighboursAreWrappedInOnePanelAndUnwrappingASingleChildPutsItBack()
    {
        var before = "<Grid " + Ns + ">\r\n\t[<TextBlock Grid.Row=\"2\" Text=\"A\" />\r\n\t<!-- between -->\r\n\t<TextBlock Grid.Row=\"2\" Text=\"B\" />]\r\n</Grid>";
        Assert.Equal(XamlRefactorings.PanelContainers, Offer(before, Kinds.Wrap).Form!.Choices);
        Assert.Equal("<Grid " + Ns + ">\r\n\t<StackPanel Grid.Row=\"2\">\r\n\t\t<TextBlock Text=\"A\" />\r\n\t\t<!-- between -->\r\n\t\t<TextBlock Text=\"B\" />\r\n\t</StackPanel>\r\n</Grid>",
            Apply(before, Kinds.Wrap, new(Container: "StackPanel")));

        var wrapped = "<Grid " + Ns + ">\r\n\t<|Border Grid.Row=\"2\" Margin=\"4\" Background=\"Red\">\r\n\t\t<TextBlock Margin=\"2\"\r\n\t\t\tText=\"A\" />\r\n\t</Border>\r\n</Grid>";
        var result = Result(wrapped, Kinds.RemoveWrapper, new());
        Assert.Equal("<Grid " + Ns + ">\r\n\t<TextBlock Margin=\"2\"\r\n\t\tText=\"A\"\r\n\t\tGrid.Row=\"2\" />\r\n</Grid>", Applied(wrapped, result, ViewPath));
        Assert.Contains(result.Edit!.Warnings, warning => warning.Contains("Background", StringComparison.Ordinal));
        Assert.Contains(result.Edit.Warnings, warning => warning.Contains("keeps its own Margin", StringComparison.Ordinal));
    }

    [Fact]
    public void WrappingRefusesAnUndeclaredPrefixAndIsNotOfferedForTheRootOrABrush()
    {
        var before = $"<Grid {Ns}><|Button /></Grid>";
        Assert.Contains("xmlns:local", Result(before, Kinds.Wrap, new(Container: "local:Card")).Error);
        Assert.Equal($"<Grid {Ns}><Viewbox><Button /></Viewbox></Grid>", Apply(before, Kinds.Wrap, new(Container: "Viewbox")));
        Assert.DoesNotContain(Offers($"<|Grid {Ns}><Button /></Grid>"), offer => offer.Kind == Kinds.Wrap);
        Assert.DoesNotContain(Offers($"<Grid {Ns}><Button><Button.Background><|SolidColorBrush /></Button.Background></Button></Grid>"), offer => offer.Kind == Kinds.Wrap);
    }

    // ------------------------------------------------------------------ Conversions

    [Fact]
    public void AnAttributeBecomesAPropertyElementAndBack()
    {
        var before = Lines($"""
            <Window {Ns}>
                <Button Background="Red|" Content="Go" />
            </Window>
            """);
        var element = Apply(before, Kinds.ToPropertyElement, new());
        Assert.Equal(Lines($"""
            <Window {Ns}>
                <Button Content="Go">
                    <Button.Background>Red</Button.Background>
                </Button>
            </Window>
            """), element);
        var back = Apply(element.Replace("<Button.Background>", "<|Button.Background>", StringComparison.Ordinal), Kinds.ToAttribute, new());
        Assert.Equal(Lines($"""
            <Window {Ns}>
                <Button Content="Go" Background="Red">
                </Button>
            </Window>
            """), back);
    }

    [Fact]
    public void AnEscapedLiteralLosesItsEscapeAsElementTextAndGetsItBackAsAnAttribute()
    {
        var before = Lines($$"""
            <Window {{Ns}}>
                <TextBlock Text="{}{name} &amp; more|" />
            </Window>
            """);
        var element = Apply(before, Kinds.ToPropertyElement, new());
        Assert.Equal(Lines($$"""
            <Window {{Ns}}>
                <TextBlock>
                    <TextBlock.Text>{name} &amp; more</TextBlock.Text>
                </TextBlock>
            </Window>
            """), element);
        Assert.Equal(Lines($$"""
            <Window {{Ns}}>
                <TextBlock Text="{}{name} &amp; more">
                </TextBlock>
            </Window>
            """), Apply(element.Replace("<TextBlock.Text>", "<|TextBlock.Text>", StringComparison.Ordinal), Kinds.ToAttribute, new()));
    }

    [Theory]
    [InlineData("Total: ")]
    [InlineData(" ")]
    [InlineData("a  b")]
    [InlineData("a&#10;b")]
    [InlineData("a&#9;b")]
    [InlineData("{} x")]
    public void TextWhoseSpacesElementContentWouldChangeStaysAnAttribute(string value)
    {
        var offers = Offers($"<Window {Ns}><TextBlock><Run Text=\"{value}|\" /></TextBlock></Window>");
        Assert.DoesNotContain(offers, offer => offer.Kind is Kinds.ExtractResource or Kinds.ToPropertyElement);
    }

    [Theory]
    [InlineData("a   b")]
    [InlineData("a\tb")]
    [InlineData("a&#32; b")]
    public void ElementTextWhoseSpacesWPFWouldCollapseStaysAnElement(string content) =>
        Assert.DoesNotContain(Offers($"<Window {Ns}><TextBlock><|TextBlock.Text>{content}</TextBlock.Text></TextBlock></Window>"), offer => offer.Kind == Kinds.ToAttribute);

    [Theory]
    [InlineData("<Button><|Button.Background><!-- brand colour --><SolidColorBrush Color=\"Red\" /></Button.Background></Button>", Kinds.ToAttribute)]
    [InlineData("<Button><|Button.Background><SolidColorBrush Color=\"Red\"><!-- brand colour --></SolidColorBrush></Button.Background></Button>", Kinds.ToAttribute)]
    [InlineData("<StackPanel><|Grid><!-- explains layout --><TextBlock /></Grid></StackPanel>", Kinds.RemoveWrapper)]
    [InlineData("<StackPanel><|Grid><TextBlock /><!-- explains layout --></Grid></StackPanel>", Kinds.RemoveWrapper)]
    [InlineData("<|Grid><Grid.RowDefinitions><!-- header --><RowDefinition Height=\"Auto\" /></Grid.RowDefinitions><TextBlock /></Grid>", Kinds.GridToStackPanel)]
    [InlineData("<Button><Button.Background><!-- brand colour --><|LinearGradientBrush /></Button.Background></Button>", Kinds.ExtractResource)]
    public void NothingIsOfferedThatWouldDropAComment(string markup, string kind) =>
        Assert.DoesNotContain(Offers($"<Window {Ns}>{markup}</Window>"), offer => offer.Kind == kind);

    [Theory]
    [InlineData("<StackPanel><|TextBlock xml:space=\"preserve\">first\n        second</TextBlock></StackPanel>", Kinds.Wrap)]
    [InlineData("<TextBlock>a<|Run xml:space=\"preserve\"> </Run>b</TextBlock>", Kinds.CollapseElement)]
    [InlineData("<StackPanel xml:space=\"preserve\"><|Border><TextBlock /></Border></StackPanel>", Kinds.RemoveWrapper)]
    [InlineData("<StackPanel xml:space=\"preserve\"><|Border><TextBlock /></Border></StackPanel>", Kinds.Wrap)]
    [InlineData("<StackPanel><|Border xml:lang=\"de-DE\"><TextBlock Text=\"{Binding Price, StringFormat=C}\" /></Border></StackPanel>", Kinds.RemoveWrapper)]
    public void NothingIsOfferedThatWouldChangePreservedSpaceOrDropXmlAttributes(string markup, string kind)
    {
        var before = $"<Window {Ns}>{markup}</Window>";
        Assert.DoesNotContain(Offers(before), offer => offer.Kind == kind);
        Assert.NotNull(Result(before, kind, new(Container: "Border")).Error);
    }

    [Fact]
    public void ABindingBecomesABindingElementAndBack()
    {
        var before = $"<Window {Ns}><TextBox Text=\"{{Binding Name|, Mode=TwoWay, StringFormat='{{}}{{0:N}}, more'}}\"></TextBox></Window>";
        var element = Apply(before, Kinds.ToPropertyElement, new());
        Assert.Equal($"<Window {Ns}><TextBox><TextBox.Text>\n    <Binding Path=\"Name\" Mode=\"TwoWay\" StringFormat=\"{{}}{{0:N}}, more\" />\n</TextBox.Text></TextBox></Window>", element);
        Assert.Equal($"<Window {Ns}><TextBox Text=\"{{Binding Name, Mode=TwoWay, StringFormat='{{}}{{0:N}}, more'}}\"></TextBox></Window>",
            Apply(element.Replace("<TextBox.Text>", "<|TextBox.Text>", StringComparison.Ordinal), Kinds.ToAttribute, new()));
    }

    [Fact]
    public void ElementsOpenAndCloseOnlyWhenNothingIsInside()
    {
        Assert.Equal($"<Grid {Ns}><Button Content=\"A\"></Button></Grid>", Apply($"<Grid {Ns}><|Button Content=\"A\" /></Grid>", Kinds.ExpandElement, new()));
        Assert.Equal($"<Grid {Ns}><Button Content=\"A\" /></Grid>", Apply($"<Grid {Ns}><|Button Content=\"A\">\n  </Button></Grid>", Kinds.CollapseElement, new()));
        Assert.DoesNotContain(Offers($"<Grid {Ns}><|Button><!-- keep --></Button></Grid>"), offer => offer.Kind == Kinds.CollapseElement);
    }

    [Fact]
    public void AStackPanelBecomesAGridOfAutoRowsAndBack()
    {
        var before = Lines($"""
            <Window {Ns}>
                <|StackPanel Orientation="Horizontal" Margin="4">
                    <TextBlock Text="Name" />
                    <TextBox Grid.Column="5" />
                </StackPanel>
            </Window>
            """);
        var grid = Apply(before, Kinds.StackPanelToGrid, new());
        Assert.Equal(Lines($"""
            <Window {Ns}>
                <Grid Margin="4">
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="Auto" />
                        <ColumnDefinition Width="Auto" />
                    </Grid.ColumnDefinitions>
                    <TextBlock Grid.Column="0" Text="Name" />
                    <TextBox Grid.Column="1" />
                </Grid>
            </Window>
            """), grid);
        Assert.Equal(Lines($"""
            <Window {Ns}>
                <StackPanel Orientation="Horizontal" Margin="4">
                    <TextBlock Text="Name" />
                    <TextBox />
                </StackPanel>
            </Window>
            """), Apply(grid.Replace("<Grid Margin", "<|Grid Margin", StringComparison.Ordinal), Kinds.GridToStackPanel, new()));
        Assert.DoesNotContain(Offers($"<Window {Ns}><|Grid><Grid.RowDefinitions><RowDefinition Height=\"*\" /></Grid.RowDefinitions><Button /></Grid></Window>"),
            offer => offer.Kind == Kinds.GridToStackPanel);
    }

    [Fact]
    public void BindingOptionsAreSetReplacedAndRemoved()
    {
        var before = $"<Window {Ns}><TextBox Text='{{Binding Name|, FallbackValue=none, Mode=OneWay}}' /></Window>";
        var offer = Offer(before, Kinds.BindingOptions);
        Assert.Equal(("OneWay", null, "none"), (offer.Form!.Mode, offer.Form.UpdateSourceTrigger, offer.Form.FallbackValue));
        Assert.Equal($"<Window {Ns}><TextBox Text='{{Binding Name, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}}' /></Window>",
            Apply(before, Kinds.BindingOptions, new(Mode: "TwoWay", UpdateSourceTrigger: "PropertyChanged", FallbackValue: "")));
        Assert.Equal($"<Window {Ns}><TextBox Text='{{Binding Name, FallbackValue=&apos;no name&apos;}}' /></Window>",
            Apply(before, Kinds.BindingOptions, new(Mode: "Default", FallbackValue: "no name")));
        Assert.Equal($"<Window {Ns}><TextBox Text=\"{{Binding Mode=OneTime}}\" /></Window>",
            Apply($"<Window {Ns}><TextBox Text=\"{{Binding|}}\" /></Window>", Kinds.BindingOptions, new(Mode: "OneTime")));
        Assert.Contains("not a binding mode", Result(before, Kinds.BindingOptions, new(Mode: "Sideways")).Error);
    }

    [Fact]
    public void RemovedBindingOptionsTakeOneSeparatorEachAndAddedOnesFollowWhatRemains()
    {
        Assert.Equal($"<Window {Ns}><TextBox Text=\"{{Binding}}\" /></Window>",
            Apply($"<Window {Ns}><TextBox Text=\"{{Binding Mode=TwoWay|, UpdateSourceTrigger=PropertyChanged}}\" /></Window>", Kinds.BindingOptions, new(Mode: "Default", UpdateSourceTrigger: "Default")));
        Assert.Equal($"<Window {Ns}><TextBox Text=\"{{Binding UpdateSourceTrigger=PropertyChanged}}\" /></Window>",
            Apply($"<Window {Ns}><TextBox Text=\"{{Binding Mode=TwoWay|}}\" /></Window>", Kinds.BindingOptions, new(Mode: "Default", UpdateSourceTrigger: "PropertyChanged")));
        Assert.Equal($"<Window {Ns}><TextBox Text=\"{{Binding Name,Converter={{StaticResource Upper}}}}\" /></Window>",
            Apply($"<Window {Ns}><TextBox Text=\"{{Binding Name|,Mode=TwoWay,Converter={{StaticResource Upper}},FallbackValue=x}}\" /></Window>", Kinds.BindingOptions, new(Mode: "Default")));
    }

    [Fact]
    public void NothingIsOfferedInMarkupThatIsNotWellFormed() =>
        Assert.Empty(Offers($"<Window {Ns}><Button Background=\"Red|\" </Window>"));

    // ------------------------------------------------------------------ Helpers

    private static string Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static (string Text, int Caret, int Start, int Length) Parse(string marked)
    {
        int open = marked.IndexOf('['), close = marked.IndexOf(']');
        if (open >= 0 && close > open && !marked.Contains('|'))
        {
            var text = marked.Remove(close, 1).Remove(open, 1);
            return (text, open, open, close - open - 1);
        }
        int caret = marked.IndexOf('|');
        return (marked.Remove(caret, 1), caret, 0, 0);
    }

    private static XamlRefactoringInput Input(string marked, IReadOnlyList<XamlResourceFile>? files)
    {
        var (text, caret, start, length) = Parse(marked);
        return new XamlRefactoringInput(ViewPath, text, 7, caret, start, length, files);
    }

    private static IReadOnlyList<XamlRefactoringOffer> Offers(string marked, IReadOnlyList<XamlResourceFile>? files = null) =>
        XamlRefactorings.Offers(Input(marked, files));

    private static XamlRefactoringOffer Offer(string marked, string kind, IReadOnlyList<XamlResourceFile>? files = null) =>
        Assert.Single(Offers(marked, files), offer => offer.Kind == kind);

    private static XamlRefactoringResult Result(string marked, string kind, XamlRefactoringChoices choices, IReadOnlyList<XamlResourceFile>? files = null) =>
        XamlRefactorings.Apply(Input(marked, files), kind, choices);

    private static string Apply(string marked, string kind, XamlRefactoringChoices choices)
    {
        var result = Result(marked, kind, choices);
        Assert.True(result.Error is null, result.Error);
        return Applied(Parse(marked).Text, result, ViewPath);
    }

    private static string Applied(string text, XamlRefactoringResult result, string path)
    {
        Assert.True(result.Error is null, result.Error);
        if (text.Contains('|')) text = Parse(text).Text;
        var document = Assert.Single(result.Edit!.Documents, document => document.Path == path);
        Assert.NotNull(document.ExpectedTextHash);
        return XamlRefactorings.ApplyEdits(text, document.Edits);
    }
}
