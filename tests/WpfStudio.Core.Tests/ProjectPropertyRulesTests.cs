using WpfStudio.Core.Projects;

namespace WpfStudio.Core.Tests;

public sealed class ProjectPropertyRulesTests
{
    [Theory]
    [InlineData("1.0.0", true)]
    [InlineData("1.2.3-beta.1", true)]
    [InlineData("1.2.3.4+sha.abc", true)]
    [InlineData("$(MajorVersion).0", true)]
    [InlineData("", true)]
    [InlineData("1", false)]
    [InlineData("v1.0", false)]
    [InlineData("1.0.0-", false)]
    public void PackageVersions(string value, bool valid) => Assert.Equal(valid, ProjectPropertyRules.Version(value) is null);

    [Theory]
    [InlineData("1.0.0.0", true)]
    [InlineData("1.0.*", true)]
    [InlineData("1.0.65534.0", true)]
    [InlineData("1.0.65535.0", false)]
    [InlineData("1.0.0-beta", false)]
    public void AssemblyVersions(string value, bool valid) => Assert.Equal(valid, ProjectPropertyRules.AssemblyVersion(value) is null);

    [Theory]
    [InlineData("1.2.3.4", true)]
    [InlineData("1.*", false)]
    public void FileVersions(string value, bool valid) => Assert.Equal(valid, ProjectPropertyRules.FileVersion(value) is null);

    [Theory]
    [InlineData("Contoso.App", true)]
    [InlineData("_Internal.Über2", true)]
    [InlineData("Contoso..App", false)]
    [InlineData("Contoso.App.", false)]
    [InlineData("2Fast", false)]
    [InlineData("Contoso.class", false)]
    [InlineData("Contoso App", false)]
    public void Namespaces(string value, bool valid) => Assert.Equal(valid, ProjectPropertyRules.Namespace(value) is null);

    [Theory]
    [InlineData("net8.0-windows", true)]
    [InlineData("net8.0-windows10.0.19041.0", true)]
    [InlineData("net48", true)]
    [InlineData("netstandard2.0", true)]
    [InlineData("net8.0-windows;net48", true)]
    [InlineData("net8.0;net8.0", false)]
    [InlineData("dotnet8", false)]
    [InlineData(";", false)]
    public void TargetFrameworks(string value, bool valid) => Assert.Equal(valid, ProjectPropertyRules.TargetFrameworks(value) is null);

    [Theory]
    [InlineData("CS1591;NU1701, IDE0005;1591", true)]
    [InlineData("$(NoWarn);CS1591", true)]
    [InlineData("CS 1591", false)]
    public void WarningLists(string value, bool valid) => Assert.Equal(valid, ProjectPropertyRules.WarningList(value) is null);

    [Fact]
    public void OtherRules()
    {
        Assert.Null(ProjectPropertyRules.TargetFrameworkVersion("v4.7.2"));
        Assert.NotNull(ProjectPropertyRules.TargetFrameworkVersion("4.8"));
        Assert.Null(ProjectPropertyRules.AssemblyName("Contoso.App"));
        Assert.NotNull(ProjectPropertyRules.AssemblyName("Contoso:App"));
        Assert.NotNull(ProjectPropertyRules.AssemblyName(" Contoso"));
        Assert.Null(ProjectPropertyRules.Url("https://github.com/contoso/app"));
        Assert.NotNull(ProjectPropertyRules.Url("github.com/contoso"));
        Assert.Null(ProjectPropertyRules.FileWithExtension(".ico")(@"Assets\App.ICO"));
        Assert.NotNull(ProjectPropertyRules.FileWithExtension(".ico")("App.png"));
        Assert.Null(ProjectPropertyRules.TypeName("Contoso.Program"));
        Assert.NotNull(ProjectPropertyRules.TypeName("Contoso.Program()"));
        Assert.Null(ProjectPropertyRules.PackageId("Contoso.Controls-Wpf_1"));
        Assert.NotNull(ProjectPropertyRules.PackageId("Contoso Controls"));
    }

    [Fact]
    public void TargetFrameworkListsComeFromTheInstalledSdksAndPacks()
    {
        var frameworks = TargetFrameworkCatalog.SdkFrameworks(["8.0.404", "9.0.101"], ["v4.8", "v4.7.2"]);

        Assert.Equal(["net9.0-windows", "net9.0", "net8.0-windows", "net8.0", "net7.0-windows"], frameworks.Take(5));
        Assert.Contains("net5.0-windows", frameworks);
        Assert.DoesNotContain("net10.0-windows", frameworks);
        Assert.Contains("net48", frameworks);
        Assert.Contains("net472", frameworks);
        Assert.DoesNotContain("net481", frameworks);
        Assert.Equal("netstandard2.0", frameworks[^1]);
        Assert.Equal("net10.0-windows", TargetFrameworkCatalog.SdkFrameworks([], [])[0]);

        Assert.Equal(["v4.8", "v4.7.2", "v4.8.1"], TargetFrameworkCatalog.LegacyFrameworkVersions(["4.8", "4.7.2"]).Take(3));
    }

    [Fact]
    public void LanguageVersionsStopAtWhatTheNewestSdkKnows()
    {
        Assert.Equal("12.0", TargetFrameworkCatalog.LanguageVersions(["8.0.100"])[^1]);
        Assert.Equal("14.0", TargetFrameworkCatalog.LanguageVersions(["8.0.100", "10.0.100"])[^1]);
        Assert.Equal("15.0", TargetFrameworkCatalog.LanguageVersions(["11.0.100-preview.1"])[^1]);
        Assert.Equal(["latest", "latestMajor", "preview", "7.3", "8.0"], TargetFrameworkCatalog.LanguageVersions([]).Take(5));
    }

    [Fact]
    public void WindowsFrameworksAreRecognized()
    {
        Assert.True(TargetFrameworkCatalog.IsWindows("net8.0-windows"));
        Assert.True(TargetFrameworkCatalog.IsWindows("net48; net8.0-windows10.0.19041.0"));
        Assert.False(TargetFrameworkCatalog.IsWindows("net8.0"));
        Assert.False(TargetFrameworkCatalog.IsWindows(null));
    }

    [Fact]
    public void TheCatalogNamesValidPropertiesOnceEach()
    {
        foreach (var descriptor in ProjectPropertyCatalog.All.Where(d => d.Name != ProjectPropertyCatalog.FrameworksRow))
            Assert.True(ProjectPropertyDocument.IsValidName(descriptor.Name), descriptor.Name);
        Assert.Equal(ProjectPropertyCatalog.All.Count, ProjectPropertyCatalog.All.Select(d => d.Name).Distinct().Count());
        Assert.All(ProjectPropertyCatalog.All, d => Assert.Contains(d.Page, ProjectPropertyCatalog.Pages));
        // A legacy project offers the properties that apply to it, and not the SDK's.
        var legacy = ProjectPropertyCatalog.For(isSdkStyle: false).Select(d => d.Name).ToArray();
        Assert.Contains("TargetFrameworkVersion", legacy);
        Assert.Contains("Prefer32Bit", legacy);
        Assert.DoesNotContain(ProjectPropertyCatalog.FrameworksRow, legacy);
        Assert.DoesNotContain("UseWPF", legacy);
    }

    [Fact]
    public void PublishCommandsPassOnlyWhatARuntimeAllows()
    {
        var project = @"C:\My Apps\App.csproj";

        Assert.Equal("dotnet publish \"C:\\My Apps\\App.csproj\" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true",
            PublishCommand.CommandLine(project, new("Release", "win-x64", SelfContained: true, SingleFile: true, ReadyToRun: false)));
        Assert.Equal(["publish", project, "-c", "Debug"], PublishCommand.Arguments(project, new("Debug", "", false, false, false)));
        Assert.NotNull(PublishCommand.Problem(new("Release", "", SelfContained: true, false, false)));
        Assert.Null(PublishCommand.Problem(new("Release", "win-arm64", true, true, true)));
    }
}
