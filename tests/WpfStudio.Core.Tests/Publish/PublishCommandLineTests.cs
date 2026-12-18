using WpfStudio.Core.Projects.Publish;

namespace WpfStudio.Core.Tests.Publish;

/// <summary>The dotnet publish arguments: everything without a profile, only what changed with one, quoted as Windows reads it.</summary>
public sealed class PublishCommandLineTests
{
    private static readonly PublishProjectFacts Facts = PublishRulesTests.Facts();
    private static string ProjectDirectory => Facts.ProjectDirectory;

    [Fact]
    public void WithoutAProfileTheChoicesAndTheFolderAreAlwaysGiven()
    {
        var settings = Facts.Baseline with { SelfContained = true, RuntimeIdentifier = "win-x64", SingleFile = true, CompressSingleFile = true, DebugSymbols = PublishDebugSymbols.Embedded };
        settings = settings with { OutputFolder = settings.DefaultOutputFolder() };
        var arguments = PublishCommandLine.Arguments(Facts, settings, Facts.Baseline, null);
        var folder = Path.Combine(ProjectDirectory, "bin", "Release", "net8.0-windows", "win-x64", "publish");
        Assert.Equal(["publish", Facts.ProjectPath, "-c", "Release", "-r", "win-x64", "--self-contained", "-p:PublishSingleFile=true", "-p:EnableCompressionInSingleFile=true",
            "-p:DebugType=embedded", "-o", folder], arguments);
    }

    [Fact]
    public void PathsWithSpacesAreQuotedInTheCommandShown()
    {
        var arguments = PublishCommandLine.Arguments(Facts, Facts.Baseline with { OutputFolder = Path.Combine(PublishRulesTests.Root, "Out Folder") + Path.DirectorySeparatorChar }, Facts.Baseline, null);
        var shown = PublishCommandLine.Display(arguments);
        Assert.StartsWith("dotnet publish \"" + Facts.ProjectPath + "\" -c Release -o \"", shown);
        // The folder is given without a separator at the end, which would escape the closing quote in a Windows command line.
        Assert.EndsWith(Path.Combine(PublishRulesTests.Root, "Out Folder") + "\"", shown);
    }

    [Fact]
    public void WithAProfileOnlyTheChangedOptionsArePassed()
    {
        var profile = Facts.Baseline with { RuntimeIdentifier = "win-x64", SelfContained = false, OutputFolder = "bin\\Release\\net8.0-windows\\publish\\win-x64\\" };
        Assert.Equal(["publish", Facts.ProjectPath, "-c", "Release", "-p:PublishProfile=FolderProfile", "-p:DeleteExistingFiles=false"],
            PublishCommandLine.Arguments(Facts, profile, profile, "FolderProfile"));
        var changed = profile with { ReadyToRun = true, OutputFolder = "bin\\ship\\" };
        Assert.Equal(["publish", Facts.ProjectPath, "-c", "Release", "-p:PublishProfile=FolderProfile", "-p:DeleteExistingFiles=false", "-p:PublishReadyToRun=true", "-o", Path.Combine(ProjectDirectory, "bin", "ship")],
            PublishCommandLine.Arguments(Facts, changed, profile, "FolderProfile"));
    }

    [Fact]
    public void ARuntimeComesWithItsDeploymentAndPortableClearsTheProjectsRuntime()
    {
        var baseline = Facts.Baseline with { RuntimeIdentifier = "win-x86" };
        var x64 = PublishCommandLine.Arguments(Facts, baseline with { RuntimeIdentifier = "win-arm64" }, baseline, "P");
        Assert.Equal(["-r", "win-arm64", "--no-self-contained"], x64.Skip(6));
        var portable = PublishCommandLine.Arguments(Facts, baseline with { RuntimeIdentifier = "" }, baseline, "P");
        Assert.Equal(["-p:RuntimeIdentifier="], portable.Skip(6));
        var turnedOff = PublishCommandLine.Arguments(Facts, baseline with { SingleFile = false }, baseline with { SingleFile = true }, "P");
        Assert.Equal(["-p:PublishSingleFile=false"], turnedOff.Skip(6));
    }

    [Fact]
    public void AProjectWithSeveralFrameworksAlwaysNamesOne()
    {
        var multi = PublishRulesTests.Facts("net8.0-windows", true, false, true, "net48");
        var arguments = PublishCommandLine.Arguments(multi, multi.Baseline, multi.Baseline, "P");
        Assert.Equal(["-f", "net8.0-windows"], arguments.Skip(6));
    }
}
