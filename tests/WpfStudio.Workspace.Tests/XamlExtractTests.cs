using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Extract to UserControl, pinned as text: the new files, the edit to the view, and what stops or endangers the extraction. The caret is
/// written as <c>|</c>, a selection as <c>«</c> and <c>»</c>. The views read as markup only, so no project types are given.
/// </summary>
public sealed class XamlExtractTests
{
    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private const string Language = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string Views = Path.GetFullPath("/work/App/Views");
    private static readonly string Controls = Path.GetFullPath("/work/App/Controls");
    private static readonly string ViewPath = Path.Combine(Views, "OrderView.xaml");
    private static readonly XamlExtractFolder ViewsFolder = new(Views, "Views", "Demo.Views", ["OrderViewModel"], ["OrderView", "Existing"]);
    private static readonly XamlExtractFolder ControlsFolder = new(Controls, "Controls", "Demo.Controls", ["Taken"], ["Card"]);

    private const string FileScopedCode = """
        using System.Windows.Controls;

        namespace Demo.Views;

        public partial class OrderView : UserControl
        {
            public OrderView() => InitializeComponent();
        }
        """;

    /// <summary>A view whose root declares the usual namespaces, with <paramref name="body"/> inside it, indented four spaces.</summary>
    private static string View(string body, string namespaces = "") => Lines($"""
        <UserControl x:Class="Demo.Views.OrderView"
            xmlns="{Presentation}"
            xmlns:x="{Language}"{namespaces}>
        {Indent(body)}
        </UserControl>
        """);

    private static string Indent(string body) => string.Join("\n", Lines(body).Split('\n').Select(line => line.Length == 0 ? line : "    " + line));
    private static string Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static XamlExtractInput Input(string marked, string? code = FileScopedCode, XamlExtractProjectFile? project = null)
    {
        int selectionStart = 0, selectionLength = 0, caret;
        int open = marked.IndexOf('«');
        if (open >= 0)
        {
            marked = marked.Remove(open, 1);
            int close = marked.IndexOf('»');
            marked = marked.Remove(close, 1);
            selectionStart = open;
            selectionLength = close - open;
            caret = close;
        }
        else
        {
            caret = marked.IndexOf('|');
            Assert.True(caret >= 0, "The test text has no caret.");
            marked = marked.Remove(caret, 1);
        }
        return new(ViewPath, marked, 7, caret, [ViewsFolder, ControlsFolder], selectionStart, selectionLength,
            code is null ? null : ViewPath + ".cs", code is null ? null : Lines(code), project, "App");
    }

    private sealed record Output(string Xaml, string Code, string View, string? Project, IReadOnlyList<string> Warnings, WorkspaceEditResult Edit, SourceLocation? Open);

    private static Output Extract(XamlExtractInput input, string name = "OrderListView", string? folder = null, bool copy = true)
    {
        var result = XamlExtractPlanner.Extract(input, name, folder ?? Views, copy);
        Assert.True(result.Error is null, result.Error);
        var documents = result.Edit!.Documents;
        string Created(string path) => Assert.Single(documents, document => document.Create && document.Path == path).Edits.Single().NewText;
        var xamlPath = Path.Combine(folder ?? Views, name + ".xaml");
        var view = Assert.Single(documents, document => document.Path == input.Path);
        Assert.Equal(input.Version, view.Version);
        var project = documents.SingleOrDefault(document => document.Path.EndsWith(".csproj", StringComparison.Ordinal));
        return new(Created(xamlPath), Created(xamlPath + ".cs"), XamlRefactorings.ApplyEdits(input.Text, view.Edits),
            project is null ? null : XamlRefactorings.ApplyEdits(input.ProjectFile!.Text, project.Edits), result.Edit.Warnings, result.Edit, result.Open);
    }

    private static XamlExtractPlan Plan(XamlExtractInput input)
    {
        var plan = XamlExtractPlanner.Plan(input);
        Assert.True(plan.Error is null, plan.Error);
        return plan;
    }

    private static IReadOnlyList<XamlExtractProblem> Stops(XamlExtractInput input) => [.. Plan(input).Problems!.Where(problem => problem.Stops)];
    private static IReadOnlyList<XamlExtractProblem> Warnings(XamlExtractInput input) => [.. Plan(input).Problems!.Where(problem => !problem.Stops)];

    // ------------------------------------------------------------------ The new files and the edit, for a simple element

    [Fact]
    public void ASimpleElementBecomesAControlWithItsPlacementLeftOnTheNewTag()
    {
        var input = Input(View("""
            <Grid>
                <StackPanel| x:Name="orderList" Grid.Row="1" Orientation="Vertical" Margin="8">
                    <TextBlock Text="{Binding Title}" />
                    <Button Content="Save" Command="{Binding SaveCommand}" />
                </StackPanel>
            </Grid>
            """, "\n    xmlns:local=\"clr-namespace:Demo.Views\""));
        var plan = Plan(input);
        Assert.Equal("StackPanel", plan.Element);
        Assert.Equal(6, plan.Line);
        Assert.Equal("OrderListView", plan.SuggestedName);
        Assert.Empty(plan.Problems!);
        Assert.Empty(plan.Resources!);
        Assert.Equal("local", plan.Folders![0].Prefix);
        Assert.False(plan.Folders[0].AddsPrefix);

        var output = Extract(input);
        Assert.Equal(Lines($"""
            <UserControl x:Class="Demo.Views.OrderListView"
                xmlns="{Presentation}"
                xmlns:x="{Language}">
                <StackPanel Orientation="Vertical">
                    <TextBlock Text="{"{Binding Title}"}" />
                    <Button Content="Save" Command="{"{Binding SaveCommand}"}" />
                </StackPanel>
            </UserControl>

            """), output.Xaml);
        Assert.Equal(Lines("""
            using System.Windows.Controls;

            namespace Demo.Views;

            public partial class OrderListView : UserControl
            {
                public OrderListView()
                {
                    InitializeComponent();
                }
            }

            """), output.Code);
        Assert.Equal(View("""
            <Grid>
                <local:OrderListView x:Name="orderList" Grid.Row="1" Margin="8" />
            </Grid>
            """, "\n    xmlns:local=\"clr-namespace:Demo.Views\""), output.View);
        Assert.Null(output.Project);
        Assert.Empty(output.Warnings);
        Assert.Equal(Path.Combine(Views, "OrderListView.xaml"), output.Open!.Path);
    }

    [Fact]
    public void TheNewFilesAreCreatedAndTheViewIsEditedAgainstItsSnapshot()
    {
        var input = Input(View("<Grid>\n    <Border| />\n</Grid>"));
        var edit = Extract(input, "PanelView").Edit;
        Assert.Equal(3, edit.Documents.Count);
        Assert.All(edit.Documents, document => Assert.False(string.IsNullOrEmpty(document.ExpectedTextHash)));
        Assert.Equal([true, true, false], edit.Documents.Select(document => document.Create));
        Assert.Single(edit.Documents[2].Edits);
    }

    [Fact]
    public void ABlockNamespaceInTheViewsCodeBehindGivesTheNewCodeBehindABlockNamespace()
    {
        var code = """
            using System.Windows.Controls;

            namespace Demo.Views
            {
                public partial class OrderView : UserControl
                {
                    public OrderView() { InitializeComponent(); }
                }
            }
            """;
        var output = Extract(Input(View("<Grid>\n    <Border| />\n</Grid>"), code), "PanelView");
        Assert.Equal(Lines("""
            using System.Windows.Controls;

            namespace Demo.Views
            {
                public partial class PanelView : UserControl
                {
                    public PanelView()
                    {
                        InitializeComponent();
                    }
                }
            }

            """), output.Code);
    }

    [Fact]
    public void AViewWithoutCodeBehindGetsABlockNamespaceThatEveryLanguageVersionReads()
    {
        var output = Extract(Input(View("<Grid>\n    <Border| />\n</Grid>"), code: null), "PanelView");
        Assert.StartsWith("using System.Windows.Controls;\n\nnamespace Demo.Views\n{\n    public partial class PanelView : UserControl", output.Code);
    }

    [Fact]
    public void TheCodeBehindFollowsTheIndentationOfTheViewsCodeBehind()
    {
        var code = "namespace Demo.Views;\n\npublic partial class OrderView\n{\n\tpublic OrderView() => InitializeComponent();\n}\n";
        var output = Extract(Input(View("<Grid>\n    <Border| />\n</Grid>"), code), "PanelView");
        Assert.Contains("\n{\n\tpublic PanelView()\n\t{\n\t\tInitializeComponent();\n\t}\n}\n", output.Code);
    }

    [Fact]
    public void TabIndentedMarkupIsMovedWithTabs()
    {
        var text = "<UserControl x:Class=\"Demo.Views.OrderView\"\n\txmlns=\"" + Presentation + "\"\n\txmlns:x=\"" + Language + "\">\n"
            + "\t<Grid>\n\t\t<DockPanel|>\n\t\t\t<TextBlock Text=\"A\" />\n\t\t\t<TextBlock\n\t\t\t\tText=\"B\" />\n\t\t</DockPanel>\n\t</Grid>\n</UserControl>\n";
        var output = Extract(Input(text), "PanelView");
        Assert.Equal("<UserControl x:Class=\"Demo.Views.PanelView\"\n\txmlns=\"" + Presentation + "\"\n\txmlns:x=\"" + Language + "\">\n"
            + "\t<DockPanel>\n\t\t<TextBlock Text=\"A\" />\n\t\t<TextBlock\n\t\t\tText=\"B\" />\n\t</DockPanel>\n</UserControl>\n", output.Xaml);
        Assert.Contains("\t<Grid>\n\t\t<local:PanelView />\n\t</Grid>\n", output.View);
    }

    [Fact]
    public void TwoSpaceIndentationIsKeptAndDeeplyNestedMarkupMovesLeft()
    {
        var text = Lines($"""
            <UserControl x:Class="Demo.Views.OrderView"
              xmlns="{Presentation}"
              xmlns:x="{Language}">
              <Grid>
                <Border>
                  <StackPanel|>
                    <TextBlock Text="A" />
                  </StackPanel>
                </Border>
              </Grid>
            </UserControl>
            """);
        var output = Extract(Input(text), "PanelView");
        Assert.EndsWith("  xmlns:x=\"" + Language + "\">\n  <StackPanel>\n    <TextBlock Text=\"A\" />\n  </StackPanel>\n</UserControl>\n", output.Xaml);
        Assert.StartsWith("<UserControl x:Class=\"Demo.Views.PanelView\"\n  xmlns=", output.Xaml);
    }

    [Fact]
    public void WindowsLineEndsStayWindowsLineEndsInEveryFile()
    {
        var text = View("""
            <Grid>
                <StackPanel|>
                    <TextBlock Text="A" />
                </StackPanel>
            </Grid>
            """).Replace("\n", "\r\n", StringComparison.Ordinal);
        var output = Extract(Input(text) with { CodeBehindText = Lines(FileScopedCode).Replace("\n", "\r\n", StringComparison.Ordinal) }, "PanelView");
        foreach (var file in new[] { output.Xaml, output.Code, output.View })
        {
            Assert.Contains("\r\n", file);
            Assert.DoesNotContain("\n", file.Replace("\r\n", "", StringComparison.Ordinal));
        }
        Assert.Contains("    <StackPanel>\r\n        <TextBlock Text=\"A\" />\r\n    </StackPanel>\r\n</UserControl>\r\n", output.Xaml);
    }

    [Fact]
    public void AttributesKeepTheirOrderQuotesEntitiesAndLines()
    {
        var input = Input(View("""
            <Grid>
                <Button| Content='Save &amp; close'
                        Grid.Column="2"
                        Padding="8,4"
                        ToolTip="{Binding Hint}" />
            </Grid>
            """));
        var output = Extract(input, "SaveView");
        Assert.Contains("    <Button Content='Save &amp; close'\n            Padding=\"8,4\"\n            ToolTip=\"{Binding Hint}\" />\n</UserControl>", output.Xaml);
        Assert.Contains("<local:SaveView Grid.Column=\"2\" />", output.View);
    }

    [Fact]
    public void AnElementThatSharesItsLineIsReplacedInPlace()
    {
        var output = Extract(Input(View("<Grid><Border| Width=\"20\"><TextBlock Text=\"A\" /></Border></Grid>")), "BadgeView");
        Assert.Contains("    <Grid><local:BadgeView Width=\"20\" /></Grid>\n", output.View);
        Assert.Contains("\n    <Border><TextBlock Text=\"A\" /></Border>\n</UserControl>", output.Xaml);
    }

    // ------------------------------------------------------------------ Which element

    [Fact]
    public void ASelectionOfOneWholeElementWithSpaceAroundItIsExtracted()
    {
        var input = Input(View("<Grid>\n«    <Border>\n        <TextBlock />\n    </Border>\n»</Grid>"));
        Assert.Equal("Border", Plan(input).Element);
        Assert.Contains("<local:BorderView />", Extract(input, "BorderView").View);
    }

    [Theory]
    [InlineData("<Grid>\n    «<Border />\n    <Border />»\n</Grid>")]
    [InlineData("<Grid>\n    <Border «Width=\"2\" />»\n</Grid>")]
    [InlineData("<Grid>\n    «<Border>\n        <TextBlock />»\n    </Border>\n</Grid>")]
    public void ASelectionThatIsNotOneWholeElementOpensNothing(string body)
    {
        var plan = XamlExtractPlanner.Plan(Input(View(body)));
        Assert.Equal("Select one whole element, from its start tag to the end of its closing tag, to extract it.", plan.Error);
        Assert.NotNull(XamlExtractPlanner.Extract(Input(View(body)), "XView", Views, true).Error);
    }

    [Fact]
    public void TheCaretInTheClosingTagOrTheIndentationMeansThatElement()
    {
        Assert.Equal("StackPanel", Plan(Input(View("<Grid>\n    <StackPanel>\n        <TextBlock />\n    </StackPa|nel>\n</Grid>"))).Element);
        Assert.Equal("TextBlock", Plan(Input(View("<Grid>\n    <StackPanel>\n  |      <TextBlock />\n    </StackPanel>\n</Grid>"))).Element);
    }

    [Theory]
    [InlineData("<Grid>\n    <Grid.Row|Definitions>\n        <RowDefinition />\n    </Grid.RowDefinitions>\n</Grid>", "sets a property of its parent")]
    [InlineData("<Grid>\n    <Grid.RowDefinitions>\n        <RowDefin|ition />\n    </Grid.RowDefinitions>\n</Grid>", "only an element that is laid out on screen")]
    [InlineData("<Grid>\n    <Grid.Resources>\n        <Border| x:Key=\"Frame\" />\n    </Grid.Resources>\n</Grid>", "is a resource")]
    [InlineData("<Grid>\n    <Grid.Resources>\n        <St|yle x:Key=\"S\" TargetType=\"Button\" />\n    </Grid.Resources>\n</Grid>", "only an element that is laid out on screen")]
    [InlineData("<Grid>\n    <TextBlock>Some | text</TextBlock>\n</Grid>", "Put the caret on an element's tag")]
    public void WhatCannotBecomeAControlSaysWhyAndOpensNothing(string body, string reason)
    {
        var plan = XamlExtractPlanner.Plan(Input(View(body)));
        Assert.NotNull(plan.Error);
        Assert.Contains(reason, plan.Error);
        Assert.Null(plan.Folders);
    }

    // ------------------------------------------------------------------ Namespaces the moved markup uses

    private const string Namespaces = "\n    xmlns:ui=\"clr-namespace:Demo.Ui\"\n    xmlns:vm=\"clr-namespace:Demo.ViewModels\"\n    xmlns:sys=\"clr-namespace:System;assembly=mscorlib\"\n    xmlns:conv=\"clr-namespace:Demo.Converters\"";

    private static IReadOnlyList<string> CopiedNamespaces(string body)
    {
        var xaml = Extract(Input(View(body, Namespaces)), "PartView").Xaml;
        var start = xaml[..xaml.IndexOf('>')];
        return [.. start.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("xmlns:", StringComparison.Ordinal) && !line.StartsWith("xmlns:x=", StringComparison.Ordinal))
            .Select(line => line[6..line.IndexOf('=')])];
    }

    [Fact]
    public void APrefixOnAnElementIsDeclaredAndTheUnusedOnesAreNot() =>
        Assert.Equal(["ui"], CopiedNamespaces("<Grid>\n    <Border|>\n        <ui:Badge />\n    </Border>\n</Grid>"));

    [Fact]
    public void APrefixOnAnAttachedAttributeIsDeclared() =>
        Assert.Equal(["ui"], CopiedNamespaces("<Grid>\n    <Border| ui:Hint.Text=\"Name\" />\n</Grid>"));

    [Fact]
    public void APrefixInsideAMarkupExtensionIsDeclared() =>
        Assert.Equal(["sys"], CopiedNamespaces("<Grid>\n    <TextBlock| Text=\"{Binding Source={x:Static sys:DateTime.Now}}\" />\n</Grid>"));

    [Fact]
    public void APrefixInAPropertyElementIsDeclared() =>
        Assert.Equal(["ui"], CopiedNamespaces("<Grid>\n    <Button|>\n        <Button.Content>\n            <ui:Icon Kind=\"Save\" />\n        </Button.Content>\n    </Button>\n</Grid>"));

    [Fact]
    public void APrefixInAnXTypeIsDeclared() =>
        Assert.Equal(["vm"], CopiedNamespaces("<Grid>\n    <ContentControl|>\n        <ContentControl.Resources>\n            <DataTemplate DataType=\"{x:Type vm:Order}\" />\n        </ContentControl.Resources>\n    </ContentControl>\n</Grid>"));

    [Fact]
    public void APrefixInAPlainTypeValueAndAConverterAreDeclaredInTheViewsOrder() =>
        Assert.Equal(["vm", "conv"], CopiedNamespaces("<Grid>\n    <ContentControl| Content=\"{Binding Order, Converter={x:Static conv:Converters.Order}}\">\n        <ContentControl.Resources>\n            <DataTemplate DataType=\"vm:Order\" />\n        </ContentControl.Resources>\n    </ContentControl>\n</Grid>"));

    [Fact]
    public void APrefixTheMovedElementDeclaresItselfIsNotDeclaredAgain()
    {
        var xaml = Extract(Input(View("<Grid>\n    <Border| xmlns:ui=\"clr-namespace:Demo.Ui\">\n        <ui:Badge />\n    </Border>\n</Grid>")), "PartView").Xaml;
        Assert.Single(xaml.Split("xmlns:ui=", StringSplitOptions.None).Skip(1));
        Assert.Contains("    <Border xmlns:ui=\"clr-namespace:Demo.Ui\">", xaml);
    }

    [Fact]
    public void APrefixDeclaredOnAnAncestorBetweenTheRootAndTheElementIsDeclared()
    {
        var xaml = Extract(Input(View("<Grid xmlns:ui=\"clr-namespace:Demo.Ui\">\n    <Border|>\n        <ui:Badge />\n    </Border>\n</Grid>")), "PartView").Xaml;
        Assert.Contains("\n    xmlns:ui=\"clr-namespace:Demo.Ui\">", xaml);
    }

    [Fact]
    public void DesignAttributesBringTheDesignNamespaceAndMakeItIgnorable()
    {
        var namespaces = "\n    xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\"\n    xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"\n    mc:Ignorable=\"d\"";
        var xaml = Extract(Input(View("<Grid>\n    <Border| d:DesignHeight=\"40\" />\n</Grid>", namespaces)), "PartView").Xaml;
        Assert.Equal(Lines($"""
            <UserControl x:Class="Demo.Views.PartView"
                xmlns="{Presentation}"
                xmlns:x="{Language}"
                xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
                xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                mc:Ignorable="d">
                <Border d:DesignHeight="40" />
            </UserControl>

            """), xaml);
    }

    [Fact]
    public void WithoutDesignAttributesNeitherDesignNorCompatibilityIsDeclared()
    {
        var namespaces = "\n    xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\"\n    xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"\n    mc:Ignorable=\"d\"";
        var xaml = Extract(Input(View("<Grid>\n    <Border| Height=\"40\" />\n</Grid>", namespaces)), "PartView").Xaml;
        Assert.DoesNotContain("xmlns:d", xaml);
        Assert.DoesNotContain("Ignorable", xaml);
    }

    [Fact]
    public void ADesignPrefixWithoutACompatibilityDeclarationGetsOne()
    {
        var xaml = Extract(Input(View("<Grid>\n    <Border| d:DesignHeight=\"40\" />\n</Grid>", "\n    xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\"")), "PartView").Xaml;
        Assert.Contains("\n    xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"\n    mc:Ignorable=\"d\">", xaml);
    }

    [Fact]
    public void AViewWhoseDefaultNamespaceIsNotWpfsStops()
    {
        var text = "<UserControl x:Class=\"Demo.Views.OrderView\" xmlns=\"urn:other\" xmlns:x=\"" + Language + "\">\n    <Grid>\n        <Border| />\n    </Grid>\n</UserControl>";
        Assert.Contains("default XML namespace", Assert.Single(Stops(Input(text))).Message);
    }

    // ------------------------------------------------------------------ Placement attributes

    [Theory]
    [InlineData("Grid.Row=\"1\"")]
    [InlineData("Grid.Column=\"2\"")]
    [InlineData("Grid.RowSpan=\"2\"")]
    [InlineData("Grid.ColumnSpan=\"3\"")]
    [InlineData("DockPanel.Dock=\"Top\"")]
    [InlineData("Canvas.Left=\"10\"")]
    [InlineData("Canvas.Top=\"10\"")]
    [InlineData("Panel.ZIndex=\"4\"")]
    [InlineData("Margin=\"8,4\"")]
    [InlineData("HorizontalAlignment=\"Left\"")]
    [InlineData("VerticalAlignment=\"Top\"")]
    [InlineData("Width=\"200\"")]
    [InlineData("Height=\"40\"")]
    [InlineData("Visibility=\"{Binding Shown}\"")]
    public void APlacementAttributeStaysOnTheNewTagAndLeavesTheMovedElement(string attribute)
    {
        var output = Extract(Input(View($"<Grid>\n    <Border| Padding=\"4\" {attribute} Background=\"Red\" />\n</Grid>")), "PartView");
        Assert.Contains($"<local:PartView {attribute} />", output.View);
        Assert.Contains("    <Border Padding=\"4\" Background=\"Red\" />\n", output.Xaml);
    }

    [Theory]
    [InlineData("Padding=\"4\"")]
    [InlineData("Background=\"Red\"")]
    [InlineData("Style=\"{DynamicResource Card}\"")]
    [InlineData("DataContext=\"{Binding Order}\"")]
    public void AnAttributeOfTheElementItselfMovesWithIt(string attribute)
    {
        var output = Extract(Input(View($"<Grid>\n    <Border| {attribute} Grid.Row=\"1\" />\n</Grid>")), "PartView");
        Assert.Contains("<local:PartView Grid.Row=\"1\" />", output.View);
        Assert.Contains($"    <Border {attribute} />\n", output.Xaml);
    }

    // A placement binding without a source reads the DataContext of the element it is set on. When the element sets its own
    // DataContext, the binding must keep reading that one after it moves to the new tag.

    [Theory]
    [InlineData("Width=\"{Binding PanelWidth}\"")]
    [InlineData("Grid.Row=\"{Binding Row}\"")]
    [InlineData("Visibility=\"{Binding Shown, Converter={StaticResource Flag}}\"")]
    public void ABoundPlacementUnderTheElementsOwnDataContextTakesTheDataContextAlong(string attribute)
    {
        var input = Input(View($"<Grid>\n    <Border| DataContext=\"{{Binding SelectedItem}}\" {attribute} Padding=\"4\" />\n</Grid>"));
        Assert.DoesNotContain(Plan(input).Problems!, problem => problem.Stops);
        var output = Extract(input, "PartView");
        Assert.Contains($"<local:PartView DataContext=\"{{Binding SelectedItem}}\" {attribute} />", output.View);
        Assert.Contains("    <Border Padding=\"4\" />\n", output.Xaml);
    }

    [Fact]
    public void WithoutABoundPlacementTheElementsDataContextStaysOnIt()
    {
        var output = Extract(Input(View("<Grid>\n    <Border| DataContext=\"{Binding SelectedItem}\" Width=\"{Binding Size, ElementName=host}\" Grid.Row=\"1\" />\n</Grid>")), "PartView");
        Assert.Contains("<local:PartView Width=\"{Binding Size, ElementName=host}\" Grid.Row=\"1\" />", output.View);
        Assert.Contains("    <Border DataContext=\"{Binding SelectedItem}\" />\n", output.Xaml);
    }

    [Theory]
    [InlineData("DataContext=\"{Binding Tag, RelativeSource={RelativeSource Self}}\"")]
    [InlineData("DataContext=\"{Binding Text, ElementName=inner}\"")]
    [InlineData("DataContext=\"{StaticResource Local}\"")]
    public void ADataContextThatReadsTheMovedPartKeepsItsPlacementBindingsInside(string context)
    {
        var input = Input(View($"<Grid>\n    <Border| {context} Width=\"{{Binding PanelWidth}}\" Margin=\"{{Binding Gap}}\" Grid.Row=\"1\">\n        <Border.Resources>\n            <x:String x:Key=\"Local\">a</x:String>\n        </Border.Resources>\n        <TextBox x:Name=\"inner\" />\n    </Border>\n</Grid>"));
        Assert.DoesNotContain(Plan(input).Problems!, problem => problem.Stops);
        var output = Extract(input, "PartView");
        Assert.Contains("<local:PartView Grid.Row=\"1\" />", output.View);
        Assert.Contains($"    <Border {context} Width=\"{{Binding PanelWidth}}\" Margin=\"{{Binding Gap}}\">\n", output.Xaml);
    }

    [Fact]
    public void ABoundAttachedPlacementUnderADataContextThatCannotMoveStops()
    {
        var input = Input(View("<Grid>\n    <Border| DataContext=\"{Binding Tag, RelativeSource={RelativeSource Self}}\" Grid.Row=\"{Binding Row}\" />\n</Grid>"));
        var stop = Assert.Single(Stops(input));
        Assert.StartsWith("Grid.Row=\"{Binding Row}\" reads the DataContext this <Border> sets", stop.Message);
        Assert.Equal(2, stop.Places.Count);
        Assert.NotNull(XamlExtractPlanner.Extract(input, "PartView", Views, true).Error);
    }

    [Fact]
    public void ADataContextSetAsAPropertyElementKeepsBoundLayoutInsideAndStopsABoundAttachedOne()
    {
        var body = "<Grid>\n    <Border| Width=\"{Binding PanelWidth}\" ATTACHED>\n        <Border.DataContext>\n            <x:String>a</x:String>\n        </Border.DataContext>\n    </Border>\n</Grid>";
        var output = Extract(Input(View(body.Replace("ATTACHED", "Grid.Row=\"1\"", StringComparison.Ordinal))), "PartView");
        Assert.Contains("<local:PartView Grid.Row=\"1\" />", output.View);
        Assert.Contains("    <Border Width=\"{Binding PanelWidth}\">\n", output.Xaml);
        Assert.Single(Stops(Input(View(body.Replace("ATTACHED", "DockPanel.Dock=\"{Binding Side}\"", StringComparison.Ordinal)))));
    }

    [Fact]
    public void AnAttachedPropertyOfACustomParentPanelStaysOutside()
    {
        var output = Extract(Input(View("<ui:Ribbon>\n    <Border| ui:Ribbon.Slot=\"2\" ui:Hint.Text=\"x\" />\n</ui:Ribbon>", "\n    xmlns:ui=\"clr-namespace:Demo.Ui\"")), "PartView");
        Assert.Contains("<local:PartView ui:Ribbon.Slot=\"2\" />", output.View);
        Assert.Contains("    <Border ui:Hint.Text=\"x\" />\n", output.Xaml);
    }

    [Fact]
    public void ANameTheCodeBehindDoesNotUseStaysOnTheNewTag()
    {
        var output = Extract(Input(View("<Grid>\n    <Border| x:Name=\"card\" Name2=\"n\" />\n</Grid>")), "CardView");
        Assert.Contains("<local:CardView x:Name=\"card\" />", output.View);
        Assert.Contains("    <Border Name2=\"n\" />\n", output.Xaml);
    }

    [Fact]
    public void PlacementAttributesInsideTheMovedElementStayWhereTheyAre()
    {
        var output = Extract(Input(View("<Grid>\n    <Grid|>\n        <Border Grid.Row=\"1\" Margin=\"2\" />\n    </Grid>\n</Grid>")), "PartView");
        Assert.Contains("<local:PartView />", output.View);
        Assert.Contains("        <Border Grid.Row=\"1\" Margin=\"2\" />\n", output.Xaml);
    }

    [Fact]
    public void AnElementInsideAPropertyElementIsReplacedThere()
    {
        var output = Extract(Input(View("<Button>\n    <Button.Content>\n        <StackPanel| Margin=\"2\">\n            <TextBlock />\n        </StackPanel>\n    </Button.Content>\n</Button>")), "PartView");
        Assert.Contains("    <Button.Content>\n            <local:PartView Margin=\"2\" />\n        </Button.Content>", output.View);
    }

    // ------------------------------------------------------------------ The prefix of the new tag

    [Fact]
    public void AnExistingPrefixForTheNamespaceIsReused()
    {
        var input = Input(View("<Grid>\n    <Border| />\n</Grid>", "\n    xmlns:views=\"clr-namespace:Demo.Views;assembly=App\""));
        Assert.Equal(("views", false), (Plan(input).Folders![0].Prefix, Plan(input).Folders![0].AddsPrefix));
        var output = Extract(input, "PartView");
        Assert.Contains("<views:PartView />", output.View);
        Assert.Single(output.View.Split("clr-namespace:Demo.Views", StringSplitOptions.None).Skip(1));
    }

    [Fact]
    public void APrefixForAnotherAssemblyIsNotReused()
    {
        var input = Input(View("<Grid>\n    <Border| />\n</Grid>", "\n    xmlns:views=\"clr-namespace:Demo.Views;assembly=Other\""));
        Assert.Equal(("local", true), (Plan(input).Folders![0].Prefix, Plan(input).Folders![0].AddsPrefix));
    }

    [Fact]
    public void WithoutAPrefixLocalIsAddedToTheRootOnItsOwnLine()
    {
        var output = Extract(Input(View("<Grid>\n    <Border| />\n</Grid>")), "PartView");
        Assert.Equal(View("<Grid>\n    <local:PartView />\n</Grid>", "\n    xmlns:local=\"clr-namespace:Demo.Views\""), output.View);
    }

    [Fact]
    public void AnotherFolderGetsAPrefixNamedAfterItsNamespace()
    {
        var input = Input(View("<Grid>\n    <Border| />\n</Grid>"));
        var controls = Plan(input).Folders![1];
        Assert.Equal(("controls", true, "Demo.Controls"), (controls.Prefix, controls.AddsPrefix, controls.Namespace));
        var output = Extract(input, "PartView", Controls);
        Assert.Contains("<controls:PartView />", output.View);
        Assert.Contains("xmlns:controls=\"clr-namespace:Demo.Controls\">", output.View);
        Assert.StartsWith("<UserControl x:Class=\"Demo.Controls.PartView\"", output.Xaml);
        Assert.Contains("namespace Demo.Controls;", output.Code);
    }

    [Fact]
    public void ATakenPrefixIsNumbered()
    {
        var input = Input(View("<Grid>\n    <Border| />\n</Grid>", "\n    xmlns:local=\"clr-namespace:Demo.Other\""));
        Assert.Equal("local2", Plan(input).Folders![0].Prefix);
    }

    // ------------------------------------------------------------------ What stops the extraction

    [Fact]
    public void ANameTheCodeBehindUsesStopsWithEveryUse()
    {
        var code = Lines("""
            namespace Demo.Views;

            public partial class OrderView
            {
                public OrderView() { InitializeComponent(); saveButton.IsEnabled = false; }
                private void Refresh() => this.saveButton.Focus();
            }
            """);
        var input = Input(View("<Grid>\n    <StackPanel|>\n        <Button x:Name=\"saveButton\" />\n    </StackPanel>\n</Grid>"), code);
        var stop = Assert.Single(Stops(input));
        Assert.Contains("OrderView.xaml.cs uses saveButton 2 times", stop.Message);
        Assert.Equal(3, stop.Places.Count);
        Assert.Equal(ViewPath, stop.Places[0].Path);
        Assert.Equal(6, stop.Places[0].Line);
        Assert.Equal([5, 6], stop.Places.Skip(1).Select(place => place.Line));
        Assert.All(stop.Places.Skip(1), place => Assert.Equal(ViewPath + ".cs", place.Path));
        Assert.Equal("private void Refresh() => this.saveButton.Focus();", stop.Places[2].LineText);
        Assert.Equal(stop.Message, XamlExtractPlanner.Extract(input, "PartView", Views, true).Error);
    }

    [Fact]
    public void TheElementsOwnNameUsedByTheCodeBehindStops()
    {
        var code = "namespace Demo.Views;\npublic partial class OrderView { void A() { list.Items.Clear(); } }";
        Assert.Single(Stops(Input(View("<Grid>\n    <ListBox| x:Name=\"list\" />\n</Grid>"), code)));
    }

    [Fact]
    public void ANameOnlyAnotherObjectALocalOrAStringUsesDoesNotStop()
    {
        var code = Lines("""
            namespace Demo.Views;

            public partial class OrderView
            {
                void A(Order order) { order.saveButton = 1; var saveButton = 2; Use(saveButton, "saveButton"); }
                void B(int saveButton) => Use(saveButton);
                object C() => new Holder { saveButton = 3 };
            }
            """);
        Assert.Empty(Stops(Input(View("<Grid>\n    <StackPanel|>\n        <Button x:Name=\"saveButton\" />\n    </StackPanel>\n</Grid>"), code)));
    }

    [Fact]
    public void AnEventHandlerInsideStopsAndPointsAtTheHandler()
    {
        var code = Lines("""
            namespace Demo.Views;

            public partial class OrderView
            {
                private void OnSave(object sender, System.Windows.RoutedEventArgs e) { }
            }
            """);
        var stop = Assert.Single(Stops(Input(View("<Grid>\n    <StackPanel|>\n        <Button Click=\"OnSave\" Content=\"Save\" />\n    </StackPanel>\n</Grid>"), code)));
        Assert.StartsWith("Click=\"OnSave\" calls OnSave in this view's code-behind", stop.Message);
        Assert.Equal(2, stop.Places.Count);
        Assert.Equal(5, stop.Places[1].Line);
        Assert.Equal("OnSave", code.Substring(stop.Places[1].Start, stop.Places[1].Length));
    }

    [Fact]
    public void AnAttachedEventHandlerOnTheElementStops()
    {
        var code = "namespace Demo.Views;\npublic partial class OrderView { void OnDown(object s, System.Windows.Input.MouseButtonEventArgs e) { } }";
        Assert.Single(Stops(Input(View("<Grid>\n    <Border| Mouse.MouseDown=\"OnDown\" />\n</Grid>"), code)));
    }

    [Fact]
    public void AValueThatOnlyLooksLikeAHandlerDoesNotStop()
    {
        var code = "namespace Demo.Views;\npublic partial class OrderView { void Save() { } void OnSave(int count) { } }";
        Assert.Empty(Stops(Input(View("<Grid>\n    <StackPanel|>\n        <Button Content=\"Save\" Tag=\"OnSave\" />\n    </StackPanel>\n</Grid>"), code)));
    }

    [Fact]
    public void AHandlerOutsideTheExtractedPartDoesNotStop()
    {
        var code = "namespace Demo.Views;\npublic partial class OrderView { void OnSave(object s, System.EventArgs e) { } }";
        Assert.Empty(Stops(Input(View("<Grid>\n    <Button Click=\"OnSave\" />\n    <Border| />\n</Grid>"), code)));
    }

    [Fact]
    public void TheRootOfTheFileStops()
    {
        var text = View("<Grid />").Replace("<UserControl x", "<UserControl| x", StringComparison.Ordinal);
        var stop = Assert.Single(Stops(Input(text)));
        Assert.Equal("<UserControl> is the root of this file. Choose an element inside it.", stop.Message);
        Assert.Equal(1, stop.Places.Single().Line);
    }

    [Fact]
    public void MarkupThatDoesNotParseStopsAtTheFault()
    {
        var input = Input(View("<Grid>\n    <Border|>\n        <TextBlock>\n    </Border>\n</Grid>"));
        var stop = Assert.Single(Stops(input));
        Assert.StartsWith("The XAML does not parse:", stop.Message);
        Assert.Equal(7, stop.Places.Single().Line);
        Assert.StartsWith("The XAML does not parse:", XamlExtractPlanner.Extract(input, "PartView", Views, true).Error);
    }

    // ------------------------------------------------------------------ Warnings

    [Fact]
    public void AnElementNameInsideForANameOutsideWarnsAtBothPlaces()
    {
        var warning = Assert.Single(Warnings(Input(View("<Grid>\n    <TextBox x:Name=\"query\" />\n    <StackPanel|>\n        <TextBlock Text=\"{Binding Text, ElementName=query}\" />\n    </StackPanel>\n</Grid>"))));
        Assert.Equal("ElementName=query names an element outside the extracted part. The new control has names of its own, so this binding will find nothing.", warning.Message);
        Assert.Equal([7, 5], warning.Places.Select(place => place.Line));
        Assert.Contains("ElementName=query", Extract(Input(View("<Grid>\n    <TextBox x:Name=\"query\" />\n    <StackPanel|>\n        <TextBlock Text=\"{Binding Text, ElementName=query}\" />\n    </StackPanel>\n</Grid>")), "PartView").Warnings.Single());
    }

    [Fact]
    public void AnElementNameInsideForANameInsideDoesNotWarn() =>
        Assert.Empty(Warnings(Input(View("<Grid>\n    <StackPanel|>\n        <TextBox x:Name=\"query\" />\n        <TextBlock Text=\"{Binding Text, ElementName=query}\" />\n    </StackPanel>\n</Grid>"))));

    [Fact]
    public void AnElementNameOutsideForANameThatMovesWarns()
    {
        var warning = Assert.Single(Warnings(Input(View("<Grid>\n    <TextBlock Text=\"{Binding Text, ElementName=query}\" />\n    <StackPanel|>\n        <TextBox x:Name=\"query\" />\n    </StackPanel>\n</Grid>"))));
        Assert.StartsWith("ElementName=query in this view names an element that moves into the new control", warning.Message);
    }

    [Fact]
    public void AnElementNameOutsideForANameOutsideDoesNotWarn() =>
        Assert.Empty(Warnings(Input(View("<Grid>\n    <TextBox x:Name=\"query\" />\n    <TextBlock Text=\"{Binding Text, ElementName=query}\" />\n    <StackPanel| />\n</Grid>"))));

    [Fact]
    public void BindingsToTheExtractedElementsOwnNameWarnFromBothSides()
    {
        var warnings = Warnings(Input(View("<Grid>\n    <TextBlock Text=\"{Binding SelectedItem, ElementName=list}\" />\n    <ListBox| x:Name=\"list\">\n        <ListBox.Tag>\n            <Binding ElementName=\"list\" Path=\"Items.Count\" />\n        </ListBox.Tag>\n    </ListBox>\n</Grid>")));
        Assert.Equal(2, warnings.Count);
        Assert.StartsWith("ElementName=list will name the new control instead of the ListBox", warnings[0].Message);
        Assert.StartsWith("ElementName=list names the extracted element itself", warnings[1].Message);
    }

    [Fact]
    public void AnAncestorSearchThatLeavesThePartWarns()
    {
        var warning = Assert.Single(Warnings(Input(View("<ItemsControl>\n    <StackPanel|>\n        <TextBlock Text=\"{Binding DataContext.Title, RelativeSource={RelativeSource AncestorType=ItemsControl}}\" />\n    </StackPanel>\n</ItemsControl>"))));
        Assert.StartsWith("RelativeSource AncestorType=ItemsControl looks for an ancestor outside the extracted part", warning.Message);
    }

    [Fact]
    public void AnAncestorFoundInsideThePartDoesNotWarn() =>
        Assert.Empty(Warnings(Input(View("<Grid>\n    <Border|>\n        <StackPanel>\n            <TextBlock Text=\"{Binding Tag, RelativeSource={RelativeSource FindAncestor, AncestorType={x:Type StackPanel}}}\" />\n        </StackPanel>\n    </Border>\n</Grid>"))));

    [Fact]
    public void AnAncestorLevelBeyondThePartWarns() =>
        Assert.Single(Warnings(Input(View("<StackPanel>\n    <StackPanel|>\n        <TextBlock Text=\"{Binding Tag, RelativeSource={RelativeSource AncestorType=StackPanel, AncestorLevel=2}}\" />\n    </StackPanel>\n</StackPanel>"))));

    [Fact]
    public void AnXReferenceAcrossTheBoundaryWarnsAndOneInsideDoesNot()
    {
        var warning = Assert.Single(Warnings(Input(View("<Grid>\n    <TextBox x:Name=\"query\" />\n    <Border|>\n        <TextBlock Tag=\"{x:Reference query}\" />\n    </Border>\n</Grid>"))));
        Assert.StartsWith("x:Reference query names an element outside", warning.Message);
        Assert.Empty(Warnings(Input(View("<Grid>\n    <Border|>\n        <TextBox x:Name=\"query\" />\n        <TextBlock Tag=\"{x:Reference query}\" />\n    </Border>\n</Grid>"))));
    }

    [Fact]
    public void ATemplateBindingInATemplateWarnsAndOutsideATemplateDoesNot()
    {
        var template = "<ContentControl>\n    <ContentControl.Template>\n        <ControlTemplate TargetType=\"ContentControl\">\n            <Border|>\n                <TextBlock Foreground=\"{TemplateBinding Foreground}\" Tag=\"{Binding Tag, RelativeSource={RelativeSource TemplatedParent}}\" />\n            </Border>\n        </ControlTemplate>\n    </ContentControl.Template>\n</ContentControl>";
        Assert.Equal(2, Warnings(Input(View(template))).Count);
        Assert.Empty(Warnings(Input(View("<Grid>\n    <Border|>\n        <TextBlock Foreground=\"{TemplateBinding Foreground}\" />\n    </Border>\n</Grid>"))));
    }

    [Fact]
    public void StaticMembersConvertersAndPrefixedTypesNeedNoWarning() =>
        Assert.Empty(Warnings(Input(View("<Grid>\n    <TextBlock| Text=\"{Binding Count, Converter={x:Static conv:Converters.Count}}\" Tag=\"{x:Static sys:DateTime.Now}\" />\n</Grid>",
            "\n    xmlns:sys=\"clr-namespace:System;assembly=mscorlib\"\n    xmlns:conv=\"clr-namespace:Demo.Converters\""))));

    // ------------------------------------------------------------------ Resources

    [Fact]
    public void AResourceOfThisViewIsCopiedWithAWarningAndTheCheckBoxOffers()
    {
        var input = Input(View("""
            <UserControl.Resources>
                <SolidColorBrush x:Key="Accent" Color="#FF2D2D30" />
                <SolidColorBrush x:Key="Unused" Color="Red" />
            </UserControl.Resources>
            <Grid>
                <Border| Background="{StaticResource Accent}" />
            </Grid>
            """));
        var plan = Plan(input);
        Assert.Equal(["Accent"], plan.Resources);
        var warning = Assert.Single(plan.Problems!);
        Assert.False(warning.Stops);
        Assert.StartsWith("Accent is a resource of this view. It is copied", warning.Message);
        Assert.StartsWith("Accent is a resource of this view, and its StaticResource lookup fails", warning.MessageWithoutCopy);
        Assert.Equal([9, 5], warning.Places.Select(place => place.Line));

        var output = Extract(input, "PartView");
        Assert.EndsWith(Lines("""
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <UserControl.Resources>
                    <SolidColorBrush x:Key="Accent" Color="#FF2D2D30" />
                </UserControl.Resources>
                <Border Background="{StaticResource Accent}" />
            </UserControl>

            """), output.Xaml);
        Assert.Contains("<SolidColorBrush x:Key=\"Accent\"", output.View);
        Assert.StartsWith("Accent is a resource of this view. It is copied", output.Warnings.Single());
    }

    [Fact]
    public void WithoutCopyingTheResourceStaysBehindAndTheWarningSaysTheLookupFails()
    {
        var input = Input(View("<UserControl.Resources>\n    <SolidColorBrush x:Key=\"Accent\" Color=\"Red\" />\n</UserControl.Resources>\n<Grid>\n    <Border| Background=\"{StaticResource Accent}\" />\n</Grid>"));
        var output = Extract(input, "PartView", copy: false);
        Assert.DoesNotContain("Resources", output.Xaml);
        Assert.StartsWith("Accent is a resource of this view, and its StaticResource lookup fails", output.Warnings.Single());
    }

    [Fact]
    public void AStyleThatUsesAnotherResourceBringsItOnceAndInTheViewsOrder()
    {
        var input = Input(View("""
            <UserControl.Resources>
                <SolidColorBrush x:Key="Accent" Color="Red" />
                <Style x:Key="Base" TargetType="Button" />
                <Style x:Key="Primary" TargetType="Button" BasedOn="{StaticResource Base}">
                    <Setter Property="Background" Value="{StaticResource Accent}" />
                </Style>
            </UserControl.Resources>
            <Grid>
                <StackPanel|>
                    <Button Style="{StaticResource Primary}" />
                    <Border Background="{StaticResource Accent}" />
                </StackPanel>
            </Grid>
            """));
        Assert.Equal(["Accent", "Base", "Primary"], Plan(input).Resources);
        var xaml = Extract(input, "PartView").Xaml;
        Assert.Contains(Lines("""
                <UserControl.Resources>
                    <SolidColorBrush x:Key="Accent" Color="Red" />
                    <Style x:Key="Base" TargetType="Button" />
                    <Style x:Key="Primary" TargetType="Button" BasedOn="{StaticResource Base}">
                        <Setter Property="Background" Value="{StaticResource Accent}" />
                    </Style>
                </UserControl.Resources>
            """), xaml);
        Assert.Single(xaml.Split("x:Key=\"Accent\"", StringSplitOptions.None).Skip(1));
    }

    [Fact]
    public void AKeyThisViewDoesNotDefineSuchAsAnApplicationResourceIsLeftAlone()
    {
        var plan = Plan(Input(View("<Grid>\n    <Border| Background=\"{StaticResource AppAccent}\" Style=\"{DynamicResource Card}\" />\n</Grid>")));
        Assert.Empty(plan.Resources!);
        Assert.Empty(plan.Problems!);
    }

    [Fact]
    public void AKeyTheMovedElementDefinesItselfIsNotCopied()
    {
        var input = Input(View("<UserControl.Resources>\n    <SolidColorBrush x:Key=\"Accent\" Color=\"Red\" />\n</UserControl.Resources>\n<Grid>\n    <Border|>\n        <Border.Resources>\n            <SolidColorBrush x:Key=\"Accent\" Color=\"Blue\" />\n        </Border.Resources>\n        <TextBlock Foreground=\"{StaticResource Accent}\" />\n    </Border>\n</Grid>"));
        Assert.Empty(Plan(input).Resources!);
    }

    [Fact]
    public void TheNearestAncestorsResourceIsTheOneCopied()
    {
        var input = Input(View("<UserControl.Resources>\n    <SolidColorBrush x:Key=\"Accent\" Color=\"Red\" />\n</UserControl.Resources>\n<Grid>\n    <Grid.Resources>\n        <SolidColorBrush x:Key=\"Accent\" Color=\"Blue\" />\n    </Grid.Resources>\n    <Border| Background=\"{StaticResource Accent}\" />\n</Grid>"));
        var xaml = Extract(input, "PartView").Xaml;
        Assert.Contains("<SolidColorBrush x:Key=\"Accent\" Color=\"Blue\" />", xaml);
        Assert.DoesNotContain("Red", xaml);
    }

    [Fact]
    public void AKeyDefinedInASiblingInsideThePartDoesNotHideTheViewsResource()
    {
        var input = Input(View("<UserControl.Resources>\n    <SolidColorBrush x:Key=\"Accent\" Color=\"Red\" />\n</UserControl.Resources>\n<Grid>\n    <Grid|>\n        <TextBlock Foreground=\"{StaticResource Accent}\" />\n        <Border>\n            <Border.Resources>\n                <SolidColorBrush x:Key=\"Accent\" Color=\"Blue\" />\n            </Border.Resources>\n            <TextBlock Foreground=\"{StaticResource Accent}\" />\n        </Border>\n    </Grid>\n</Grid>"));
        var plan = Plan(input);
        Assert.Equal(["Accent"], plan.Resources);
        Assert.Equal([9, 5], Assert.Single(plan.Problems!).Places.Select(place => place.Line));
        Assert.Contains("<SolidColorBrush x:Key=\"Accent\" Color=\"Red\" />", Extract(input, "PartView").Xaml);
    }

    [Fact]
    public void AKeyDefinedInsideThePartAfterItsUseDoesNotHideTheViewsResource()
    {
        var input = Input(View("<UserControl.Resources>\n    <SolidColorBrush x:Key=\"Accent\" Color=\"Red\" />\n</UserControl.Resources>\n<Grid>\n    <Grid|>\n        <TextBlock Foreground=\"{StaticResource Accent}\" />\n        <Grid.Resources>\n            <SolidColorBrush x:Key=\"Accent\" Color=\"Blue\" />\n        </Grid.Resources>\n    </Grid>\n</Grid>"));
        Assert.Equal(["Accent"], Plan(input).Resources);
    }

    [Fact]
    public void AKeyInAMergedDictionaryOfAnAncestorInsideThePartIsFound()
    {
        var input = Input(View("<UserControl.Resources>\n    <SolidColorBrush x:Key=\"Accent\" Color=\"Red\" />\n</UserControl.Resources>\n<Grid>\n    <Grid|>\n        <Grid.Resources>\n            <ResourceDictionary>\n                <ResourceDictionary.MergedDictionaries>\n                    <ResourceDictionary>\n                        <SolidColorBrush x:Key=\"Accent\" Color=\"Blue\" />\n                    </ResourceDictionary>\n                </ResourceDictionary.MergedDictionaries>\n            </ResourceDictionary>\n        </Grid.Resources>\n        <TextBlock Foreground=\"{StaticResource Accent}\" />\n    </Grid>\n</Grid>"));
        Assert.Empty(Plan(input).Resources!);
    }

    [Fact]
    public void ACopiedResourceBringsTheNamespacesItUses()
    {
        var input = Input(View("<UserControl.Resources>\n    <conv:Flag x:Key=\"Flag\" />\n</UserControl.Resources>\n<Grid>\n    <Border| Visibility=\"Collapsed\" Tag=\"{Binding On, Converter={StaticResource Flag}}\" />\n</Grid>",
            "\n    xmlns:conv=\"clr-namespace:Demo.Converters\""));
        var xaml = Extract(input, "PartView").Xaml;
        Assert.Contains("\n    xmlns:conv=\"clr-namespace:Demo.Converters\">", xaml);
        Assert.Contains("        <conv:Flag x:Key=\"Flag\" />\n", xaml);
        Assert.DoesNotContain("xmlns:conv", Extract(input, "PartView", copy: false).Xaml);
    }

    [Fact]
    public void AResourceOfASiblingIsNotReachableAndNotCopied() =>
        Assert.Empty(Plan(Input(View("<Grid>\n    <Border>\n        <Border.Resources>\n            <SolidColorBrush x:Key=\"Accent\" Color=\"Red\" />\n        </Border.Resources>\n    </Border>\n    <Border| Background=\"{StaticResource Accent}\" />\n</Grid>"))).Resources!);

    [Fact]
    public void AStaticResourceWrittenAsAnElementIsFound() =>
        Assert.Equal(["Accent"], Plan(Input(View("<UserControl.Resources>\n    <SolidColorBrush x:Key=\"Accent\" Color=\"Red\" />\n</UserControl.Resources>\n<Grid>\n    <Border|>\n        <Border.Background>\n            <StaticResource ResourceKey=\"Accent\" />\n        </Border.Background>\n    </Border>\n</Grid>"))).Resources);

    // ------------------------------------------------------------------ Design-time data context

    private const string DesignNamespaces = "\n    xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\"\n    xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"\n    xmlns:vm=\"clr-namespace:Demo.ViewModels\"\n    mc:Ignorable=\"d\"";

    private static string DesignView(string body, string rootContext = " d:DataContext=\"{d:DesignInstance Type=vm:OrderViewModel}\"") =>
        View(body, DesignNamespaces).Replace("mc:Ignorable=\"d\"", "mc:Ignorable=\"d\"" + rootContext, StringComparison.Ordinal);

    [Fact]
    public void TheRootsDesignDataContextIsCarriedWithItsNamespaces()
    {
        var xaml = Extract(Input(DesignView("<Grid>\n    <TextBlock| Text=\"{Binding Title}\" />\n</Grid>")), "PartView").Xaml;
        Assert.Equal(Lines($"""
            <UserControl x:Class="Demo.Views.PartView"
                xmlns="{Presentation}"
                xmlns:x="{Language}"
                xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
                xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                xmlns:vm="clr-namespace:Demo.ViewModels"
                mc:Ignorable="d"
                d:DataContext="{"{d:DesignInstance Type=vm:OrderViewModel}"}">
                <TextBlock Text="{"{Binding Title}"}" />
            </UserControl>

            """), xaml);
    }

    [Fact]
    public void TheNearestAncestorsDesignDataContextIsCarried()
    {
        var xaml = Extract(Input(DesignView("<Grid d:DataContext=\"{d:DesignInstance Type=vm:LineViewModel}\">\n    <TextBlock| Text=\"{Binding Title}\" />\n</Grid>")), "PartView").Xaml;
        Assert.Contains("d:DataContext=\"{d:DesignInstance Type=vm:LineViewModel}\">", xaml);
        Assert.DoesNotContain("OrderViewModel", xaml);
    }

    [Fact]
    public void AnElementWithItsOwnDesignDataContextKeepsItAndGetsNoOther()
    {
        var xaml = Extract(Input(DesignView("<Grid>\n    <TextBlock| d:DataContext=\"{d:DesignInstance Type=vm:LineViewModel}\" />\n</Grid>")), "PartView").Xaml;
        Assert.Single(xaml.Split("d:DataContext", StringSplitOptions.None).Skip(1));
        Assert.Contains("    <TextBlock d:DataContext=\"{d:DesignInstance Type=vm:LineViewModel}\" />", xaml);
    }

    [Fact]
    public void ARunTimeDataContextInBetweenStopsTheDesignDataContextFromBeingCarried()
    {
        var xaml = Extract(Input(DesignView("<Grid DataContext=\"{Binding Selected}\">\n    <TextBlock| Text=\"{Binding Title}\" />\n</Grid>")), "PartView").Xaml;
        Assert.DoesNotContain("DataContext", xaml);
        Assert.DoesNotContain("xmlns:vm", xaml);
    }

    // ------------------------------------------------------------------ Names and folders

    [Theory]
    [InlineData("<Grid>\n    <StackPanel| x:Name=\"orderList\" />\n</Grid>", "OrderListView")]
    [InlineData("<Grid>\n    <StackPanel| Name=\"order_lines\" />\n</Grid>", "OrderLinesView")]
    [InlineData("<Grid>\n    <StackPanel| />\n</Grid>", "StackPanelView")]
    [InlineData("<Grid>\n    <Border| x:Name=\"detailsView\" />\n</Grid>", "DetailsView")]
    [InlineData("<Grid>\n    <ui:Card| />\n</Grid>", "CardView")]
    [InlineData("<Grid>\n    <Border| x:Name=\"existing\" />\n</Grid>", "ExistingView")]
    public void TheSuggestedNameComesFromTheNameOrTheType(string body, string expected) =>
        Assert.Equal(expected, Plan(Input(View(body, "\n    xmlns:ui=\"clr-namespace:Demo.Ui\""))).SuggestedName);

    [Fact]
    public void ASuggestedNameTheFolderAlreadyHasIsNumbered()
    {
        var folder = ViewsFolder with { TakenFiles = ["PanelView", "PanelView2"] };
        Assert.Equal("PanelView3", XamlExtractNames.Suggest("panel", "Grid", folder));
    }

    [Theory]
    [InlineData("", "Enter a name.")]
    [InlineData("class", "'class' is a C# keyword. Choose another name.")]
    [InlineData("2Lines", "A type name cannot start with a digit.")]
    [InlineData("Order View", "Use letters, digits and underscores only.")]
    [InlineData("OrderViewModel", "Demo.Views already has a type named OrderViewModel. Choose another name.")]
    [InlineData("existing", "Views already has a file named existing. Choose another name.")]
    [InlineData("OrderLinesView", null)]
    public void ANameIsCheckedAgainstCSharpAndTheFolder(string name, string? problem) =>
        Assert.Equal(problem, XamlExtractNames.Problem(name, ViewsFolder));

    [Fact]
    public void TheExtractionRefusesANameTheFolderHasOrAFolderNotOffered()
    {
        var input = Input(View("<Grid>\n    <Border| />\n</Grid>"));
        Assert.Equal("Views already has a file named Existing. Choose another name.", XamlExtractPlanner.Extract(input, "Existing", Views, true).Error);
        Assert.Equal("Choose one of the folders the form lists.", XamlExtractPlanner.Extract(input, "PartView", Path.GetFullPath("/elsewhere"), true).Error);
    }

    [Theory]
    [InlineData("", "Demo")]
    [InlineData("Views", "Demo.Views")]
    [InlineData("Views/Orders", "Demo.Views.Orders")]
    [InlineData("My-Views", "Demo.My_Views")]
    [InlineData("2024", "Demo._2024")]
    [InlineData("class", "Demo._class")]
    public void AFolderGivesTheNamespaceNewWpfItemWouldGive(string folder, string expected)
    {
        var project = Path.GetFullPath("/work/App");
        Assert.Equal(expected, XamlExtractNames.NamespaceFor("Demo", project, Path.Combine(project, folder.Replace('/', Path.DirectorySeparatorChar))));
    }

    [Fact]
    public void AProjectWithoutARootNamespaceFallsBackToItsFileName() =>
        Assert.Equal("My_App", XamlExtractNames.DefaultRootNamespace(Path.GetFullPath("/work/My-App/My-App.csproj")));

    // ------------------------------------------------------------------ Project files that list their files

    [Fact]
    public void ALegacyProjectListsThePageAndItsCodeBehind()
    {
        var csproj = Lines("""
            <?xml version="1.0" encoding="utf-8"?>
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <ItemGroup>
                <Page Include="Views\OrderView.xaml">
                  <Generator>MSBuild:Compile</Generator>
                  <SubType>Designer</SubType>
                </Page>
              </ItemGroup>
              <ItemGroup>
                <Compile Include="Views\OrderView.xaml.cs">
                  <DependentUpon>OrderView.xaml</DependentUpon>
                </Compile>
              </ItemGroup>
            </Project>
            """);
        var project = new XamlExtractProjectFile(Path.GetFullPath("/work/App/App.csproj"), csproj, EveryFile: true);
        var output = Extract(Input(View("<Grid>\n    <Border| />\n</Grid>"), project: project), "PartView");
        Assert.NotNull(output.Project);
        Assert.Contains("PartView.xaml\">", output.Project);
        Assert.Contains("<DependentUpon>PartView.xaml</DependentUpon>", output.Project);
        Assert.Equal(4, output.Edit.Documents.Count);
        Assert.Equal("App.csproj", Plan(Input(View("<Grid>\n    <Border| />\n</Grid>"), project: project)).ProjectFile);
    }

    [Fact]
    public void AnSdkProjectWithoutDefaultPagesListsOnlyThePage()
    {
        var csproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <EnableDefaultPageItems>false</EnableDefaultPageItems>\n  </PropertyGroup>\n</Project>\n";
        var project = new XamlExtractProjectFile(Path.GetFullPath("/work/App/App.csproj"), csproj, EveryFile: false, DefaultCompileItems: true, DefaultPageItems: false);
        var output = Extract(Input(View("<Grid>\n    <Border| />\n</Grid>"), project: project), "PartView");
        Assert.Contains("<Page Include=", output.Project);
        Assert.DoesNotContain("<Compile Include=", output.Project);
    }

    [Fact]
    public void AnSdkProjectWithDefaultItemsIsNotEdited() =>
        Assert.Null(Extract(Input(View("<Grid>\n    <Border| />\n</Grid>")), "PartView").Project);

    // ------------------------------------------------------------------ Cancellation

    [Fact]
    public void ACancelledRequestStops()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var input = Input(View("<Grid>\n    <Border| />\n</Grid>"));
        Assert.ThrowsAny<OperationCanceledException>(() => XamlExtractPlanner.Plan(input, cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => XamlExtractPlanner.Extract(input, "PartView", Views, true, cancelled.Token));
    }
}
