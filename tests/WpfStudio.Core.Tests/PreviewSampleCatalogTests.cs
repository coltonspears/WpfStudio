using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Tests;

public sealed class PreviewSampleCatalogTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("wpfstudio-samples-").FullName;
    private string File => Path.Combine(_directory, PreviewSampleCatalog.FileName);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task ValuesAreReadAsTextWhateverTheyAreWrittenAs()
    {
        await System.IO.File.WriteAllTextAsync(File, """
            {
              // One value stands for a list of one.
              "version": 1,
              "values": { "Order.Customer": ["Ada", "Grace"], "Total": [19.5, 240], "IsPaid": true, "Note": null, }
            }
            """);
        var catalog = await PreviewSampleCatalog.LoadAsync(_directory);
        Assert.Null(catalog.Warning);
        Assert.Equal(["Order.Customer=Ada|Grace", "Total=19.5|240", "IsPaid=true", "Note="], catalog.Values.Select(value => value.Member + "=" + string.Join('|', value.Values)));
    }

    [Theory]
    [InlineData("[]", "is not a JSON object")]
    [InlineData("""{ "version": 2 }""", "version is not 1")]
    [InlineData("""{ "version": 1, "values": { "Order.Customer.Name": "Ada" } }""", "does not name a member")]
    [InlineData("""{ "version": 1, "values": { "Order": { "Name": "Ada" } } }""", "are not text")]
    [InlineData("""{ "version": 1, "values": { "Total": 1, "Total": 2 } }""", "was not used")]
    [InlineData("{", "was not used")]
    public async Task AFileThatCannotBeReadIsReportedAndNeverReplaced(string text, string expected)
    {
        await System.IO.File.WriteAllTextAsync(File, text);
        var catalog = await PreviewSampleCatalog.LoadAsync(_directory);
        Assert.Empty(catalog.Values);
        Assert.Contains(expected, catalog.Warning, StringComparison.Ordinal);
        await Assert.ThrowsAnyAsync<Exception>(() => PreviewSampleCatalog.SaveAsync(_directory, [new("Total", ["1"])]));
        Assert.Equal(text, await System.IO.File.ReadAllTextAsync(File));
    }

    [Fact]
    public async Task SavingReplacesTheMembersNamedAndKeepsTheRest()
    {
        await PreviewSampleCatalog.SaveAsync(_directory, [new("Order.Customer", ["Ada"]), new("Total", ["19.5"])]);
        string path = await PreviewSampleCatalog.SaveAsync(_directory, [new("order.customer", ["Grace", "Zoë"]), new("Total", []), new("Status", ["Paid"])]);
        Assert.Equal(File, path);
        var catalog = await PreviewSampleCatalog.LoadAsync(_directory);
        Assert.Equal(["Order.Customer=Grace|Zoë", "Status=Paid"], catalog.Values.Select(value => value.Member + "=" + string.Join('|', value.Values)));
        Assert.Contains("Zoë", await System.IO.File.ReadAllTextAsync(File), StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewSampleCatalog.SaveAsync(_directory, [new("not a member", ["1"])]));
    }

    [Fact]
    public async Task AProjectWithoutTheFileHasNoValues()
    {
        Assert.Equal((File, 0, null), (await PreviewSampleCatalog.LoadAsync(_directory)) is var catalog ? (catalog.Path, catalog.Values.Count, catalog.Warning) : default);
        Assert.Null((await PreviewSampleCatalog.LoadAsync(null)).Path);
    }
}
