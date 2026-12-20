using WpfStudio.Core.Text;
using WpfStudio.Core.Wpf;
using WpfStudio.Core.Wpf.XamlToolbox;

namespace WpfStudio.Core.Tests;

public sealed class XamlToolboxTests
{
    private const string View = "<UserControl x:Class=\"Shop.Views.CustomerView\"\n             xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n             xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n    <Grid>\n        <TextBlock Text=\"{Binding Name}\" />\n        \n    </Grid>\n</UserControl>\n";

    [Fact]
    public void EveryEntryIsAValidSnippetWithAUniqueIdAndAPreview()
    {
        var all = XamlToolboxCatalog.All;
        Assert.Equal(all.Count, all.Select(control => control.Id).Distinct(StringComparer.Ordinal).Count());
        foreach (var category in Enum.GetValues<XamlToolboxCategory>().Where(category => category != XamlToolboxCategory.ThisProject))
            Assert.Contains(all, control => control.Category == category);
        foreach (var control in all)
        {
            var body = XamlToolboxCatalog.Render(control, XamlToolboxBindings.None, "Grid");
            Assert.DoesNotContain("%", body, StringComparison.Ordinal);
            Assert.Single(SnippetCatalog.Parse(body).OfType<SnippetCaret>());
            var preview = XamlToolboxCatalog.Preview(body);
            Assert.StartsWith("<", preview, StringComparison.Ordinal);
            Assert.DoesNotContain("$", preview, StringComparison.Ordinal);
            // The preview is well-formed XAML once its prefixes are declared.
            var wrapped = "<Root xmlns=\"urn:p\" xmlns:x=\"urn:x\" xmlns:local=\"urn:l\">" + preview + "</Root>";
            System.Xml.Linq.XDocument.Parse(wrapped);
        }
    }

    [Fact]
    public void NoTemplateUsesANameTheSnippetParserReserves()
    {
        var bindings = XamlToolboxCatalog.Bindings("ShopViewModel",
            [new("Customers", "ObservableCollection<Customer>"), new("SelectedCustomer", "Customer?"), new("Search", "string")],
            [new("FullName", "string")]);
        foreach (var control in XamlToolboxCatalog.All)
        foreach (var body in new[] { XamlToolboxCatalog.Render(control, XamlToolboxBindings.None, "Grid"), XamlToolboxCatalog.Render(control, bindings, "Grid") })
        {
            var parts = SnippetCatalog.Parse(body);
            // "selected" is the editor's selection and "end" the caret, whatever default they are given; "classname" is filled in.
            Assert.Empty(parts.OfType<SnippetSelection>());
            Assert.Single(parts.OfType<SnippetCaret>());
            Assert.DoesNotContain(parts.OfType<SnippetField>(), field => field.Name is "selected" or "end" or "classname");
            Assert.DoesNotContain("$end=", body, StringComparison.Ordinal);
        }

        foreach (var id in new[] { "ComboBox", "ListBox", "pattern:master-detail" })
        {
            var control = XamlToolboxCatalog.All.Single(control => control.Id == id);
            var body = XamlToolboxCatalog.Render(control, bindings, "Grid");
            Assert.Contains("SelectedItem=\"{Binding SelectedCustomer}\"", XamlToolboxCatalog.Preview(body), StringComparison.Ordinal);
            var plan = XamlToolboxInsertion.Plan("<Grid>\n    \n</Grid>", 11, body);
            Assert.Contains("SelectedItem=\"{Binding SelectedCustomer}\"", plan.Text, StringComparison.Ordinal);
            Assert.Contains(SnippetCatalog.Parse(body).OfType<SnippetField>(), field => field.Default == "SelectedCustomer");
        }
        var detail = XamlToolboxCatalog.Render(XamlToolboxCatalog.All.Single(control => control.Id == "pattern:master-detail"), bindings, "Grid");
        Assert.Contains("Content=\"{Binding SelectedCustomer}\"", XamlToolboxCatalog.Preview(detail), StringComparison.Ordinal);
    }

    [Fact]
    public void BindingsUseTheViewModelsMembersAndPlaceholdersOtherwise()
    {
        var dataGrid = XamlToolboxCatalog.All.Single(control => control.Id == "DataGrid");
        var placeholder = XamlToolboxCatalog.Preview(XamlToolboxCatalog.Render(dataGrid, XamlToolboxBindings.None));
        Assert.Contains("ItemsSource=\"{Binding Items}\"", placeholder, StringComparison.Ordinal);
        Assert.Contains("Binding=\"{Binding Name}\"", placeholder, StringComparison.Ordinal);

        var bindings = XamlToolboxCatalog.Bindings("ShopViewModel",
            [new("IsBusy", "bool"), new("Customers", "ObservableCollection<Customer>"), new("Search", "string"), new("SaveCommand", "IAsyncRelayCommand"), new("SelectedCustomer", "Customer?")],
            [new("FullName", "string"), new("IsActive", "bool"), new("Orders", "List<Order>")]);
        Assert.Equal("Customers", bindings.Collection);
        Assert.Equal("Search", bindings.Text);
        Assert.Equal("SaveCommand", bindings.Command);
        Assert.Equal("IsBusy", bindings.Busy);
        Assert.Null(bindings.Flag);
        Assert.Equal("SelectedCustomer", bindings.Selected);
        var generated = XamlToolboxCatalog.Preview(XamlToolboxCatalog.Render(dataGrid, bindings));
        Assert.Contains("ItemsSource=\"{Binding Customers}\"", generated, StringComparison.Ordinal);
        Assert.Contains("<DataGridTextColumn Header=\"Full name\" Binding=\"{Binding FullName}\" />", generated, StringComparison.Ordinal);
        Assert.Contains("<DataGridCheckBoxColumn Header=\"Is active\" Binding=\"{Binding IsActive}\" />", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Orders", generated, StringComparison.Ordinal);
        var form = XamlToolboxCatalog.Preview(XamlToolboxCatalog.Render(XamlToolboxCatalog.All.Single(control => control.Id == "pattern:form-row"), bindings));
        Assert.Contains("<Label Content=\"Search:\" Target=\"{Binding ElementName=SearchBox}\" />", form, StringComparison.Ordinal);
        Assert.Contains("<TextBox x:Name=\"SearchBox\" Grid.Column=\"1\" Text=\"{Binding Search, UpdateSourceTrigger=PropertyChanged}\" />", form, StringComparison.Ordinal);
    }

    [Fact]
    public void ProbeAsksCompletionInsideABindingAtTheCaretAndReadsTheMembers()
    {
        var caret = View.IndexOf("        \n", StringComparison.Ordinal) + 8;
        var (text, position) = XamlToolboxBindingProbe.Members(View, caret);
        Assert.Equal("{Binding ", text[(position - 9)..position]);
        Assert.Equal("}\" />", text[position..(position + 5)]);
        var (items, itemPosition) = XamlToolboxBindingProbe.ItemMembers(View, caret, "Customers");
        Assert.Contains("<DataGrid ItemsSource=\"{Binding Customers}\">", items, StringComparison.Ordinal);
        Assert.Equal("<DataGridTextColumn Binding=\"{Binding ", items[(itemPosition - 38)..itemPosition]);
        var members = XamlToolboxBindingProbe.Parse([("Customers", "ObservableCollection<Customer> ShopViewModel.Customers"), ("Map", "Dictionary<string, int> ShopViewModel.Map"), ("Odd", "something else")]);
        Assert.Equal([new XamlToolboxMember("Customers", "ObservableCollection<Customer>"), new XamlToolboxMember("Map", "Dictionary<string, int>")], members);
    }

    [Theory]
    [InlineData("<Grid>|</Grid>", XamlToolboxCaretPlace.Content, "Grid")]
    [InlineData("<Grid><Button Content=\"a|b\" /></Grid>", XamlToolboxCaretPlace.AttributeValue, null)]
    [InlineData("<Grid><Button Content=\"{Binding |}\" /></Grid>", XamlToolboxCaretPlace.AttributeValue, null)]
    [InlineData("<Grid><Button |Content=\"ab\" /></Grid>", XamlToolboxCaretPlace.StartTag, null)]
    [InlineData("<Grid><Butt|on /></Grid>", XamlToolboxCaretPlace.StartTag, null)]
    [InlineData("<Grid><Button Content=\"a>b\" />|</Grid>", XamlToolboxCaretPlace.Content, "Grid")]
    [InlineData("<Grid></Gr|id>", XamlToolboxCaretPlace.EndTag, null)]
    [InlineData("<Grid><!-- a | b --></Grid>", XamlToolboxCaretPlace.Comment, null)]
    [InlineData("|<Grid></Grid>", XamlToolboxCaretPlace.OutsideRoot, null)]
    [InlineData("<Grid></Grid>\n|", XamlToolboxCaretPlace.OutsideRoot, null)]
    [InlineData("<Grid><Border.Background>|</Border.Background></Grid>", XamlToolboxCaretPlace.Content, "Border.Background")]
    [InlineData("<Grid>\n    <StackPanel>\n        <TextBlock />\n        |\n    </StackPanel>\n</Grid>", XamlToolboxCaretPlace.Content, "StackPanel")]
    public void ClassifiesTheCaret(string marked, XamlToolboxCaretPlace place, string? parent)
    {
        var caret = marked.IndexOf('|', StringComparison.Ordinal);
        var context = XamlToolboxCaret.Classify(marked.Remove(caret, 1), caret);
        Assert.Equal(place, context.Place);
        Assert.Equal(parent, context.Parent);
        Assert.Equal(place == XamlToolboxCaretPlace.Content, context.CanInsert);
        Assert.Equal(place == XamlToolboxCaretPlace.Content, context.Problem is null);
    }

    [Theory]
    [InlineData("<Border>|</Border>", false)]
    [InlineData("<Border>|<TextBlock /></Border>", true)]
    [InlineData("<Border><TextBlock />|</Border>", true)]
    [InlineData("<Border><Border.Background>Red</Border.Background>|</Border>", false)]
    [InlineData("<Button>Save|</Button>", true)]
    [InlineData("<Grid><TextBlock />|</Grid>", false)]
    [InlineData("<Window>\n    <Window.Resources />\n    |\n    <Grid>\n    </Grid>\n</Window>", true)]
    public void WarnsWhenAnElementThatTakesOneChildAlreadyHasOne(string marked, bool warns)
    {
        var caret = marked.IndexOf('|', StringComparison.Ordinal);
        var context = XamlToolboxCaret.Classify(marked.Remove(caret, 1), caret);
        Assert.True(context.CanInsert);
        Assert.Equal(warns, context.OneChildWarning is not null);
    }

    [Fact]
    public void PlainTextIsIndentedToTheCaretLineWithTheFilesLineBreaksAndSelectsTheFirstField()
    {
        var document = View.Replace("\n", "\r\n", StringComparison.Ordinal);
        var caret = document.IndexOf("        \r\n    </Grid>", StringComparison.Ordinal) + 8;
        var stack = XamlToolboxCatalog.All.Single(control => control.Id == "StackPanel");
        var plan = XamlToolboxInsertion.Plan(document, caret, XamlToolboxCatalog.Render(stack, XamlToolboxBindings.None));
        Assert.Equal(caret, plan.Offset);
        Assert.Equal("<StackPanel Orientation=\"Vertical\">\r\n            \r\n        </StackPanel>", plan.Text);
        Assert.Equal("Vertical", plan.Text.Substring(plan.SelectionStart, plan.SelectionLength));
        // The editor's snippet session indents and converts line breaks itself, so its body stays relative.
        Assert.Equal("<StackPanel Orientation=\"$orientation=Vertical$\">\n    $end$\n</StackPanel>", plan.SnippetBody);
    }

    [Fact]
    public void AnElementAfterTextOnTheCaretLineStartsALineOfItsOwn()
    {
        const string document = "<Window>\n\t<Grid>\n\t\t<StackPanel></StackPanel>\n\t</Grid>\n</Window>";
        var caret = document.IndexOf("<StackPanel>", StringComparison.Ordinal) + "<StackPanel>".Length;
        var border = XamlToolboxCatalog.All.Single(control => control.Id == "Border");
        var plan = XamlToolboxInsertion.Plan(document, caret, XamlToolboxCatalog.Render(border, XamlToolboxBindings.None));
        Assert.StartsWith("\n    <Border", plan.SnippetBody, StringComparison.Ordinal);
        Assert.EndsWith("</Border>\n", plan.SnippetBody, StringComparison.Ordinal);
        var result = document.Insert(caret, plan.Text);
        Assert.Contains("\t\t<StackPanel>\n\t\t\t<Border BorderBrush=\"Gray\" BorderThickness=\"1\" CornerRadius=\"4\" Padding=\"8\">\n\t\t\t\t\n\t\t\t</Border>\n\t\t</StackPanel>", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<A>\n  <B>\n    <C />\n  </B>\n</A>", "  ")]
    [InlineData("<A\n     x=\"1\">\n    <B />\n</A>", "    ")]
    [InlineData("<A>\n\t<B />\n</A>", "\t")]
    [InlineData("<A />", "    ")]
    public void DetectsTheIndentationUnitFromElementLines(string document, string unit) => Assert.Equal(unit, XamlToolboxInsertion.IndentUnit(document));

    [Fact]
    public void NamespacePrefixIsReusedOrDeclaredOnTheRootAlignedWithItsNeighbours()
    {
        var local = XamlToolboxNamespaces.Map(View, "Shop.Views")!;
        Assert.Equal("local", local.Prefix);
        var declared = View.Insert(local.Offset, local.Text);
        Assert.Contains("             xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n             xmlns:local=\"clr-namespace:Shop.Views\">", declared, StringComparison.Ordinal);
        var again = XamlToolboxNamespaces.Map(declared, "Shop.Views")!;
        Assert.False(again.AddsDeclaration);
        Assert.Equal("local", again.Prefix);

        var controls = XamlToolboxNamespaces.Map(declared, "Shop.Controls")!;
        Assert.Equal("controls", controls.Prefix);
        const string taken = "<Grid xmlns=\"p\" xmlns:controls=\"clr-namespace:Other\"></Grid>";
        var numbered = XamlToolboxNamespaces.Map(taken, "Shop.Controls")!;
        Assert.Equal("controls2", numbered.Prefix);
        Assert.Equal("<Grid xmlns=\"p\" xmlns:controls=\"clr-namespace:Other\" xmlns:controls2=\"clr-namespace:Shop.Controls\"></Grid>", taken.Insert(numbered.Offset, numbered.Text));
        var assembly = XamlToolboxNamespaces.Map("<Grid xmlns:c=\"clr-namespace:Shop.Controls;assembly=Shop\" />", "Shop.Controls")!;
        Assert.Equal("c", assembly.Prefix);
        Assert.False(assembly.AddsDeclaration);
        Assert.Null(XamlToolboxNamespaces.Map("<!-- only a comment -->", "Shop"));
    }

    [Fact]
    public void RecentEntriesComeFirstAndQueriesRankByMatchWithinCategories()
    {
        var all = XamlToolboxCatalog.All;
        var browse = XamlToolboxSearch.Rank(all, "", ["DataGrid", "missing", "Border"]);
        Assert.Equal(["DataGrid", "Border"], browse.TakeWhile(match => match.Group == XamlToolboxSearch.RecentGroup).Select(match => match.Control.Id));
        Assert.Equal("Layout", browse[2].Group);
        Assert.Equal(all.Count, browse.Count);

        var grid = XamlToolboxSearch.Rank(all, "grid", []);
        Assert.Equal("Grid", grid[0].Control.Id);
        Assert.Contains(grid, match => match.Control.Id == "DataGrid");
        Assert.DoesNotContain(grid, match => match.Control.Id == "Button");
        var recentFirst = XamlToolboxSearch.Rank(all, "grid", ["DataGrid"]);
        Assert.Equal("DataGrid", recentFirst[0].Control.Id);
        Assert.Equal(XamlToolboxSearch.RecentGroup, recentFirst[0].Group);
        Assert.Equal(["ListView"], XamlToolboxSearch.Rank(all, "list grid", []).Where(match => match.Control.Category == XamlToolboxCategory.Data).Select(match => match.Control.Id).Take(1));
        Assert.Empty(XamlToolboxSearch.Rank(all, "zzzz", []));
    }

    [Fact]
    public async Task RecentListPersistsAndSurvivesADamagedFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WpfStudioTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "xaml-toolbox-recent.json");
        try
        {
            var recent = new XamlToolboxRecent(path);
            await recent.LoadAsync();
            Assert.Empty(recent.Ids);
            await recent.UseAsync("Grid");
            await recent.UseAsync("Button");
            await recent.UseAsync("Grid");
            var reloaded = new XamlToolboxRecent(path);
            await reloaded.LoadAsync();
            Assert.Equal(["Grid", "Button"], reloaded.Ids);
            for (var i = 0; i < 30; i++) await reloaded.UseAsync("e" + i);
            Assert.Equal(XamlToolboxRecent.Capacity, reloaded.Ids.Count);
            await File.WriteAllTextAsync(path, "{ not json");
            var damaged = new XamlToolboxRecent(path);
            await damaged.LoadAsync();
            Assert.Empty(damaged.Ids);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void ProjectControlsAreTheProjectsUserControlsAndElementClasses()
    {
        var items = new[] { new WpfItem("UserControl", "Shop.Views.CustomerCard", "/p/Views/CustomerCard.xaml", 1), new WpfItem("Window", "Shop.MainWindow", "/p/MainWindow.xaml", 1), new WpfItem("UserControl", "Other.Elsewhere", "/q/Elsewhere.xaml", 1) };
        var texts = new Dictionary<string, string>
        {
            ["/p/Views/CustomerCard.xaml.cs"] = "namespace Shop.Views;\npublic partial class CustomerCard : UserControl { }",
            ["/p/Controls/Gauge.cs"] = "namespace Shop.Controls\n{\n    public class Gauge : Control { }\n    public sealed class BigGauge : Gauge { }\n    public abstract class GaugeBase : Control { }\n    public class Helper : object { }\n}",
            ["/p/MainWindow.xaml.cs"] = "namespace Shop;\npublic partial class MainWindow : Window { }",
            ["/q/Far.cs"] = "namespace Other;\npublic class Far : Control { }",
        };
        var controls = XamlToolboxSearch.ProjectControls(items, texts, path => path.StartsWith("/p/", StringComparison.Ordinal));
        Assert.Equal(["BigGauge", "CustomerCard", "Gauge"], controls.Select(control => control.Title));
        var gauge = controls.Single(control => control.Title == "Gauge");
        Assert.Equal("Shop.Controls", gauge.ClrNamespace);
        Assert.Equal("Custom control in Shop.Controls", gauge.Description);
        Assert.Equal("<controls:Gauge />", XamlToolboxCatalog.Preview(XamlToolboxCatalog.Render(gauge, XamlToolboxBindings.None, prefix: "controls")));
    }
}
