using WpfStudio.Contracts;
using WpfStudio.PreviewHost;

namespace WpfStudio.Preview.Tests;

/// <summary>The states of generated sample data, its seed, and the project's own values.</summary>
[Collection("WPF preview")]
public sealed class DesignSampleStateTests(PreviewFixture fixture)
{
    private const string Markup = """
        <Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
              xmlns:d='http://schemas.microsoft.com/expression/blend/2008' xmlns:mc='http://schemas.openxmlformats.org/markup-compatibility/2006' mc:Ignorable='d'
              xmlns:sample='clr-namespace:WpfStudio.Preview.Tests;assembly=WpfStudio.Preview.Tests'
              Name='Root' d:DataContext='{d:DesignInstance Type=sample:DesignOrdersViewModel}'>
          <ListBox Name='Orders' ItemsSource='{Binding Orders}' DisplayMemberPath='Product' VirtualizingPanel.IsVirtualizing='False'/>
          <TextBlock Name='Count' Text='{Binding OrderCount}'/>
          <TextBlock Name='Title' Text='{Binding Title}'/>
          <CheckBox Name='Busy' IsChecked='{Binding IsBusy}'/>
        </Grid>
        """;

    private Task<PreviewSnapshot> Render(PreviewSampleSettings? sample, string markup = Markup) =>
        fixture.Engine.RenderAsync(new("C:/preview/Samples.xaml", markup, 1, 480, 360, Sample: sample), default);

    private async Task<string> Value(PreviewSnapshot snapshot, string name, string property = "Text")
    {
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message)));
        var inspection = await fixture.Engine.InspectAsync(new(snapshot.Version, snapshot.Nodes.First(node => node.Name == name).Id), default);
        return Assert.Single(inspection.Properties, candidate => candidate.Name == property).Value;
    }

    private static int Items(PreviewSnapshot snapshot) => snapshot.Nodes.Count(node => node.Type == "System.Windows.Controls.ListBoxItem");

    [Theory]
    [InlineData(PreviewSampleState.Typical, null, 5, "False")]
    [InlineData(PreviewSampleState.Empty, null, 0, "False")]
    [InlineData(PreviewSampleState.Many, null, 100, "False")]
    [InlineData(PreviewSampleState.LongText, null, 5, "False")]
    [InlineData(PreviewSampleState.Busy, null, 0, "True")]
    [InlineData(PreviewSampleState.Error, null, 5, "False")]
    [InlineData(PreviewSampleState.Typical, 12, 12, "False")]
    [InlineData(PreviewSampleState.Many, 0, 0, "False")]
    public async Task AStateDecidesHowManyItemsAreShownAndWhetherTheViewIsBusy(PreviewSampleState state, int? count, int items, string busy)
    {
        var snapshot = await Render(new(state, ItemCount: count));
        Assert.Equal(items, Items(snapshot));
        Assert.Equal(items.ToString(System.Globalization.CultureInfo.InvariantCulture), await Value(snapshot, "Count"));
        Assert.Equal(busy, await Value(snapshot, "Busy", "IsChecked"));
        Assert.NotEqual("", await Value(snapshot, "Title"));
    }

    [Fact]
    public async Task TheMembersFilledAreListedWithTheirTypesAndValues()
    {
        var snapshot = await Render(null);
        var members = Assert.Single(snapshot.DesignData!).Members!;
        var product = Assert.Single(members, member => member.Key == "DesignOrder.Product");
        Assert.Equal(("string", false, 5), (product.Type, product.IsCustom, product.Values.Count));
        Assert.Contains(members, member => member is { Key: "DesignOrdersViewModel.IsBusy", Type: "bool" } && member.Values is ["false"]);
        Assert.Contains(members, member => member.Key == "DesignOrder.Amount" && member.Type == "decimal");
    }

    [Fact]
    public async Task TheProjectsOwnValuesAreShownInOrderAndAWrongOneIsReported()
    {
        var snapshot = await Render(new(Values: [new("designorder.product", ["Espresso", "Flat white"]), new("DesignOrdersViewModel.Title", ["Coffee orders"]), new("Amount", ["a lot"])]));
        Assert.Equal("Coffee orders", await Value(snapshot, "Title"));
        var product = Assert.Single(snapshot.DesignData!.SelectMany(data => data.Members!), member => member.Name == "Product");
        Assert.True(product.IsCustom);
        Assert.Equal(["Espresso", "Flat white", "Espresso", "Flat white", "Espresso"], product.Values);
        Assert.Contains(snapshot.Diagnostics, diagnostic => diagnostic.Message == "The sample value 'a lot' for DesignOrder.Amount is not a double, so a generated value is shown.");
    }

    [Fact]
    public async Task ASeedShowsOtherValuesOfTheSameKindAndTheSameOnesEveryTime()
    {
        string first = await Value(await Render(new(Seed: 1)), "Title");
        Assert.NotEqual(first, await Value(await Render(null), "Title"));
        Assert.Equal(first, await Value(await Render(new(Seed: 1)), "Title"));
    }

    [Fact]
    public async Task UntypedSampleItemsFollowTheStateToo()
    {
        const string markup = """
            <ListBox xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:d='http://schemas.microsoft.com/expression/blend/2008'
                     xmlns:mc='http://schemas.openxmlformats.org/markup-compatibility/2006' mc:Ignorable='d' d:ItemsSource='{d:SampleData ItemCount=3}' DisplayMemberPath='Customer'/>
            """;
        Assert.Equal(3, Items(await Render(null, markup)));
        Assert.Equal(0, Items(await Render(new(PreviewSampleState.Empty), markup)));
        var named = await Render(new(Values: [new("Customer", ["Ada", "Grace"])]), markup);
        var customer = Assert.Single(Assert.Single(named.DesignData!).Members!);
        Assert.Equal(("Customer", "Ada, Grace, Ada"), (customer.Key, string.Join(", ", customer.Values)));
    }

    [Fact]
    public void AStateSpeaksOnlyForTheMembersItIsAbout()
    {
        DesignSampleData typical = new(), error = new(new(PreviewSampleState.Error)), busy = new(new(PreviewSampleState.Busy)), empty = new(new(PreviewSampleState.Empty)), text = new(new(PreviewSampleState.LongText));
        // An error is told only when there is one, and an item of a list of errors always is one.
        Assert.Equal("", typical.Text("ErrorMessage", "Orders", 0));
        Assert.NotEqual("", error.Text("ErrorMessage", "Orders", 0));
        Assert.NotEqual("", typical.Text("Error", null, 0));
        Assert.True(error.Flag("HasErrors", "Orders", 0));
        Assert.False(typical.Flag("HasErrors", "Orders", 0));
        Assert.True(busy.Flag("IsLoading", "Orders", 0));
        Assert.False(busy.Flag("IsNotBusy", "Orders", 0));
        Assert.False(empty.Flag("HasItems", "Orders", 0));
        Assert.True(empty.Flag("IsEmpty", "Orders", 0));
        Assert.False(empty.Flag("HasErrors", "Orders", 0));
        Assert.Equal(0, empty.Number("OrderCount", "Orders", 0, "int"));
        Assert.Equal(1001, empty.Number("CustomerId", "Orders", 0, "int"));
        Assert.True(text.Number("Total", "Orders", 0, "decimal") > 1_000_000);
        Assert.True(text.Text("Customer", "Order", 0).Length > 2 * typical.Text("Customer", "Order", 0).Length);
        // What has a form of its own keeps it.
        Assert.Equal(typical.Text("AccentColor", "Order", 0), text.Text("AccentColor", "Order", 0));
        Assert.Contains("@", text.Text("Email", "Customer", 0), StringComparison.Ordinal);
        Assert.Equal(DayOfWeek.Monday, busy.Enum(typeof(DayOfWeek), "Day", "Orders", 1));
        Assert.Equal(SampleStage.Running, busy.Enum(typeof(SampleStage), "Stage", "Orders", 0));
        Assert.Equal(SampleStage.Failed, error.Enum(typeof(SampleStage), "Stage", "Orders", 0));
    }

    private enum SampleStage { None, Done, Running, Failed }
}
