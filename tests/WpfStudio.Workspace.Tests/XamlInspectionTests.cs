using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

/// <summary>Checks and edits that read nothing but the markup, and importing a type the markup names but cannot reach.</summary>
public sealed class XamlInspectionTests
{
    private const string Root = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private static readonly Lazy<CSharpCompilation> Fixture = new(CreateCompilation);

    // ------------------------------------------------------------------ Grid checks

    [Fact]
    public void CellsOutsideTheGridAreReportedAtTheirNumber()
    {
        var text = Lines($"""
            <Grid {Root}>
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto" />
                    <RowDefinition />
                </Grid.RowDefinitions>
                <TextBlock Grid.Row="1" />
                <TextBlock Grid.Row="2" />
                <TextBlock Grid.Column="1" />
                <TextBlock Grid.RowSpan="3" />
                <TextBlock Grid.Row="-1" Grid.ColumnSpan="0" />
            </Grid>
            """);

        Assert.Equal(
            [("XAMLGRID001", "Warning", "2"), ("XAMLGRID002", "Info", "3"), ("XAMLGRID003", "Error", "-1"), ("XAMLGRID001", "Warning", "1"), ("XAMLGRID003", "Error", "0")],
            XamlInspections.Analyze("View.xaml", text).Select(issue => (issue.Id, issue.Severity, text.Substring(issue.Start, issue.Length))));
        var outside = XamlInspections.Analyze("View.xaml", text)[0];
        Assert.Equal(7, outside.Line);
        Assert.Contains("lands in row 1", outside.Message);
    }

    [Theory]
    // Bound, resource-based and code-filled Grids may hold any number of rows.
    [InlineData("<Grid ROOT x:Name=\"board\"><TextBlock Grid.Row=\"4\" /></Grid>")]
    [InlineData("<Grid ROOT><TextBlock Grid.Row=\"{Binding Row}\" /></Grid>")]
    [InlineData("<Grid ROOT RowDefinitions=\"{StaticResource FormRows}\"><TextBlock Grid.Row=\"4\" /></Grid>")]
    [InlineData("<Grid ROOT xmlns:v=\"urn:vendor\"><Grid.RowDefinitions><v:RowPair /></Grid.RowDefinitions><TextBlock Grid.Row=\"1\" /></Grid>")]
    // .NET 10's list of sizes declares rows as well as elements do.
    [InlineData("<Grid ROOT RowDefinitions=\"Auto, *, 2*\"><TextBlock Grid.Row=\"2\" /></Grid>")]
    // Another Grid's children, and markup that is still being typed.
    [InlineData("<StackPanel ROOT><TextBlock Grid.Row=\"3\" /></StackPanel>")]
    [InlineData("<Grid ROOT><TextBlock Grid.Row=\"3\" ></Grid>")]
    public void NothingIsReportedWhereTheMarkupDoesNotSettleIt(string text) =>
        Assert.DoesNotContain(XamlInspections.Analyze("View.xaml", text.Replace("ROOT", Root)), issue => issue.Id.StartsWith("XAMLGRID", StringComparison.Ordinal));

    // ------------------------------------------------------------------ Grid edits

    [Fact]
    public void InsertingARowMovesEverythingBelowItAndStretchesWhatCrossesIt()
    {
        var text = Lines($"""
            <Grid {Root}>
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto" />
                    <Row$$Definition Height="*" />
                    <RowDefinition Height="40" />
                </Grid.RowDefinitions>
                <TextBlock Text="Title" />
                <ListBox Grid.Row="1" />
                <Border Grid.RowSpan="2" />
                <Button Grid.Row="2" Grid.Column="1" />
            </Grid>
            """);

        Assert.Equal(["Insert row above", "Insert row below", "Remove row 1"], Titles(text));
        Assert.Equal(Lines($"""
            <Grid {Root}>
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto" />
                    <RowDefinition Height="Auto" />
                    <RowDefinition Height="*" />
                    <RowDefinition Height="40" />
                </Grid.RowDefinitions>
                <TextBlock Text="Title" />
                <ListBox Grid.Row="2" />
                <Border Grid.RowSpan="3" />
                <Button Grid.Row="3" Grid.Column="1" />
            </Grid>
            """), Apply(text, "Insert row above"));
        Assert.Contains("<ListBox Grid.Row=\"1\" />", Apply(text, "Insert row below"));
        Assert.Contains("<Border Grid.RowSpan=\"2\" />", Apply(text, "Insert row below"));
        Assert.Contains("<Button Grid.Row=\"3\" Grid.Column=\"1\" />", Apply(text, "Insert row below"));
    }

    [Fact]
    public void RemovingARowKeepsItsElementsAndShortensWhatCrossedIt()
    {
        var text = Lines($"""
            <Grid {Root}>
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto" />
                    <RowDefinition Height="*" /> $$
                    <RowDefinition Height="40" />
                </Grid.RowDefinitions>
                <ListBox Grid.Row="1" />
                <Border Grid.Row="0" Grid.RowSpan="2" />
                <Border Grid.RowSpan="3" />
                <Button Grid.Row="2" />
            </Grid>
            """).Replace(" $$", "").Replace("<RowDefinition Height=\"*\"", "<RowDef$$inition Height=\"*\"");

        Assert.Equal(Lines($"""
            <Grid {Root}>
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto" />
                    <RowDefinition Height="40" />
                </Grid.RowDefinitions>
                <ListBox Grid.Row="1" />
                <Border Grid.Row="0" />
                <Border Grid.RowSpan="2" />
                <Button Grid.Row="1" />
            </Grid>
            """), Apply(text, "Remove row 1"));
    }

    [Fact]
    public void RemovingTheLastColumnMovesItsElementsBackAndRemovingTheOnlyOneRemovesTheList()
    {
        var two = $"<Grid {Root}><Grid.ColumnDefinitions><ColumnDefinition /><Column$$Definition /></Grid.ColumnDefinitions><Button Grid.Column=\"1\" /></Grid>";
        Assert.Equal($"<Grid {Root}><Grid.ColumnDefinitions><ColumnDefinition /></Grid.ColumnDefinitions><Button Grid.Column=\"0\" /></Grid>", Apply(two, "Remove column 1"));

        var one = Lines($"""
            <Grid {Root}>
                <Grid.ColumnDefinitions>
                    <ColumnDef$$inition />
                </Grid.ColumnDefinitions>
                <Button />
            </Grid>
            """);
        Assert.Equal(Lines($"""
            <Grid {Root}>
                <Button />
            </Grid>
            """), Apply(one, "Remove column 0"));
    }

    [Fact]
    public void InsertingBeforeTheFirstRowNumbersElementsThatHadNoNumber()
    {
        var text = $"<p:Grid xmlns:p=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><p:Grid.RowDefinitions><p:Row$$Definition /></p:Grid.RowDefinitions><p:Button /></p:Grid>";
        Assert.Equal("<p:Grid xmlns:p=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><p:Grid.RowDefinitions><p:RowDefinition Height=\"Auto\" /><p:RowDefinition /></p:Grid.RowDefinitions><p:Button p:Grid.Row=\"1\" /></p:Grid>",
            Apply(text, "Insert row above"));
    }

    [Fact]
    public void TheListOfSizesIsEditedInPlace()
    {
        var text = $"<Grid {Root} ColumnDefinitions=\"Auto, $$*, 2*\"><Button Grid.Column=\"1\" /><Button Grid.Column=\"2\" /></Grid>";
        Assert.Equal($"<Grid {Root} ColumnDefinitions=\"Auto, Auto, *, 2*\"><Button Grid.Column=\"2\" /><Button Grid.Column=\"3\" /></Grid>", Apply(text, "Insert column to the left"));
        Assert.Equal($"<Grid {Root} ColumnDefinitions=\"Auto, *, Auto, 2*\"><Button Grid.Column=\"1\" /><Button Grid.Column=\"3\" /></Grid>", Apply(text, "Insert column to the right"));
        Assert.Equal($"<Grid {Root} ColumnDefinitions=\"Auto, 2*\"><Button Grid.Column=\"1\" /><Button Grid.Column=\"1\" /></Grid>", Apply(text, "Remove column 1"));
    }

    [Fact]
    public void ACellOutsideTheGridOffersTheRowsItNeedsOrTheLastOneThereIs()
    {
        var text = Lines($"""
            <Grid {Root}>
                <Grid.RowDefinitions>
                    <RowDefinition />
                </Grid.RowDefinitions>
                <Button Grid.Row="$$2" />
            </Grid>
            """);
        Assert.Equal(["Add 2 rows so that row 2 exists", "Change Grid.Row to 0"], Titles(text));
        Assert.Empty(XamlInspections.Analyze("View.xaml", Apply(text, "Add 2 rows so that row 2 exists")));
        Assert.Contains("<Button Grid.Row=\"0\" />", Apply(text, "Change Grid.Row to 0"));

        var none = Lines($"""
            <Grid {Root}>
                <Button Grid.Row="$$1" />
            </Grid>
            """);
        Assert.Equal(Lines($"""
            <Grid {Root}>
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto" />
                    <RowDefinition />
                </Grid.RowDefinitions>
                <Button Grid.Row="1" />
            </Grid>
            """), Apply(none, "Define 2 rows"));
    }

    [Fact]
    public void TheGridItselfOffersItsFirstAndNextDefinitions()
    {
        var text = Lines($"""
            <Gr$$id {Root}>
                <Grid.RowDefinitions>
                    <RowDefinition />
                </Grid.RowDefinitions>
                <Button />
            </Grid>
            """);
        Assert.Equal(["Add row", "Define columns"], Titles(text));
        Assert.Contains("        <RowDefinition />\n        <RowDefinition Height=\"Auto\" />\n", Apply(text, "Add row"));
        Assert.Contains("    <Grid.ColumnDefinitions>\n        <ColumnDefinition Width=\"Auto\" />\n        <ColumnDefinition />\n    </Grid.ColumnDefinitions>\n", Apply(text, "Define columns"));
    }

    [Fact]
    public void ABoundCellWithholdsEditsThatWouldLeaveItBehind() =>
        Assert.Empty(Titles($"<Grid {Root}><Grid.RowDefinitions><Row$$Definition /></Grid.RowDefinitions><Button Grid.Row=\"{{Binding Row}}\" /></Grid>"));

    // ------------------------------------------------------------------ Namespace aliases

    [Fact]
    public void UnusedAliasesAreReportedAndRemovedWithTheirLine()
    {
        var text = Lines("""
            <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                         xmlns:vendor="urn:vendor"
                         xmlns:u$$i="clr-namespace:Shop.Ui"
                         xmlns:vm="clr-namespace:Shop.ViewModels"
                         xmlns:old="clr-namespace:Shop.Old"
                         mc:Ignorable="vendor">
                <DataTemplate DataType="{x:Type vm:CustomerViewModel}" />
            </UserControl>
            """);

        var issues = XamlInspections.Analyze("View.xaml", text.Replace("$$", ""));
        Assert.Equal(["xmlns:ui=\"clr-namespace:Shop.Ui\"", "xmlns:old=\"clr-namespace:Shop.Old\""], issues.Select(issue => text.Replace("$$", "").Substring(issue.Start, issue.Length)));
        Assert.All(issues, issue => Assert.Equal(("XAMLNS001", "Info"), (issue.Id, issue.Severity)));
        Assert.Equal(["Remove unused namespace alias 'ui'", "Remove all 2 unused namespace aliases"], Titles(text));
        var one = Apply(text, "Remove unused namespace alias 'ui'");
        Assert.Contains("xmlns:vendor=\"urn:vendor\"\n             xmlns:vm=", one);
        var all = Apply(text, "Remove all 2 unused namespace aliases");
        Assert.Contains("xmlns:vm=\"clr-namespace:Shop.ViewModels\"\n             mc:Ignorable", all);
        Assert.Empty(XamlInspections.Analyze("View.xaml", all));
    }

    [Theory]
    [InlineData("<Style TargetType=\"ui:Card\" />")]
    [InlineData("<Setter Property=\"ui:Card.Header\" />")]
    [InlineData("<TextBlock Text=\"{Binding Path=(ui:Card.Header)}\" />")]
    [InlineData("<TextBlock ui:Card.Header=\"1\" />")]
    [InlineData("<!-- <ui:Card /> -->")]
    public void AnAliasIsUsedWhereverItIsWritten(string body) =>
        Assert.Empty(XamlInspections.Analyze("View.xaml", $"<StackPanel {Root} xmlns:ui=\"clr-namespace:Shop.Ui\">{body}</StackPanel>"));

    // ------------------------------------------------------------------ Imports

    [Fact]
    public void AnUnknownElementIsImportedWithItsClosingTagAndPropertyElements()
    {
        var text = Lines("""
            <Window x:Class="Shop.MainWindow"
                    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Cust$$omerCard>
                    <CustomerCard.Header>Hello</CustomerCard.Header>
                </CustomerCard>
            </Window>
            """);

        Assert.Equal(["Import views:CustomerCard from Shop.Views"], ImportTitles(text));
        Assert.Equal(Lines("""
            <Window x:Class="Shop.MainWindow"
                    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:views="clr-namespace:Shop.Views">
                <views:CustomerCard>
                    <views:CustomerCard.Header>Hello</views:CustomerCard.Header>
                </views:CustomerCard>
            </Window>
            """), Import(text, "Import views:CustomerCard from Shop.Views"));
    }

    [Fact]
    public void AnAliasTheDocumentHasIsPreferredAndATypedOneIsKept()
    {
        Assert.Equal(["Use v:CustomerCard"], ImportTitles($"<Grid {Root} xmlns:v=\"clr-namespace:Shop.Views\"><Customer$$Card /></Grid>"));

        // An alias without a declaration is not well-formed XML; the name typed for it is the one that gets declared.
        var typed = $"<Grid {Root}><cards:Customer$$Card /></Grid>";
        Assert.Equal($"<Grid {Root} xmlns:cards=\"clr-namespace:Shop.Views\"><cards:CustomerCard /></Grid>", Import(typed, "Import cards:CustomerCard from Shop.Views"));

        // One that is declared for something else is not declared twice.
        var taken = $"<Grid {Root} xmlns:views=\"clr-namespace:Other\"><views:Customer$$Card /></Grid>";
        Assert.Equal(["Import views2:CustomerCard from Shop.Views"], ImportTitles(taken));
    }

    [Theory]
    [InlineData("<DataTemplate DataType=\"{x:Type Customer$$ViewModel}\" />", "{x:Type vm:CustomerViewModel}")]
    [InlineData("<DataTemplate DataType=\"{x:Type vm:Customer$$ViewModel}\" />", "{x:Type vm:CustomerViewModel}")]
    [InlineData("<Style TargetType=\"Customer$$ViewModel\" />", "TargetType=\"vm:CustomerViewModel\"")]
    [InlineData("<TextBlock Text=\"{Binding Source={x:Static Customer$$ViewModel.Default}}\" />", "{Binding Source={x:Static vm:CustomerViewModel.Default}}")]
    public void TypesNamedInValuesAreImportedToo(string body, string expected)
    {
        // "viewmodels" is what its namespace suggests; a name typed with an alias keeps that alias.
        var text = $"<Grid {Root}>{body}</Grid>";
        var title = Assert.Single(ImportTitles(text));
        Assert.Contains(expected, Import(text, title).Replace("viewmodels:", "vm:"));
    }

    [Fact]
    public void AReferencedLibraryIsImportedThroughTheNamespaceItPublishes() =>
        Assert.Contains("xmlns:widgets=\"urn:widgets\"", Import($"<Grid {Root}><Ga$$uge /></Grid>", "Import widgets:Gauge from Vendor.Widgets in VendorWidgets"));

    [Theory]
    [InlineData("<But$$ton />")] // Resolves already.
    [InlineData("<NoSuch$$Thing />")]
    [InlineData("<Abstract$$Card />")] // Cannot be created from markup.
    public void NothingIsOfferedWhereAnImportWouldNotHelp(string body) => Assert.Empty(ImportTitles($"<Grid {Root}>{body}</Grid>"));

    // ------------------------------------------------------------------ Helpers

    private static string Lines(string text) => text.Replace("\r\n", "\n");

    private static IReadOnlyList<XamlCodeAction> Actions(string marked) =>
        XamlInspections.GetCodeActions("View.xaml", marked.Remove(marked.IndexOf("$$", StringComparison.Ordinal), 2), marked.IndexOf("$$", StringComparison.Ordinal), 3);

    private static IReadOnlyList<XamlCodeAction> Imports(string marked) =>
        XamlTypeImports.GetCodeActions("View.xaml", marked.Remove(marked.IndexOf("$$", StringComparison.Ordinal), 2), marked.IndexOf("$$", StringComparison.Ordinal), 3, Fixture.Value);

    private static IEnumerable<string> Titles(string marked) => Actions(marked).Select(action => action.Title);
    private static IEnumerable<string> ImportTitles(string marked) => Imports(marked).Select(action => action.Title);
    private static string Apply(string marked, string title) => Edited(marked, Actions(marked), title);
    private static string Import(string marked, string title) => Edited(marked, Imports(marked), title);

    private static string Edited(string marked, IReadOnlyList<XamlCodeAction> actions, string title)
    {
        var action = Assert.Single(actions, action => action.Title == title);
        Assert.Equal(3, action.Edit.Version);
        var text = marked.Replace("$$", "");
        int end = text.Length;
        foreach (var edit in action.Edit.Edits.OrderByDescending(edit => edit.Start))
        {
            Assert.True(edit.Start + edit.Length <= end, "Edits must not overlap.");
            text = text.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.NewText);
            end = edit.Start;
        }
        Assert.True(XamlInspections.IsWellFormed(text, default), text);
        return text;
    }

    private static CSharpCompilation CreateCompilation()
    {
        var wpf = Directory.GetFiles(WindowsDesktopReferences.Directory(), "*.dll");
        var names = wpf.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(path => !names.Contains(Path.GetFileName(path)))
            .Concat(wpf).Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)).ToArray();
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
        var vendor = CSharpCompilation.Create("VendorWidgets", [CSharpSyntaxTree.ParseText("""
            [assembly: System.Windows.Markup.XmlnsDefinition("urn:widgets", "Vendor.Widgets")]
            namespace Vendor.Widgets { public class Gauge : System.Windows.Controls.Control { } }
            """)], references, options);
        using var output = new MemoryStream();
        Assert.True(vendor.Emit(output).Success);
        return CSharpCompilation.Create("Shop", [CSharpSyntaxTree.ParseText("""
            namespace Shop.Views
            {
                public class CustomerCard : System.Windows.Controls.ContentControl { public object? Header { get; set; } }
                public abstract class AbstractCard : System.Windows.Controls.ContentControl { }
            }
            namespace Shop.ViewModels { public class CustomerViewModel { public static CustomerViewModel Default { get; } = new(); } }
            """)], references.Append(MetadataReference.CreateFromImage(output.ToArray())), options);
    }
}
