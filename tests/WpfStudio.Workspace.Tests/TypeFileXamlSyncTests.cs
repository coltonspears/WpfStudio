namespace WpfStudio.Workspace.Tests;

/// <summary>The XAML side of syncing namespaces: xmlns declarations and x:Class follow the types that move, or the file says why not.</summary>
public sealed class TypeFileXamlSyncTests
{
    // App.CustomerView and App.OrderView move to App.Views; App.Settings stays; Lib.Card moves to Lib.Controls.
    private static string? Moved(string assembly, string space, string name) => (assembly, space, name) switch
    {
        ("App", "App", "CustomerView" or "OrderView" or "MainWindow") => "App.Views",
        ("App", "App", "Other") => "App.Others",
        ("App", "App", "LocalizeExtension") => "App.Markup",
        ("Lib", "Lib", "Card") => "Lib.Controls",
        _ => null
    };

    private static string Rewrite(string xaml, string assembly = "App")
    {
        var (edits, problems) = TypeFileXamlSync.Rewrite(xaml, assembly, Moved);
        Assert.Empty(problems);
        return TypeFileFixture.Apply(xaml, edits);
    }

    [Fact]
    public void AnXmlnsOfMovedTypesNamesTheirNewNamespace() =>
        Assert.Equal("""<Grid xmlns:local="clr-namespace:App.Views"><local:CustomerView /><local:OrderView /></Grid>""",
            Rewrite("""<Grid xmlns:local="clr-namespace:App"><local:CustomerView /><local:OrderView /></Grid>"""));

    [Fact]
    public void AnXmlnsWithAnAssemblyFollowsTypesOfThatAssembly() =>
        Assert.Equal("""<Grid xmlns:lib="clr-namespace:Lib.Controls;assembly=Lib"><lib:Card /></Grid>""",
            Rewrite("""<Grid xmlns:lib="clr-namespace:Lib;assembly=Lib"><lib:Card /></Grid>"""));

    [Fact]
    public void AnXmlnsOfAnotherAssemblyIsLeftAlone() =>
        Assert.Equal("""<Grid xmlns:other="clr-namespace:App;assembly=Other"><other:CustomerView /></Grid>""",
            Rewrite("""<Grid xmlns:other="clr-namespace:App;assembly=Other"><other:CustomerView /></Grid>"""));

    [Fact]
    public void UsesInMarkupExtensionsAttachedPropertiesAndTypeValuesCount()
    {
        var xaml = """<Grid xmlns:v="clr-namespace:App" v:CustomerView.Mode="A"><DataTemplate DataType="{x:Type v:OrderView}" /></Grid>""";
        Assert.Equal(["CustomerView", "OrderView"], TypeFileXamlSync.Uses(xaml, "v").Order());
        Assert.Contains("clr-namespace:App.Views", Rewrite(xaml));
    }

    [Fact]
    public void XClassFollowsItsCodeBehind() =>
        Assert.Equal("""<Window x:Class="App.Views.MainWindow" />""", Rewrite("""<Window x:Class="App.MainWindow" />"""));

    [Fact]
    public void AnXmlnsWithoutMovedTypesIsLeftAlone() =>
        Assert.Equal("""<Grid xmlns:local="clr-namespace:App"><local:Settings /></Grid>""", Rewrite("""<Grid xmlns:local="clr-namespace:App"><local:Settings /></Grid>"""));

    [Fact]
    public void APrefixWithTypesThatMoveAndTypesThatStayIsAProblem()
    {
        var (edits, problems) = TypeFileXamlSync.Rewrite("""<Grid xmlns:local="clr-namespace:App"><local:CustomerView /><local:Settings /></Grid>""", "App", Moved);
        Assert.Empty(edits);
        var problem = Assert.Single(problems);
        Assert.Equal(["CustomerView"], problem.Types);
        Assert.Contains("Settings", problem.Reason);
    }

    [Fact]
    public void APrefixWhoseTypesGoToDifferentNamespacesIsAProblem()
    {
        var (_, problems) = TypeFileXamlSync.Rewrite("""<Grid xmlns:local="clr-namespace:App"><local:CustomerView /><local:Other /></Grid>""", "App", Moved);
        Assert.Contains("different namespaces", Assert.Single(problems).Reason);
    }

    [Fact]
    public void AMarkupExtensionWrittenWithoutItsSuffixFollowsItsType() =>
        Assert.Equal("""<Grid xmlns:local="clr-namespace:App.Markup"><TextBlock Text="{local:Localize Title}" /></Grid>""",
            Rewrite("""<Grid xmlns:local="clr-namespace:App"><TextBlock Text="{local:Localize Title}" /></Grid>"""));

    [Fact]
    public void AMarkupExtensionThatMovesBesideATypeThatStaysIsAProblemNamingTheExtension()
    {
        var (edits, problems) = TypeFileXamlSync.Rewrite("""<Grid xmlns:local="clr-namespace:App"><local:Settings Text="{local:Localize Title}" /></Grid>""", "App", Moved);
        Assert.Empty(edits);
        Assert.Equal(["LocalizeExtension"], Assert.Single(problems).Types);
    }

    [Fact]
    public void AnElementIsNotTakenForAMarkupExtension()
    {
        // <local:Localize /> is an element, so it names Localize, which stays, and not LocalizeExtension.
        var (edits, problems) = TypeFileXamlSync.Rewrite("""<Grid xmlns:local="clr-namespace:App"><local:Localize /></Grid>""", "App", Moved);
        Assert.Empty(edits);
        Assert.Empty(problems);
    }
}
