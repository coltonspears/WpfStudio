using System.Runtime.InteropServices;
using System.Text.Json;
using WpfStudio.Contracts;
using WpfStudio.PreviewDependencies;

namespace WpfStudio.Runtime.Tests;

public sealed class PreviewDependencyCatalogTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-DependencyCatalog-").FullName;

    [Fact]
    public void RuntimeAssetsUseExactPackageFolderAndCurrentArchitectureWithCulturePreserved()
    {
        var request = Fixture();
        var catalog = PreviewDependencyCatalog.Read(request);
        Assert.Contains(catalog.Assets, asset => asset.Source == Path.Combine(_root, "cache", "package", "1.2.3", "runtimes", "win-x64", "lib", "net10.0", "Library.dll"));
        Assert.DoesNotContain(catalog.Assets, asset => asset.Source.Contains("linux", StringComparison.Ordinal));
        Assert.DoesNotContain(catalog.Assets, asset => asset.Source.Contains("ref/", StringComparison.Ordinal));
        Assert.Contains(catalog.Assets, asset => asset.RelativePath.Replace('\\', '/') == "fr/Library.resources.dll");
        Assert.Contains(catalog.Assets, asset => asset.Native && asset.RelativePath == "runtimes/win-x64/native/native.dll");
    }

    [Fact]
    public void BuiltCopyLocalLibraryWinsAndMissingFileArrivalChangesTheFingerprint()
    {
        var request = Fixture();
        string built = Path.Combine(_root, "bin", "Library.dll");
        File.WriteAllText(built, "built override");
        var before = PreviewDependencyCatalog.Read(request);
        string fingerprint = before.Fingerprint();
        Assert.Contains(before.Assets, asset => asset.Source == built);
        string missing = before.Assets.Single(asset => asset.Native).Source;
        Directory.CreateDirectory(Path.GetDirectoryName(missing)!);
        File.WriteAllText(missing, "restored");
        Assert.NotEqual(fingerprint, PreviewDependencyCatalog.Read(request).Fingerprint());
    }

    [Theory]
    [InlineData("../outside.dll")]
    [InlineData("/absolute.dll")]
    [InlineData("C:/absolute.dll")]
    public void ManifestPathsCannotEscapeTheirDeclaredPackage(string path)
    {
        var request = Fixture(path);
        Assert.Throws<InvalidDataException>(() => PreviewDependencyCatalog.Read(request));
    }

    [Fact]
    public void HintPathReferencesOutsideTheOutputAreStagedAndTheirFolderIsWatched()
    {
        string lib = Directory.CreateDirectory(Path.Combine(_root, "lib")).FullName;
        string controls = Path.Combine(lib, "Vendor.Controls.dll");
        File.WriteAllText(controls, "controls");
        File.WriteAllText(Path.Combine(lib, "Vendor.Core.dll"), "core");
        string satellite = Directory.CreateDirectory(Path.Combine(lib, "de")).FullName;
        File.WriteAllText(Path.Combine(satellite, "Vendor.Controls.resources.dll"), "de");
        var request = Fixture() with
        {
            References = new(
                [new(controls, "Vendor.Controls.dll"), new(Path.Combine(satellite, "Vendor.Controls.resources.dll"), "de/Vendor.Controls.resources.dll"),
                 new(@"\\server\share\Remote.dll", "Remote.dll")],
                [lib, @"\\server\share"], [])
        };
        var catalog = PreviewDependencyCatalog.Read(request);
        Assert.Contains(catalog.Assets, asset => asset.Source == controls && asset.RelativePath == "Vendor.Controls.dll");
        Assert.Contains(catalog.Assets, asset => asset.RelativePath.Replace('\\', '/') == "de/Vendor.Controls.resources.dll");
        Assert.DoesNotContain(catalog.Assets, asset => asset.RelativePath == "Remote.dll");
        Assert.Equal([lib], PreviewDependencyCatalog.SearchDirectories(request));

        // A dependency rebuilt beside the hint library restarts the preview.
        string fingerprint = catalog.Fingerprint();
        File.WriteAllText(Path.Combine(lib, "Vendor.Core.dll"), "core v2");
        Assert.NotEqual(fingerprint, PreviewDependencyCatalog.Read(request).Fingerprint());

        // One the build has too is loaded from there, whatever happens to the copy beside the hint library.
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(request.AssemblyPath)!, "Vendor.Core.dll"), "core v2");
        fingerprint = PreviewDependencyCatalog.Read(request).Fingerprint();
        File.WriteAllText(Path.Combine(lib, "Vendor.Core.dll"), "core v3, longer");
        Assert.Equal(fingerprint, PreviewDependencyCatalog.Read(request).Fingerprint());
    }

    [Theory]
    [InlineData("app.log")]
    [InlineData("log.txt")]
    [InlineData("log-20261224.txt")]
    [InlineData("errorlog.txt")]
    [InlineData("logs/today.json")]
    [InlineData("crash.dmp")]
    [InlineData("App.exe.WebView2/EBWebView/Local State")]
    [InlineData("app.db")]
    [InlineData("app.db-wal")]
    [InlineData("Project.pdb")]
    [InlineData("Documented.xml")]
    public void WhatARunningProgramLeavesInItsFolderDoesNotChangeTheFingerprint(string file)
    {
        var request = Fixture();
        Build("Documented.dll");
        string fingerprint = PreviewDependencyCatalog.Read(request).Fingerprint();
        Build(file);
        Assert.Equal(fingerprint, PreviewDependencyCatalog.Read(request).Fingerprint());
    }

    [Theory]
    [InlineData("Library.dll")]
    [InlineData("Tool.exe")]
    [InlineData("Project.dll.config")]
    [InlineData("settings.json")]
    [InlineData("Themes/Dark.xaml")]
    [InlineData("Images/logo.png")]
    [InlineData("logo.txt")]
    [InlineData("catalog.txt")]
    [InlineData("data.xml")]
    [InlineData("logs/Plugin.dll")]
    [InlineData("noextension")]
    public void WhatAViewCanReadFromTheOutputChangesTheFingerprint(string file)
    {
        var request = Fixture();
        string before = PreviewDependencyCatalog.Read(request).Fingerprint();
        string path = Build(file);
        string added = PreviewDependencyCatalog.Read(request).Fingerprint();
        Assert.NotEqual(before, added);
        File.WriteAllText(path, "written again, and longer");
        Assert.NotEqual(added, PreviewDependencyCatalog.Read(request).Fingerprint());
    }

    private string Build(string file)
    {
        string path = Path.Combine(_root, "bin", file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "built");
        return path;
    }

    [Fact]
    public void BuiltOutputCopyWinsOverTheHintPathOriginal()
    {
        string lib = Directory.CreateDirectory(Path.Combine(_root, "lib")).FullName;
        File.WriteAllText(Path.Combine(lib, "Vendor.dll"), "original");
        var request = Fixture() with { References = new([new(Path.Combine(lib, "Vendor.dll"), "Vendor.dll")], [lib], []) };
        File.WriteAllText(Path.Combine(_root, "bin", "Vendor.dll"), "copy local");
        Assert.DoesNotContain(PreviewDependencyCatalog.Read(request).Assets, asset => asset.Source.StartsWith(lib, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SymbolDirectoriesAreSearchedInTheirOrderAndTheirLibrariesAreWatchedNotStaged()
    {
        string vendor = Directory.CreateDirectory(Path.Combine(_root, "vendor")).FullName;
        string controls = Directory.CreateDirectory(Path.Combine(_root, "controls")).FullName;
        string hinted = Directory.CreateDirectory(Path.Combine(_root, "lib")).FullName;
        string library = Path.Combine(vendor, "Vendor.Core.dll");
        File.WriteAllText(library, "core");
        string nested = Path.Combine(Directory.CreateDirectory(Path.Combine(vendor, "nested")).FullName, "Deep.dll");
        File.WriteAllText(nested, "deep");
        var request = Fixture() with
        {
            References = new([], [hinted], []),
            // A trailing separator, a share, a relative path, a folder that is not there, the HintPath folder and a repeat.
            SymbolDirectories = [vendor + Path.DirectorySeparatorChar, @"\\server\share", "relative", Path.Combine(_root, "absent"), hinted, controls, vendor.ToUpperInvariant()]
        };
        Assert.Equal([vendor, controls], PreviewDependencyCatalog.SymbolDirectories(request));
        Assert.Empty(PreviewDependencyCatalog.SymbolDirectories(Fixture()));

        // A library is copied from a symbol directory only when the host asks for it, so nothing there can shadow the project's own.
        var catalog = PreviewDependencyCatalog.Read(request);
        Assert.DoesNotContain(catalog.Assets, asset => asset.Source.StartsWith(vendor, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(library, catalog.Inputs);
        Assert.DoesNotContain(nested, catalog.Inputs);
        Assert.Equal([library], PreviewDependencyCatalog.Libraries(vendor));
        Assert.Empty(PreviewDependencyCatalog.Libraries(Path.Combine(_root, "absent")));
        Assert.Empty(PreviewDependencyCatalog.Satellites(Path.Combine(_root, "absent")));
    }

    [Fact]
    public void ARebuiltSatelliteInASymbolDirectorysCultureFolderChangesTheFingerprint()
    {
        string vendor = Directory.CreateDirectory(Path.Combine(_root, "vendor")).FullName;
        File.WriteAllText(Path.Combine(vendor, "Vendor.dll"), "built");
        // The host takes Vendor.resources.dll from fr and pt-BR with Vendor.dll. A folder that is no culture's is none of its business.
        string french = Path.Combine(Directory.CreateDirectory(Path.Combine(vendor, "fr")).FullName, "Vendor.resources.dll");
        string brazilian = Path.Combine(Directory.CreateDirectory(Path.Combine(vendor, "pt-BR")).FullName, "Vendor.resources.dll");
        string samples = Path.Combine(Directory.CreateDirectory(Path.Combine(vendor, "samples")).FullName, "Sample.resources.dll");
        string code = Path.Combine(vendor, "fr", "NotASatellite.dll");
        foreach (string file in new[] { french, brazilian, samples, code }) File.WriteAllText(file, "built");
        var request = Fixture() with { SymbolDirectories = [vendor] };

        var catalog = PreviewDependencyCatalog.Read(request);
        Assert.Contains(french, catalog.Inputs);
        Assert.Contains(brazilian, catalog.Inputs);
        Assert.DoesNotContain(samples, catalog.Inputs);
        Assert.DoesNotContain(code, catalog.Inputs);
        Assert.Equal(new[] { french, brazilian }.Order(), PreviewDependencyCatalog.Satellites(vendor).Order());

        string fingerprint = catalog.Fingerprint();
        File.WriteAllText(french, "built again, and longer");
        string rebuilt = PreviewDependencyCatalog.Read(request).Fingerprint();
        Assert.NotEqual(fingerprint, rebuilt);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(vendor, "de")).FullName, "Vendor.resources.dll"), "added");
        string added = PreviewDependencyCatalog.Read(request).Fingerprint();
        Assert.NotEqual(rebuilt, added);
        File.Delete(brazilian);
        Assert.NotEqual(added, PreviewDependencyCatalog.Read(request).Fingerprint());
    }

    [Fact]
    public void AChangeInASymbolDirectoryOrToTheSearchOrderChangesTheFingerprint()
    {
        string vendor = Directory.CreateDirectory(Path.Combine(_root, "vendor")).FullName;
        string controls = Directory.CreateDirectory(Path.Combine(_root, "controls")).FullName;
        File.WriteAllText(Path.Combine(vendor, "Vendor.dll"), "built");
        var request = Fixture();
        string unlisted = PreviewDependencyCatalog.Read(request).Fingerprint();
        var listed = request with { SymbolDirectories = [vendor, controls] };
        string fingerprint = PreviewDependencyCatalog.Read(listed).Fingerprint();
        Assert.NotEqual(unlisted, fingerprint);
        Assert.Equal(fingerprint, PreviewDependencyCatalog.Read(listed).Fingerprint());

        // The earlier folder's copy of a library is the one loaded, and a folder with nothing in it yet is still searched.
        Assert.NotEqual(fingerprint, PreviewDependencyCatalog.Read(request with { SymbolDirectories = [controls, vendor] }).Fingerprint());
        Assert.NotEqual(fingerprint, PreviewDependencyCatalog.Read(request with { SymbolDirectories = [vendor] }).Fingerprint());

        File.WriteAllText(Path.Combine(vendor, "Vendor.dll"), "built again, and longer");
        string rebuilt = PreviewDependencyCatalog.Read(listed).Fingerprint();
        Assert.NotEqual(fingerprint, rebuilt);
        File.WriteAllText(Path.Combine(controls, "Controls.dll"), "added");
        Assert.NotEqual(rebuilt, PreviewDependencyCatalog.Read(listed).Fingerprint());

        // A listed folder that is not there changes nothing until it is.
        string absent = Path.Combine(_root, "absent");
        var waiting = request with { SymbolDirectories = [absent] };
        Assert.Equal(unlisted, PreviewDependencyCatalog.Read(waiting).Fingerprint());
        Directory.CreateDirectory(absent);
        Assert.NotEqual(unlisted, PreviewDependencyCatalog.Read(waiting).Fingerprint());
    }

    private PreviewRequest Fixture(string? runtimePath = null)
    {
        Assert.Equal(Architecture.X64, RuntimeInformation.ProcessArchitecture);
        string output = Directory.CreateDirectory(Path.Combine(_root, "bin")).FullName;
        string assets = Path.Combine(_root, "custom-assets.json");
        string cache = Directory.CreateDirectory(Path.Combine(_root, "cache")).FullName;
        File.WriteAllText(assets, JsonSerializer.Serialize(new { packageFolders = new Dictionary<string, object> { [cache] = new { } } }));
        var files = new Dictionary<string, object>
        {
            ["runtime"] = new Dictionary<string, object> { [runtimePath ?? "lib/net10.0/Library.dll"] = new { } },
            ["compile"] = new Dictionary<string, object> { ["ref/net10.0/Library.dll"] = new { } },
            ["resources"] = new Dictionary<string, object> { ["lib/net10.0/fr/Library.resources.dll"] = new { locale = "fr" } },
            ["runtimeTargets"] = new Dictionary<string, object>
            {
                ["runtimes/win-x64/lib/net10.0/Library.dll"] = new { rid = "win-x64", assetType = "runtime" },
                ["runtimes/linux-x64/lib/net10.0/Library.dll"] = new { rid = "linux-x64", assetType = "runtime" },
                ["runtimes/win-x64/native/native.dll"] = new { rid = "win-x64", assetType = "native" }
            }
        };
        File.WriteAllText(Path.Combine(output, "Project.deps.json"), JsonSerializer.Serialize(new
        {
            runtimeTarget = new { name = "net10.0" },
            targets = new Dictionary<string, object> { ["net10.0"] = new Dictionary<string, object> { ["Package/1.2.3"] = files } },
            libraries = new Dictionary<string, object> { ["Package/1.2.3"] = new { type = "package", path = "package/1.2.3" } }
        }));
        return new("View.xaml", "", 1, AssemblyPath: Path.Combine(output, "Project.dll"), ProjectDirectory: _root, ProjectAssetsPath: assets);
    }

    public void Dispose()
    {
        Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(_root), ignoreCase: true);
        Directory.Delete(_root, true);
    }
}
