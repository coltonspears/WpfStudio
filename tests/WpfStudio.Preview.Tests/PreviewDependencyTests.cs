using System.IO;
using System.Text.Json;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Preview.Tests;

public sealed class PreviewDependencyTests
{
    [Theory]
    [InlineData("/PreviewDependency.Controls;component/Theme/Shared.xaml")]
    [InlineData("pack://application:,,,/PreviewDependency.Controls;component/Theme/Shared.xaml")]
    public async Task ReferencedAssemblyPackDictionaryLoadsInSourcePreview(string resourceUri)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "CompiledFixture");
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        string source = $$"""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <Grid.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries>
                <ResourceDictionary Source="{{resourceUri}}"/>
              </ResourceDictionary.MergedDictionaries></ResourceDictionary></Grid.Resources>
              <TextBlock Name="Subject" Text="Shared theme" Foreground="{StaticResource DependencyAccent}"/>
            </Grid>
            """;
        var snapshot = await client.RenderAsync(new("C:/preview/View.xaml", source, 1, 400, 300,
            Path.Combine(directory, "WpfStudio.PreviewFixture.dll"), directory, ApplicationResourcePath: null));
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(d => d.Message)));
        var node = Assert.Single(snapshot.Nodes, node => node.Name == "Subject");
        Assert.Contains((await client.InspectAsync(new(snapshot.Version, node.Id))).Properties, property => property.Name == "Foreground" && property.Value == "#FF2468AC");
    }

    [Fact]
    public async Task DependencyRebuildRestartsSourceHostWhileOrdinarySourceEditsReuseIt()
    {
        string directory = Directory.CreateTempSubdirectory("WpfStudio-PreviewDependency-").FullName;
        try
        {
            CopyFixture(Path.Combine(AppContext.BaseDirectory, "DependencyFixture"), directory);
            await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
            const string source = "<control:DependencyButton xmlns:control='clr-namespace:PreviewDependency.Controls;assembly=PreviewDependency.Controls'/>";
            var request = new PreviewRequest("C:/preview/View.xaml", source, 1, 400, 300,
                Path.Combine(directory, "bin", "PreviewDependency.Controls.dll"), directory, ApplicationResourcePath: null);
            Assert.True((await client.RenderAsync(request)).Success);
            int first = client.ProcessId!.Value;
            Assert.True((await client.RenderAsync(request with { Text = source + " ", Version = 2 })).Success);
            Assert.Equal(first, client.ProcessId);
            string dependency = Path.Combine(directory, "bin", "PreviewDependency.Models.dll");
            File.WriteAllBytes(dependency, File.ReadAllBytes(dependency)); // No lock on the real project's outputs.
            File.SetLastWriteTimeUtc(dependency, DateTime.UtcNow.AddMinutes(1));
            Assert.True((await client.RenderAsync(request with { Version = 3 })).Success);
            Assert.NotEqual(first, client.ProcessId);
        }
        finally
        {
            Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(directory), ignoreCase: true);
            Directory.Delete(directory, true);
        }
    }

    private static void CopyFixture(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.EnumerateFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (string child in Directory.EnumerateDirectories(source)) CopyFixture(child, Path.Combine(destination, Path.GetFileName(child)));
    }

    [Fact]
    public async Task MissingRestoredPackageReportsHowToRecoverAndCanLoadAfterRestore()
    {
        string directory = Directory.CreateTempSubdirectory("WpfStudio-MissingPreviewDependency-").FullName;
        try
        {
            CopyFixture(Path.Combine(AppContext.BaseDirectory, "DependencyFixture"), directory);
            string assets = Path.Combine(directory, "obj", "project.assets.json");
            string originalAssets = File.ReadAllText(assets);
            File.WriteAllText(assets, JsonSerializer.Serialize(new
            {
                packageFolders = new Dictionary<string, object> { [Path.Combine(directory, "empty-cache")] = new { } }
            }));
            await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
            var request = new PreviewRequest("C:/preview/View.xaml",
                "<control:DependencyButton xmlns:control='clr-namespace:PreviewDependency.Controls;assembly=PreviewDependency.Controls'/>",
                1, 400, 300, Path.Combine(directory, "bin", "PreviewDependency.Controls.dll"), directory,
                ApplicationResourcePath: null);
            var failed = await client.RenderAsync(request);
            Assert.False(failed.Success);
            Assert.Contains(failed.Diagnostics, diagnostic => diagnostic.Message.Contains("CommunityToolkit.Mvvm")
                && diagnostic.Message.Contains("Restore and rebuild"));
            int first = client.ProcessId!.Value;
            File.WriteAllText(assets, originalAssets);
            var restored = await client.RenderAsync(request with { Version = 2 });
            Assert.True(restored.Success, string.Join("\n", restored.Diagnostics.Select(d => d.Message)));
            Assert.NotEqual(first, client.ProcessId);
        }
        finally
        {
            Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(directory), ignoreCase: true);
            Directory.Delete(directory, true);
        }
    }

    private const string DependencyButtonSource = "<control:DependencyButton xmlns:control='clr-namespace:PreviewDependency.Controls;assembly=PreviewDependency.Controls' Name='Subject'/>";
    private static bool LoadedFromSymbolDirectory(PreviewDiagnostic diagnostic) => diagnostic.Severity == "Information" && diagnostic.Message.Contains("from symbol directory", StringComparison.Ordinal);

    [Fact]
    public async Task ALibraryTheBuildDidNotCopyLoadsFromASymbolDirectoryAndEveryRenderSaysSo()
    {
        string directory = Directory.CreateTempSubdirectory("WpfStudio-SymbolDirectory-").FullName;
        try
        {
            CopyFixture(Path.Combine(AppContext.BaseDirectory, "DependencyFixture"), directory);
            // Beside the output, not in it: the control's own library is built, the one it needs is only in a folder of vendor libraries.
            string vendor = Directory.CreateDirectory(Path.Combine(directory, "vendor")).FullName;
            File.Move(Path.Combine(directory, "bin", "PreviewDependency.Models.dll"), Path.Combine(vendor, "PreviewDependency.Models.dll"));
            await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
            var request = new PreviewRequest("C:/preview/View.xaml", DependencyButtonSource, 1, 400, 300,
                Path.Combine(directory, "bin", "PreviewDependency.Controls.dll"), directory, ApplicationResourcePath: null);

            var failed = await client.RenderAsync(request);
            Assert.False(failed.Success);
            Assert.Contains(failed.Diagnostics, diagnostic => diagnostic.Message.Contains("'PreviewDependency.Models'", StringComparison.Ordinal)
                && diagnostic.Message.Contains("Settings > Symbol directories", StringComparison.Ordinal));
            Assert.DoesNotContain(failed.Diagnostics, LoadedFromSymbolDirectory);
            int first = client.ProcessId!.Value;

            // Listing the folder replaces the process, which had already failed to find the library.
            var listed = request with { Version = 2, SymbolDirectories = [vendor] };
            var found = await client.RenderAsync(listed);
            Assert.True(found.Success, string.Join("\n", found.Diagnostics.Select(d => d.Message)));
            int second = client.ProcessId!.Value;
            Assert.NotEqual(first, second);
            var properties = await client.InspectAsync(new(found.Version, Assert.Single(found.Nodes, node => node.Name == "Subject").Id));
            Assert.Contains(properties.Properties, p => p.Name == "Content" && p.Value == "Transitive package loaded");
            var loaded = Assert.Single(found.Diagnostics, LoadedFromSymbolDirectory);
            Assert.Contains("PreviewDependency.Models.dll", loaded.Message, StringComparison.Ordinal);
            Assert.Contains(vendor, loaded.Message, StringComparison.OrdinalIgnoreCase);

            // The library stays loaded for the life of the process, so a later render of it still says where it came from.
            var again = await client.RenderAsync(listed with { Version = 3, Text = DependencyButtonSource + " " });
            Assert.True(again.Success, string.Join("\n", again.Diagnostics.Select(d => d.Message)));
            Assert.Equal(second, client.ProcessId);
            Assert.Single(again.Diagnostics, LoadedFromSymbolDirectory);
        }
        finally
        {
            Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(directory), ignoreCase: true);
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task ReferencesNamedLaterReplaceTheProcessOnlyWhenAViewNeedsOneOfThem()
    {
        string directory = Directory.CreateTempSubdirectory("WpfStudio-LateReferences-").FullName;
        try
        {
            CopyFixture(Path.Combine(AppContext.BaseDirectory, "DependencyFixture"), directory);
            string vendor = Directory.CreateDirectory(Path.Combine(directory, "vendor")).FullName;
            string models = Path.Combine(vendor, "PreviewDependency.Models.dll");
            File.Move(Path.Combine(directory, "bin", "PreviewDependency.Models.dll"), models);
            await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
            var request = new PreviewRequest("C:/preview/View.xaml", "<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Name='Subject'/>", 1, 400, 300,
                Path.Combine(directory, "bin", "PreviewDependency.Controls.dll"), directory, ApplicationResourcePath: null);
            var plain = await client.RenderAsync(request);
            Assert.True(plain.Success, string.Join("\n", plain.Diagnostics.Select(d => d.Message)));
            Assert.False(plain.LacksLibraries);
            int first = client.ProcessId!.Value;

            // MSBuild has answered meanwhile. This view does without what it named.
            var known = request with { References = new([new(models, "PreviewDependency.Models.dll")], [vendor], []) };
            Assert.True((await client.RenderAsync(known with { Version = 2 })).Success);
            Assert.Equal(first, client.ProcessId);

            // This one does not, and is drawn at the first attempt all the same.
            var needing = await client.RenderAsync(known with { Version = 3, Text = DependencyButtonSource });
            Assert.True(needing.Success, string.Join("\n", needing.Diagnostics.Select(d => d.Message)));
            Assert.False(needing.LacksLibraries);
            int second = client.ProcessId!.Value;
            Assert.NotEqual(first, second);
            Assert.True((await client.RenderAsync(known with { Version = 4, Text = DependencyButtonSource + " " })).Success);
            Assert.Equal(second, client.ProcessId);

            // The process does not say when it missed resources in another language, so new ones count at once.
            string german = Path.Combine(Directory.CreateDirectory(Path.Combine(vendor, "de")).FullName, "PreviewDependency.Models.resources.dll");
            await File.WriteAllTextAsync(german, "only its name matters here");
            var localized = known with { References = known.References with { Assemblies = [.. known.References.Assemblies, new(german, "de/PreviewDependency.Models.resources.dll")] } };
            Assert.True((await client.RenderAsync(localized with { Version = 5, Text = DependencyButtonSource })).Success);
            int third = client.ProcessId!.Value;
            Assert.NotEqual(second, third);

            // So does a reference that is gone.
            Assert.False((await client.RenderAsync(request with { Version = 6, Text = DependencyButtonSource })).Success);
            Assert.NotEqual(third, client.ProcessId);
        }
        finally
        {
            Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(directory), ignoreCase: true);
            Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData("<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Width='wide'/>", false)]
    [InlineData("<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'", false)]
    [InlineData("<v:Badge xmlns:v='clr-namespace:Vendor;assembly=Vendor.Controls'/>", true)]
    [InlineData("<v:Badge xmlns:v='http://schemas.vendor.example/wpf'/>", true)]
    public async Task AFailedViewSaysWhetherItLacksALibrary(string text, bool lacks)
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        string fixture = Path.Combine(AppContext.BaseDirectory, "CompiledFixture");
        var snapshot = await client.RenderAsync(new("C:/preview/View.xaml", text, 1, 400, 300, Path.Combine(fixture, "WpfStudio.PreviewFixture.dll"), fixture));
        Assert.False(snapshot.Success);
        Assert.Equal(lacks, snapshot.LacksLibraries);
    }

    [Fact]
    public async Task TheBuildOutputsCopyOfALibraryWinsOverASymbolDirectorys()
    {
        string directory = Directory.CreateTempSubdirectory("WpfStudio-SymbolDirectory-").FullName;
        try
        {
            CopyFixture(Path.Combine(AppContext.BaseDirectory, "DependencyFixture"), directory);
            string vendor = Directory.CreateDirectory(Path.Combine(directory, "vendor")).FullName;
            File.Copy(Path.Combine(directory, "bin", "PreviewDependency.Models.dll"), Path.Combine(vendor, "PreviewDependency.Models.dll"));
            await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
            var snapshot = await client.RenderAsync(new("C:/preview/View.xaml", DependencyButtonSource, 1, 400, 300,
                Path.Combine(directory, "bin", "PreviewDependency.Controls.dll"), directory, ApplicationResourcePath: null, SymbolDirectories: [vendor]));
            Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(d => d.Message)));
            Assert.DoesNotContain(snapshot.Diagnostics, LoadedFromSymbolDirectory);
        }
        finally
        {
            Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(directory), ignoreCase: true);
            Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData("clr-namespace:PreviewDependency.Controls;assembly=PreviewDependency.Controls")]
    [InlineData("urn:wpfstudio:dependency-controls")]
    public async Task ColdSourcePreviewResolvesReferencedControlBeforeSuppressingItsEvents(string xmlns)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "CompiledFixture");
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        string source = $"<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:controls='{xmlns}'><controls:DependencyButton Name='Subject' Click='HandlerOmittedInSource'/></Grid>";
        var snapshot = await client.RenderAsync(new("C:/preview/View.xaml", source, 1, 400, 300,
            Path.Combine(directory, "WpfStudio.PreviewFixture.dll"), directory, ApplicationResourcePath: null));
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(d => d.Message)));
        var button = Assert.Single(snapshot.Nodes, node => node.Name == "Subject");
        Assert.Equal(source.IndexOf("<controls:DependencyButton", StringComparison.Ordinal), button.Source!.Start);
        Assert.Contains(snapshot.Diagnostics, d => d.Message.Contains("HandlerOmittedInSource"));
        var properties = await client.InspectAsync(new(snapshot.Version, button.Id));
        Assert.Contains(properties.Properties, p => p.Name == "Content" && p.Value == "Transitive package loaded");
    }

    [Fact]
    public async Task ClassLibraryPreviewResolvesRestoredTransitivePackagesAbsentFromItsOutput()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "DependencyFixture");
        Assert.False(File.Exists(Path.Combine(directory, "bin", "CommunityToolkit.Mvvm.dll")), "Fixture must retain the SDK's ordinary class-library output.");
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        const string source = "<control:DependencyButton xmlns:control='clr-namespace:PreviewDependency.Controls;assembly=PreviewDependency.Controls' Name='Subject'/>";
        var snapshot = await client.RenderAsync(new("C:/preview/View.xaml", source, 1, 400, 300,
            Path.Combine(directory, "bin", "PreviewDependency.Controls.dll"), directory, ApplicationResourcePath: null));
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(d => d.Message)));
        var properties = await client.InspectAsync(new(snapshot.Version, snapshot.Nodes[0].Id));
        Assert.Contains(properties.Properties, p => p.Name == "Content" && p.Value == "Transitive package loaded");
    }
}
