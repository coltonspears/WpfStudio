using WpfStudio.Core.Projects.Publish;

namespace WpfStudio.Core.Tests.Publish;

/// <summary>The combinations dotnet publish refuses, kept out of the dialog with a reason.</summary>
public sealed class PublishRulesTests
{
    internal static readonly string Root = Path.Combine(Path.GetTempPath(), "wpfstudio-publish-rules", "My Apps");
    internal static readonly string ProjectPath = Path.Combine(Root, "Shop", "Shop.csproj");

    internal static PublishProjectFacts Facts(string framework = "net8.0-windows", bool wpf = true, bool forms = false, bool sdk = true, params string[] more)
    {
        var defaults = PublishSettings.SdkDefaults(framework);
        return new(ProjectPath, "Shop", sdk, wpf, forms, [framework, .. more], "Shop", defaults with { OutputFolder = defaults.DefaultOutputFolder() });
    }

    internal static PublishSettings Valid(PublishProjectFacts facts) => facts.Baseline;

    private static PublishField[] Fields(PublishSettings settings, PublishProjectFacts facts) => [.. PublishRules.Check(settings, facts).Select(problem => problem.Field)];

    [Fact]
    public void TheDefaultsCanBePublished() => Assert.Empty(PublishRules.Check(Valid(Facts()), Facts()));

    [Fact]
    public void WpfAndWindowsFormsCannotBeTrimmedAndSayWhy()
    {
        var wpf = Facts();
        var settings = Valid(wpf) with { SelfContained = true, RuntimeIdentifier = "win-x64" };
        Assert.Equal("WPF does not support trimming", PublishRules.Unavailable(PublishField.Trim, settings, wpf));
        Assert.Equal("Windows Forms does not support trimming", PublishRules.Unavailable(PublishField.Trim, settings, Facts(wpf: false, forms: true)));
        var console = Facts("net8.0", wpf: false);
        Assert.Null(PublishRules.Unavailable(PublishField.Trim, settings with { TargetFramework = "net8.0" }, console));
        Assert.Equal([PublishField.Trim], Fields(settings with { Trimmed = true }, wpf));
    }

    public static TheoryData<string, PublishSettings, PublishField> Refused()
    {
        var facts = Facts();
        var valid = Valid(facts);
        var single = valid with { SelfContained = true, RuntimeIdentifier = "win-x64", SingleFile = true };
        return new()
        {
            { "self-contained without a runtime", valid with { SelfContained = true }, PublishField.Runtime },
            { "single file without a runtime", valid with { SingleFile = true }, PublishField.Runtime },
            { "compressed but not a single file", valid with { SelfContained = true, RuntimeIdentifier = "win-x64", CompressSingleFile = true }, PublishField.CompressSingleFile },
            { "compressed but framework-dependent", single with { SelfContained = false, CompressSingleFile = true }, PublishField.CompressSingleFile },
            { "ReadyToRun without a runtime", valid with { ReadyToRun = true }, PublishField.ReadyToRun },
            { "native libraries but not a single file", valid with { RuntimeIdentifier = "win-x64", IncludeNativeLibraries = true }, PublishField.NativeLibraries },
            { "a runtime the dialog does not offer", valid with { RuntimeIdentifier = "linux-x64" }, PublishField.Runtime },
            { "no configuration", valid with { Configuration = " " }, PublishField.Configuration },
            { "a framework the project does not target", valid with { TargetFramework = "net9.0-windows" }, PublishField.TargetFramework },
            { "no output folder", valid with { OutputFolder = "" }, PublishField.OutputFolder },
            { "the project folder as output", valid with { OutputFolder = "." }, PublishField.OutputFolder },
            { "an output folder with a property", valid with { OutputFolder = "$(SolutionDir)out" }, PublishField.OutputFolder },
        };
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void EachRefusedCombinationNamesItsControl(string why, PublishSettings settings, PublishField field)
    {
        var problems = PublishRules.Check(settings, Facts());
        Assert.True(problems.Any(problem => problem.Field == field && problem.Reason.Length > 0), why);
    }

    [Fact]
    public void TrimmingNeedsSelfContainedOutputAndNet6()
    {
        var console = Facts("net8.0", wpf: false);
        var settings = Valid(console) with { RuntimeIdentifier = "win-x64", Trimmed = true };
        Assert.Equal([PublishField.Trim], Fields(settings, console));
        Assert.Empty(Fields(settings with { SelfContained = true }, console));
        var old = Facts("netcoreapp3.1", wpf: false);
        Assert.Contains(".NET 6", PublishRules.Unavailable(PublishField.Trim, Valid(old) with { SelfContained = true, RuntimeIdentifier = "win-x64" }, old));
        var net5 = Facts("net5.0-windows", wpf: false);
        Assert.Equal([PublishField.CompressSingleFile], Fields(Valid(net5) with { SelfContained = true, RuntimeIdentifier = "win-x64", SingleFile = true, CompressSingleFile = true }, net5));
    }

    [Fact]
    public void NetFrameworkIsNeitherSelfContainedNorSingleFileNorReadyToRun()
    {
        var framework = Facts("net48");
        var valid = Valid(framework);
        Assert.Equal([PublishField.Deployment], Fields(valid with { SelfContained = true, RuntimeIdentifier = "win-x64" }, framework));
        Assert.Equal([PublishField.SingleFile], Fields(valid with { SingleFile = true, RuntimeIdentifier = "win-x64" }, framework));
        Assert.Equal([PublishField.ReadyToRun], Fields(valid with { ReadyToRun = true, RuntimeIdentifier = "win-x64" }, framework));
    }

    [Fact]
    public void LegacyProjectsAndMultiTargetingWithoutAFrameworkAreRefused()
    {
        Assert.Equal([PublishField.Project], Fields(Valid(Facts(sdk: false)), Facts(sdk: false)));
        var multi = Facts("net8.0-windows", true, false, true, "net48");
        Assert.Equal([PublishField.TargetFramework], Fields(Valid(multi) with { TargetFramework = "" }, multi));
        Assert.Empty(Fields(Valid(multi) with { TargetFramework = "net48" }, multi));
    }

    [Fact]
    public void ChoosingSingleFileWhilePortablePicksWinX64AndSaysSo()
    {
        var facts = Facts();
        var (settings, notice) = PublishRules.Adjust(Valid(facts) with { SingleFile = true }, facts);
        Assert.Equal("win-x64", settings.RuntimeIdentifier);
        Assert.Contains("win-x64", notice);
        Assert.Empty(PublishRules.Check(settings, facts));
        Assert.DoesNotContain(PublishRuntimes.Portable, PublishRules.RuntimeChoices(settings));
        Assert.Contains(PublishRuntimes.Portable, PublishRules.RuntimeChoices(Valid(facts)));
    }

    [Fact]
    public void AdjustTurnsOffWhatNoLongerApplies()
    {
        var facts = Facts();
        var single = Valid(facts) with { SelfContained = true, RuntimeIdentifier = "win-x64", SingleFile = true, CompressSingleFile = true, IncludeNativeLibraries = true, ReadyToRun = true };
        var (framework, _) = PublishRules.Adjust(single with { SelfContained = false }, facts);
        Assert.False(framework.CompressSingleFile);
        Assert.True(framework.IncludeNativeLibraries);
        var (notSingle, _) = PublishRules.Adjust(single with { SingleFile = false }, facts);
        Assert.False(notSingle.IncludeNativeLibraries);
        Assert.False(notSingle.CompressSingleFile);
        var (portable, notice) = PublishRules.Adjust(Valid(facts) with { ReadyToRun = true }, facts);
        Assert.False(portable.ReadyToRun);
        Assert.Contains("ReadyToRun", notice);
        var (trimmed, trimNotice) = PublishRules.Adjust(single with { Trimmed = true }, facts);
        Assert.False(trimmed.Trimmed);
        Assert.Contains(PublishRules.WpfTrimming, trimNotice);
        Assert.Null(PublishRules.Adjust(single, facts).Notice);
    }

    [Theory]
    [InlineData("net48", true, 4, 8)]
    [InlineData("net472", true, 4, 7)]
    [InlineData("netcoreapp3.1", false, 3, 1)]
    [InlineData("net8.0-windows10.0.19041.0", false, 8, 0)]
    [InlineData("net10.0", false, 10, 0)]
    public void FrameworksAreReadFromTheirMonikers(string moniker, bool netFramework, int major, int minor)
    {
        var framework = PublishFramework.Parse(moniker);
        Assert.NotNull(framework);
        Assert.Equal((netFramework, major, minor), (framework.Value.IsNetFramework, framework.Value.Major, framework.Value.Minor));
    }

    [Fact]
    public void ProjectFactsComeFromTheProjectFile()
    {
        const string project = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup>\r\n    <OutputType>WinExe</OutputType>\r\n    <TargetFrameworks>net8.0-windows;net48</TargetFrameworks>\r\n" +
            "    <UseWPF>true</UseWPF>\r\n    <RuntimeIdentifier>win-x86</RuntimeIdentifier>\r\n    <PublishSingleFile>true</PublishSingleFile>\r\n    <AssemblyName>ShopApp</AssemblyName>\r\n  </PropertyGroup>\r\n" +
            "  <PropertyGroup Condition=\"'$(Configuration)' == 'Release'\">\r\n    <PublishReadyToRun>true</PublishReadyToRun>\r\n  </PropertyGroup>\r\n</Project>\r\n";
        var facts = PublishProjectFacts.FromText(ProjectPath, project);
        Assert.True(facts.UsesWpf);
        Assert.False(facts.UsesWindowsForms);
        Assert.Equal(["net8.0-windows", "net48"], facts.TargetFrameworks);
        Assert.Equal("ShopApp", facts.AssemblyName);
        Assert.Equal("win-x86", facts.Baseline.RuntimeIdentifier);
        Assert.True(facts.Baseline.SingleFile);
        // Set only for Release: not trusted as the project's value.
        Assert.False(facts.Baseline.ReadyToRun);
        Assert.Equal(Path.Combine("bin", "Release", "net8.0-windows", "win-x86", "publish") + Path.DirectorySeparatorChar, facts.Baseline.OutputFolder);
    }

    [Fact]
    public void OutputFoldersResolveAgainstTheProjectWithEitherSeparator()
    {
        var project = Path.GetDirectoryName(ProjectPath)!;
        var settings = Valid(Facts()) with { RuntimeIdentifier = "win-x64" };
        Assert.Equal(Path.Combine(project, "bin", "Release", "net8.0-windows", "win-x64", "publish"),
            PublishPaths.Resolve("bin\\$(Configuration)\\$(TargetFramework)/$(RuntimeIdentifier)\\publish\\", project, settings));
        var elsewhere = Path.Combine(Root, "Out Folder");
        Assert.Equal(elsewhere, PublishPaths.Resolve(elsewhere + Path.DirectorySeparatorChar, project));
        Assert.Null(PublishRules.OutputFolderProblem("bin\\$(Configuration)\\$(RuntimeIdentifier)\\", project, settings));
        Assert.NotNull(PublishRules.OutputFolderProblem("bin\\$(Configuration)\\", project));
        Assert.Null(PublishRules.OutputFolderProblem("$(MSBuildThisFileDirectory)..\\..\\bin\\ship\\", project, settings, Path.Combine(project, "Properties", "PublishProfiles")));
        var root = Path.GetPathRoot(Root)!;
        Assert.Equal(root, PublishPaths.Trim(root));
    }
}
