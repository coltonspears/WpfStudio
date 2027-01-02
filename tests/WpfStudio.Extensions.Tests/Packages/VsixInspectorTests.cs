using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Tests.Packages;

public sealed class VsixInspectorTests
{
    [Fact]
    public void InspectPackageReadsItsManifest()
    {
        var manifest = Inspect(("extension.vsixmanifest", TestPackage.Manifest)).Manifest;

        Assert.Equal("Sample.1234", manifest.Id);
        Assert.Equal("1.2.3", manifest.Version);
        Assert.Equal("Ada Example", manifest.Publisher);
        Assert.Equal(["one", "two", "three"], manifest.Tags);
        Assert.True(manifest.IsPreview);
        Assert.Equal("amd64", Assert.Single(manifest.Targets).Architecture);
        Assert.Equal("Other.Extension", Assert.Single(manifest.Dependencies).Id);
    }

    [Fact]
    public void InspectFirstFormReadsItsManifest()
    {
        var manifest = Inspect(("extension.vsixmanifest", """
            <Vsix Version="1.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2010">
              <Identifier Id="Old.Extension"><Name>Old</Name><Author>Ada</Author><Version>1.0</Version><Description>d</Description>
                <SupportedProducts><VisualStudio Version="10.0"><Edition>Pro</Edition></VisualStudio></SupportedProducts></Identifier>
              <References />
              <Content><VsPackage>Old.pkgdef</VsPackage><MefComponent>Old.dll</MefComponent></Content>
            </Vsix>
            """)).Manifest;

        Assert.Equal("Old", manifest.DisplayName);
        Assert.Equal([VsixAsset.PackageType, VsixAsset.MefComponentType], manifest.Assets.Select(asset => asset.Type));
    }

    [Fact]
    public void InspectListedRegistrationReadsIt()
    {
        var contents = Inspect(
            ("extension.vsixmanifest", TestPackage.Manifest),
            ("LICENSE.txt", "MIT License"),
            ("Sample.pkgdef", "[$RootKey$\\Packages\\{11111111-2222-3333-4444-555555555555}]\r\n@=\"Sample\"\r\n\"Class\"=\"Sample.Package\"\r\n\"CodeBase\"=\"$PackageFolder$\\Sample.dll\"\r\n"));

        Assert.Equal("Sample.Package", Assert.Single(contents.Registration.Packages).ClassName);
        Assert.Equal("Sample.dll", Assert.Single(contents.Registration.Packages).Assembly);
        Assert.Equal("MIT License", contents.LicenseText);
        Assert.Empty(contents.Problems);
    }

    [Fact]
    public void InspectMissingRegistrationIsAProblemAndNotAnError()
    {
        var contents = Inspect(("extension.vsixmanifest", TestPackage.Manifest));

        Assert.Contains("Sample.pkgdef", Assert.Single(contents.Problems));
    }

    [Fact]
    public void InspectPackNamesWhatItBringsAndWhatItNeeds()
    {
        var contents = Inspect(
            ("extension.vsixmanifest", TestPackage.Manifest),
            ("Extensions.vsext", """{ "version": "1.0", "extensions": [{ "vsixId": "One.1", "name": "One" }, { "vsixId": "TWO.2" }, { "name": "No id" }, { "vsixId": "sample.1234", "name": "Itself" }] }"""));

        Assert.Equal(["One", "TWO.2", "Itself"], contents.PackMembers.Select(member => member.Name));
        Assert.Equal(["Other.Extension True", "One.1 False", "TWO.2 False"], contents.Companions.Select(companion => $"{companion.Id} {companion.IsNeeded}"));
    }

    [Fact]
    public void InspectDamagedPackIsAProblemAndNotAnError()
    {
        var contents = Inspect(("extension.vsixmanifest", TestPackage.Manifest), ("Extensions.vsext", "{ \"extensions\": ["));

        Assert.Empty(contents.PackMembers);
        Assert.Contains(contents.Problems, problem => problem.StartsWith("Extensions.vsext", StringComparison.Ordinal));
    }

    [Fact]
    public void InspectWithoutManifestNamesVsCode()
    {
        var error = Assert.Throws<InvalidVsixException>(() => Inspect(("extension/package.json", "{}")));

        Assert.Contains("VS Code", error.Message);
    }

    [Theory]
    [InlineData("<PackageManifest")]
    [InlineData("<Other />")]
    [InlineData("<PackageManifest><Metadata /></PackageManifest>")]
    [InlineData("<!DOCTYPE x [<!ENTITY a \"b\">]><PackageManifest />")]
    public void InspectUnusableManifestIsRefused(string manifest)
    {
        Assert.Throws<InvalidVsixException>(() => Inspect(("extension.vsixmanifest", manifest)));
    }

    private static VsixContents Inspect(params (string Path, string Content)[] files)
    {
        using var archive = VsixArchive.Open(TestPackage.Zip(files));

        return VsixInspector.Inspect(archive);
    }
}
