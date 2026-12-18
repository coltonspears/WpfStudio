using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Find References reads what every XAML file's bindings refer to, and keeps that for as long as the project's compilation lives. These
/// cases change one input at a time with the compilation left as it is (a resource dictionary, the view's own text) and then the
/// compilation, and check that each answer follows the change rather than repeating the one before.
/// </summary>
public sealed class PerfPassXamlOccurrenceCacheTests
{
    private const string Models = """
        namespace Fixture;
        public sealed class Customer { public string Name { get; set; } = "Ada"; }
        public sealed class Order { public string Name { get; set; } = "Draft"; public string Title { get; set; } = "Draft"; }
        """;

    private static string Dictionary(string type) => $$"""
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:m="clr-namespace:Fixture">
            <m:{{type}} x:Key="Current" />
        </ResourceDictionary>
        """;

    private static string View(string member) => $$"""
        <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
            <UserControl.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source="Data.xaml" /></ResourceDictionary.MergedDictionaries></ResourceDictionary></UserControl.Resources>
            <TextBlock Text="{Binding Source={StaticResource Current}, Path={{member}}}" />
        </UserControl>
        """;

    [Fact]
    public async Task ReferencesFromXamlFollowItsResourcesItsTextAndTheCompilation()
    {
        string directory = Path.Combine(Path.GetTempPath(), "WpfStudio-OccurrenceCache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string project = Path.Combine(directory, "Fixture.csproj"), view = Path.Combine(directory, "View.xaml"),
            data = Path.Combine(directory, "Data.xaml"), model = Path.Combine(directory, "Models.cs");
        await File.WriteAllTextAsync(project, """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF></PropertyGroup></Project>""");
        await File.WriteAllTextAsync(view, View("Name"));
        await File.WriteAllTextAsync(data, Dictionary("Customer"));
        await File.WriteAllTextAsync(model, Models);
        var client = new WorkspaceClient();
        try
        {
            Assert.Equal(0, (await new BuildService().RunAsync(new BuildRequest(project, BuildOperation.Restore))).ExitCode);
            var loaded = await client.LoadAsync(new LoadWorkspaceRequest(project, "Release"));
            Assert.DoesNotContain(loaded.Issues, issue => issue.Severity == "Error");
            int customerName = Models.IndexOf("string Name", StringComparison.Ordinal) + "string ".Length + 1;
            int orderName = Models.IndexOf("string Name", customerName, StringComparison.Ordinal) + "string ".Length + 1;
            int inView = View("Name").IndexOf("Path=Name", StringComparison.Ordinal) + "Path=".Length;

            async Task<bool> ViewUses(int position, IReadOnlyList<XamlDocumentOverlay>? overlays = null, string? text = null, long version = 0)
            {
                var result = await client.FindSymbolReferencesAsync(new(model, position, version, text, project, overlays));
                Assert.True(result.SymbolFound);
                return result.Locations.Any(location => location.Path == view && location.Start == inView);
            }

            Assert.True(await ViewUses(customerName));
            Assert.True(await ViewUses(customerName));
            Assert.False(await ViewUses(orderName));

            // The dictionary now declares an Order: the same view text, under the same compilation, refers to Order.Name.
            XamlDocumentOverlay[] order = [new(data, Dictionary("Order"), 7)];
            Assert.False(await ViewUses(customerName, order));
            Assert.True(await ViewUses(orderName, order));
            // And back.
            Assert.True(await ViewUses(customerName));
            Assert.False(await ViewUses(orderName));

            // The view's own text no longer names the property.
            XamlDocumentOverlay[] renamed = [new(view, View("Nmae"), 3)];
            Assert.False(await ViewUses(customerName, renamed));
            Assert.True(await ViewUses(customerName));

            // A new compilation: Customer.Name is declared one character later.
            string edited = Models.Replace("public sealed class Customer {", "public sealed class Customer  {", StringComparison.Ordinal);
            Assert.True((await client.UpdateDocumentAsync(new(model, edited, 5, Analyze: false))).Accepted);
            Assert.True(await ViewUses(customerName + 1, text: edited, version: 5));
            Assert.True(await ViewUses(orderName + 1, order, edited, 5));
        }
        finally
        {
            await client.DisposeAsync();
            Directory.Delete(directory, recursive: true);
        }
    }
}
