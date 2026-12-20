using WpfStudio.Core.Packages;

namespace WpfStudio.Core.Tests.Packages;

/// <summary>The why-graph against real project.assets.json files written by restore (SDK 10.0.405).</summary>
public sealed class PackageAssetsGraphTests
{
    [Fact]
    public void ATransitivePackageNamesTheReferenceThatBringsItIn()
    {
        var graph = PackageAssetsGraph.Parse(PackageListTests.Data("assets-C.json"));
        Assert.Equal(["net10.0"], graph.Frameworks);
        Assert.False(graph.IsTopLevel("Newtonsoft.Json"));
        Assert.Equal(["WindowsAzure.Storage"], graph.BroughtInBy("newtonsoft.json"));
        var chain = Assert.Single(graph.Why("Newtonsoft.Json"));
        Assert.Equal("WindowsAzure.Storage 9.3.3 → Newtonsoft.Json 10.0.2", chain.Text);
    }

    [Fact]
    public void EveryFrameworkOfAMultiTargetingProjectIsReadAndDirectReferencesComeFirst()
    {
        var graph = PackageAssetsGraph.Parse(PackageListTests.Data("assets-A.json"));
        Assert.Equal(["net10.0", "net8.0"], graph.Frameworks.Order(StringComparer.Ordinal));
        Assert.True(graph.IsTopLevel("Newtonsoft.Json"));
        // The project references it, and WindowsAzure.Storage asks for it too; the direct reference is the shortest answer.
        var chains = graph.Why("Newtonsoft.Json");
        Assert.Equal("Newtonsoft.Json 12.0.1", chains[0].Text);
        Assert.Contains(chains, chain => chain.Text == "WindowsAzure.Storage 9.3.3 → Newtonsoft.Json 12.0.1");
        Assert.Equal(["WindowsAzure.Storage"], graph.BroughtInBy("Newtonsoft.Json"));
        Assert.Empty(graph.Why("Not.In.The.Graph"));
    }

    [Fact]
    public void TransitivePackagesListTheirParentsAndFrameworks()
    {
        var rows = PackageAssetsGraph.Parse(PackageListTests.Data("assets-A.json")).TransitivePackages();
        Assert.DoesNotContain(rows, row => row.Id is "Newtonsoft.Json" or "System.Net.Http" or "WindowsAzure.Storage");
        var platforms = rows.Single(row => row.Id == "Microsoft.NETCore.Platforms");
        Assert.Equal("1.1.0", platforms.Version);
        Assert.Equal(["System.Net.Http", "WindowsAzure.Storage"], platforms.BroughtInBy);
        // Only net10.0 restores the OpenSSL runtime package, as `dotnet list package --include-transitive` shows too.
        Assert.Equal(["net10.0"], rows.Single(row => row.Id == "runtime.native.System.Security.Cryptography.OpenSsl").Frameworks);
        Assert.Equal(PackageListTests.Data("transitive-A.json").Split("\"resolvedVersion\"").Length - 1 - 6, rows.Sum(row => row.Frameworks.Count));
    }

    [Fact]
    public void ProjectReferencesCountAsTopLevel()
    {
        const string json = """
            {"version":3,"targets":{"net10.0":{
              "Lib/1.0.0":{"type":"project","dependencies":{"Serilog":"4.0.0"}},
              "Serilog/4.0.0":{"type":"package"}},
              "net10.0/win-x64":{"Other/1.0.0":{"type":"package"}}},
             "projectFileDependencyGroups":{"net10.0":[]}}
            """;
        var graph = PackageAssetsGraph.Parse(json);
        Assert.Equal(["net10.0"], graph.Frameworks);
        Assert.Equal(["Lib"], graph.BroughtInBy("Serilog"));
    }

    [Fact]
    public async Task SettingsDefaultToNotContactingAnythingAndRoundTrip()
    {
        var directory = Path.Combine(Path.GetTempPath(), "package-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new PackageSettingsStore(directory);
            Assert.False((await store.LoadAsync()).CheckVulnerabilitiesOnOpen);
            await store.SaveAsync(new() { CheckVulnerabilitiesOnOpen = true });
            Assert.True((await store.LoadAsync()).CheckVulnerabilitiesOnOpen);
            await System.IO.File.WriteAllTextAsync(Path.Combine(directory, "packages.json"), "{ damaged");
            Assert.False((await store.LoadAsync()).CheckVulnerabilitiesOnOpen);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
