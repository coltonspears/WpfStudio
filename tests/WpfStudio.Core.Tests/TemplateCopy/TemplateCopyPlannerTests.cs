using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Xaml.TemplateCopy;

namespace WpfStudio.Core.Tests.TemplateCopy;

/// <summary>Finding the element, naming and checking the key, and planning the copy as one set of text edits.</summary>
public sealed class TemplateCopyPlannerTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "TemplateCopyPlannerTests");
    private static readonly string ViewPath = Path.Combine(Folder, "View.xaml");
    private static readonly string AppPath = Path.Combine(Folder, "App.xaml");
    private const string Head = """<Window x:Class="Demo.View" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">""";

    private static string Lf(string text) => text.ReplaceLineEndings("\n");

    private static TemplateCopyPlan Plan(string view, string marker, TemplateCopyDestinationKind destination, string? key = "ButtonTemplate1",
        TemplateCopyKind kind = TemplateCopyKind.Template, string writer = TemplateCopySamples.Small, TemplateCopyDocument? file = null, long version = 7)
    {
        int start = view.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0);
        var element = TemplateCopyTarget.Find(view, start + 1);
        Assert.NotNull(element);
        return TemplateCopyPlanner.Plan(new(new(ViewPath, view, version), element.Start, kind, element.LocalName, Lf(writer), key, destination, file));
    }

    private static string Apply(string text, DocumentEdits edits)
    {
        Assert.Equal(DocumentStore.Hash(System.Text.Encoding.UTF8.GetBytes(text)), edits.ExpectedTextHash);
        return WorkspaceEditTransaction.ApplyTextEdits(text, edits.Edits);
    }

    [Fact]
    public void TheElementIsTheObjectElementWhoseStartTagHoldsTheCaret()
    {
        string view = Lf(Head + """

              <Grid>
                <Button Content="OK" Template="{StaticResource Old}"><Button.Style><Style /></Button.Style>Text</Button>
              </Grid>
            </Window>
            """);
        var button = TemplateCopyTarget.Find(view, view.IndexOf("Content", StringComparison.Ordinal));
        Assert.NotNull(button);
        Assert.Equal(("Button", TemplateCopyTarget.Presentation, "{StaticResource Old}"), (button.LocalName, button.NamespaceUri, button.Template));
        Assert.True(button.HasStyleElement);
        Assert.False(button.HasTemplateElement);
        Assert.True(button.IsFrameworkType);
        Assert.False(button.IsRoot);
        Assert.True(TemplateCopyTarget.Find(view, 1)!.IsRoot);
        Assert.Null(TemplateCopyTarget.Find(view, view.IndexOf("Button.Style", StringComparison.Ordinal)));
        Assert.Null(TemplateCopyTarget.Find(view, view.IndexOf("Text<", StringComparison.Ordinal)));
        Assert.Null(TemplateCopyTarget.Find(view[..^3], 1));
        Assert.False(TemplateCopyTarget.Find("<l:Card xmlns:l=\"clr-namespace:Demo\" />", 2)!.IsFrameworkType);
    }

    [Fact]
    public void KeysAreSuggestedNumberedAndCheckedAgainstTheDictionary()
    {
        Assert.Equal("ButtonTemplate2", TemplateCopyKeys.Suggest("Button", TemplateCopyKind.Template, ["ButtonTemplate1"]));
        Assert.Equal("ComboBoxStyle1", TemplateCopyKeys.Suggest("ComboBox", TemplateCopyKind.Style, []));
        Assert.Equal("This file already has a resource 'Accent'.", TemplateCopyKeys.Problem("Accent", false, "Button", ["Accent"], "This file"));
        Assert.Equal("Enter a key.", TemplateCopyKeys.Problem(" ", false, "Button", [], "This file"));
        Assert.NotNull(TemplateCopyKeys.Problem("Two words", false, "Button", [], "This file"));
        Assert.NotNull(TemplateCopyKeys.Problem("{x:Null}", false, "Button", [], "This file"));
        Assert.Null(TemplateCopyKeys.Problem("Panel.Accent", false, "Button", ["Accent"], "This file"));
        Assert.NotNull(TemplateCopyKeys.Problem(null, true, "Button", ["{x:Type p:Button}"], "App.xaml"));
        Assert.Null(TemplateCopyKeys.Problem(null, true, "Button", ["{x:Type ToggleButton}"], "App.xaml"));
    }

    [Fact]
    public void ACopyToTheFileCreatesItsResourcesBeforeTheContentAndPointsTheButtonAtIt()
    {
        string view = Lf(Head + """

              <Grid>
                <Button Content="OK" />
              </Grid>
            </Window>
            """);
        var plan = Plan(view, "<Button", TemplateCopyDestinationKind.Root);

        Assert.Null(plan.Error);
        var edits = Assert.Single(plan.Edits);
        Assert.Equal((ViewPath, 7L), (edits.Path, edits.Version));
        string after = Apply(view, edits);
        Assert.Equal(Lf(Head + """

              <Window.Resources>
                <ControlTemplate x:Key="ButtonTemplate1" TargetType="{x:Type Button}">
                  <Border Background="{TemplateBinding Panel.Background}" Name="border">
                    <ContentPresenter />
                  </Border>
                </ControlTemplate>
              </Window.Resources>
              <Grid>
                <Button Content="OK" Template="{StaticResource ButtonTemplate1}" />
              </Grid>
            </Window>
            """), after);
        Assert.NotNull(plan.Open);
        Assert.Equal(after.IndexOf("<ControlTemplate", StringComparison.Ordinal), plan.Open.Start);
        Assert.Equal((3, 5), (plan.Open.Line, plan.Open.Column));
        Assert.Empty(plan.Notes);
    }

    [Fact]
    public void AnExistingDictionaryGetsTheCopyAfterItsEntriesAndADuplicateKeyIsRefused()
    {
        string view = Lf(Head + """

              <Window.Resources>
                <SolidColorBrush x:Key="Accent" Color="Red" />
              </Window.Resources>
              <Button Template="{StaticResource Old}" />
            </Window>
            """);
        string after = Apply(view, Assert.Single(Plan(view, "<Button", TemplateCopyDestinationKind.Root).Edits));
        Assert.Contains(Lf("""
                <SolidColorBrush x:Key="Accent" Color="Red" />
                <ControlTemplate x:Key="ButtonTemplate1" TargetType="{x:Type Button}">
            """), after);
        Assert.Contains("<Button Template=\"{StaticResource ButtonTemplate1}\" />", after);
        Assert.Contains("Replaces Template=\"{StaticResource Old}\"", Assert.Single(Plan(view, "<Button", TemplateCopyDestinationKind.Root).Notes));

        var duplicate = Plan(view, "<Button", TemplateCopyDestinationKind.Root, key: "Accent");
        Assert.Equal("This file already has a resource 'Accent'.", duplicate.Error);
        Assert.Empty(duplicate.Edits);
    }

    [Fact]
    public void TheElementsOwnResourcesAreCreatedInsideItAndReferencedDynamically()
    {
        string view = Lf(Head + """

              <Button Content="OK" />
            </Window>
            """);
        var plan = Plan(view, "<Button", TemplateCopyDestinationKind.Element);
        string after = Apply(view, Assert.Single(plan.Edits));
        Assert.Contains(Lf("""
              <Button Content="OK" Template="{DynamicResource ButtonTemplate1}">
                <Button.Resources>
                  <ControlTemplate x:Key="ButtonTemplate1" TargetType="{x:Type Button}">
            """), after);
        Assert.Contains(Lf("""
                </Button.Resources>
              </Button>
            </Window>
            """), after);
        Assert.Contains("DynamicResource", Assert.Single(plan.Notes));
    }

    [Fact]
    public void AnExistingTemplatePropertyElementIsRemovedAndTheResourcesGoAfterTheOtherPropertyElements()
    {
        string view = Lf(Head + """

              <Button>
                <Button.ToolTip>Tip</Button.ToolTip>
                <Button.Template>
                  <ControlTemplate />
                </Button.Template>
                <TextBlock Text="OK" />
              </Button>
            </Window>
            """);
        var plan = Plan(view, "<Button>", TemplateCopyDestinationKind.Element);
        Assert.Null(plan.Error);
        string after = Apply(view, Assert.Single(plan.Edits));
        Assert.DoesNotContain("<Button.Template>", after);
        Assert.Contains(Lf("""
                <Button.ToolTip>Tip</Button.ToolTip>
                <Button.Resources>
            """), after);
        Assert.Contains(Lf("""
                </Button.Resources>
                <TextBlock Text="OK" />
            """), after);
        Assert.Contains(plan.Notes, note => note.Contains("<Button.Template>", StringComparison.Ordinal));
    }

    [Fact]
    public void ACopyToAppXamlGoesIntoItsDictionaryAfterTheMergedOnesAndChangesTheViewInTheSameChange()
    {
        string app = Lf("""
            <Application x:Class="Demo.App" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Application.Resources>
                    <ResourceDictionary>
                        <ResourceDictionary.MergedDictionaries>
                            <ResourceDictionary Source="Themes/Colors.xaml" />
                        </ResourceDictionary.MergedDictionaries>
                    </ResourceDictionary>
                </Application.Resources>
            </Application>
            """);
        string view = Lf(Head + """

              <Button Content="OK" />
            </Window>
            """);
        var plan = Plan(view, "<Button", TemplateCopyDestinationKind.File, writer: TemplateCopySamples.ButtonTemplate, file: new(AppPath, app, 0));

        Assert.Null(plan.Error);
        Assert.Equal([ViewPath, AppPath], plan.Edits.Select(edit => edit.Path));
        Assert.Equal(0, plan.Edits[1].Version);
        Assert.Contains("Template=\"{StaticResource ButtonTemplate1}\"", Apply(view, plan.Edits[0]));
        string after = Apply(app, plan.Edits[1]);
        Assert.Contains(Lf("""
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:s="clr-namespace:System;assembly=mscorlib">
            """), after);
        Assert.Contains(Lf("""
                        </ResourceDictionary.MergedDictionaries>
                        <ControlTemplate x:Key="ButtonTemplate1" TargetType="{x:Type Button}">
                            <Border
            """).TrimEnd(), after);
        Assert.Equal(AppPath, plan.Open!.Path);
        Assert.Equal(after.IndexOf("<ControlTemplate", StringComparison.Ordinal), plan.Open.Start);
        Assert.True(TemplateCopyPlanner.IsMerged(Path.Combine(Folder, "Themes", "Colors.xaml"), [app]));
        Assert.False(TemplateCopyPlanner.IsMerged(Path.Combine(Folder, "Themes", "Buttons.xaml"), [app, view]));
    }

    [Fact]
    public void AStyleForEveryButtonSetsNoAttributeAndIsRefusedWhereOneExists()
    {
        string view = Lf(Head + """

              <Window.Resources>
                <Style TargetType="{x:Type ToggleButton}" />
              </Window.Resources>
              <Button Style="{StaticResource Plain}" />
            </Window>
            """);
        var plan = Plan(view, "<Button", TemplateCopyDestinationKind.Root, key: null, kind: TemplateCopyKind.Style, writer: TemplateCopySamples.ButtonStyle);
        Assert.Null(plan.Error);
        string after = Apply(view, Assert.Single(plan.Edits));
        Assert.Contains("<Style TargetType=\"{x:Type Button}\">", after);
        Assert.Contains("<Button Style=\"{StaticResource Plain}\" />", after);
        Assert.Contains("sets its own Style", Assert.Single(plan.Notes));

        Assert.Equal(["{x:Type ToggleButton}", "{x:Type Button}"], TemplateCopyPlanner.Keys(after, 0, TemplateCopyDestinationKind.Root));
        var again = Plan(after, "<Button", TemplateCopyDestinationKind.Root, key: null, kind: TemplateCopyKind.Style, writer: TemplateCopySamples.ButtonStyle);
        Assert.Contains("already has a style for every Button", again.Error);
        Assert.NotNull(Plan(view, "<Button", TemplateCopyDestinationKind.Element, key: null, kind: TemplateCopyKind.Style, writer: TemplateCopySamples.ButtonStyle).Error);
    }

    [Fact]
    public void InADictionaryTheCopyGoesBeforeTheEntryThatUsesItAndKeepsTheFilesLineEndings()
    {
        string dictionary = """
            <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <SolidColorBrush x:Key="Accent" Color="Red" />
              <DataTemplate x:Key="Row">
                <Button Content="{Binding}" />
              </DataTemplate>
            </ResourceDictionary>
            """.ReplaceLineEndings("\r\n");
        var plan = Plan(dictionary, "<Button", TemplateCopyDestinationKind.Root);
        string after = Apply(dictionary, Assert.Single(plan.Edits));
        Assert.Contains("""
              <SolidColorBrush x:Key="Accent" Color="Red" />
              <ControlTemplate x:Key="ButtonTemplate1" TargetType="{x:Type Button}">
            """.ReplaceLineEndings("\r\n"), after);
        Assert.Contains("""
              </ControlTemplate>
              <DataTemplate x:Key="Row">
            """.ReplaceLineEndings("\r\n"), after);
        Assert.DoesNotContain("\n", after.Replace("\r\n", "", StringComparison.Ordinal));
        Assert.Equal(["Accent", "ButtonTemplate1", "Row"], TemplateCopyPlanner.Keys(after, 0, TemplateCopyDestinationKind.Root));
    }

    [Fact]
    public void AnEmptySelfClosingDictionaryIsOpenedAndAnUnreadableFileIsRefused()
    {
        string empty = """<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" />""";
        string view = Lf(Head + "\n  <Button />\n</Window>");
        var plan = Plan(view, "<Button", TemplateCopyDestinationKind.File, file: new(Path.Combine(Folder, "Buttons.xaml"), empty, 3));
        string after = Apply(empty, plan.Edits[1]);
        Assert.StartsWith(empty[..^3] + ">\n    <ControlTemplate x:Key=\"ButtonTemplate1\"", after);
        Assert.EndsWith("</ControlTemplate>\n</ResourceDictionary>", after);

        var broken = Plan(view, "<Button", TemplateCopyDestinationKind.File, file: new(Path.Combine(Folder, "Broken.xaml"), "<ResourceDictionary>", 0));
        Assert.Contains("Broken.xaml is not well-formed XAML", broken.Error);
    }

    [Fact]
    public void AControlWrittenWithAWpfPrefixUnderAnotherDefaultNamespaceGetsThePrefixOnItsReference()
    {
        string view = Lf("""
            <p:Window xmlns:p="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns="urn:other">
              <p:Button Content="OK" />
            </p:Window>
            """);
        foreach (var (destination, extension) in new[] { (TemplateCopyDestinationKind.Root, "StaticResource"), (TemplateCopyDestinationKind.Element, "DynamicResource") })
        {
            var plan = Plan(view, "<p:Button", destination);
            Assert.Null(plan.Error);
            string after = Apply(view, Assert.Single(plan.Edits));
            Assert.Contains($"<p:Button Content=\"OK\" Template=\"{{p:{extension} ButtonTemplate1}}\"", after);
        }
    }
}
