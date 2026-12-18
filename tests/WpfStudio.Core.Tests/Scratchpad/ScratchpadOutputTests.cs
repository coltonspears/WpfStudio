using WpfStudio.Core.Scratchpad;

namespace WpfStudio.Core.Tests.Scratchpad;

/// <summary>Reading `dotnet run file.cs` output: diagnostics, the end of the build, stack frames, the SDK version and package searches.</summary>
public sealed class ScratchpadOutputTests
{
    [Fact]
    public void ReadsACompilerErrorWithSpacesInThePath()
    {
        var diagnostic = ScratchpadOutput.ParseDiagnostic("/home/me/My Data/scratchpads/Scratch 1.cs(12,9): error CS1002: ; expected");
        Assert.Equal(new ScratchpadDiagnostic("/home/me/My Data/scratchpads/Scratch 1.cs", 12, 9, "error", "CS1002", "; expected"), diagnostic);
        Assert.True(diagnostic!.IsError);
        Assert.True(diagnostic.HasLocation);
    }

    [Fact]
    public void ReadsAWindowsPathWithParenthesesAndTheProjectSuffix()
    {
        var diagnostic = ScratchpadOutput.ParseDiagnostic(@"C:\Users\Ann (work)\AppData\Local\WpfStudio\scratchpads\Dates (old).cs(3,15): warning CS0168: The variable 'x' is declared but never used [C:\Users\Ann (work)\AppData\Local\WpfStudio\scratchpads\Dates (old).cs.csproj]");
        Assert.Equal(@"C:\Users\Ann (work)\AppData\Local\WpfStudio\scratchpads\Dates (old).cs", diagnostic!.Path);
        Assert.Equal((3, 15, "warning", "CS0168", "The variable 'x' is declared but never used"), (diagnostic.Line, diagnostic.Column, diagnostic.Severity, diagnostic.Code, diagnostic.Message));
    }

    [Fact]
    public void ReadsARangeLocation() =>
        Assert.Equal((4, 1), ScratchpadOutput.ParseDiagnostic("a.cs(4,1,4,9): error CS0103: The name 'y' does not exist in the current context") is { } d ? (d.Line, d.Column) : (0, 0));

    [Fact]
    public void ReadsAnAnalyzerWarningCode() =>
        Assert.Equal("IL2026", ScratchpadOutput.ParseDiagnostic("/s/Scratch 1.cs(15,18): warning IL2026: Using member 'X' can break functionality when trimming.")?.Code);

    [Fact]
    public void ReadsAProjectWideRestoreError()
    {
        var diagnostic = ScratchpadOutput.ParseDiagnostic("/s/W1.cs.csproj : error NU1201: Project Wpf is not compatible with net10.0 (.NETCoreApp,Version=v10.0). Project Wpf supports: net10.0-windows7.0 (.NETCoreApp,Version=v10.0)");
        Assert.Equal(("/s/W1.cs.csproj", 0, "NU1201"), (diagnostic!.Path, diagnostic.Line, diagnostic.Code));
        Assert.False(diagnostic.HasLocation);
        Assert.StartsWith("Project Wpf is not compatible", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsAWindowsProjectWideError() =>
        Assert.Equal(@"C:\s (x)\P.cs.csproj", ScratchpadOutput.ParseDiagnostic(@"C:\s (x)\P.cs.csproj : error NU1101: Unable to find package Nope. No packages exist with this id in source(s): nuget.org")?.Path);

    [Theory]
    [InlineData("Hello, world")]
    [InlineData("")]
    [InlineData("  Restored /s/P.cs.csproj (in 255 ms).")]
    [InlineData("error: something without a code")]
    [InlineData("Result (1,2): fine")]
    public void OrdinaryLinesAreNotDiagnostics(string line) => Assert.Null(ScratchpadOutput.ParseDiagnostic(line));

    [Fact]
    public void RepeatedDiagnosticsAreCountedOnce()
    {
        var lines = new[]
        {
            "/s/a.cs(1,25): error CS1002: ; expected",
            "/s/a.cs(2,5): warning CS0168: The variable 'unused' is declared but never used",
            "/s/a.cs(1,25): error CS1002: ; expected",
            "/s/a.cs(3,1): error CS0103: The name 'y' does not exist in the current context",
        };
        var diagnostics = ScratchpadOutput.Diagnostics(lines);
        Assert.Equal([("CS1002", 1), ("CS0168", 2), ("CS0103", 3)], diagnostics.Select(d => (d.Code, d.Line)));
        Assert.Equal("2 errors; first at line 1", ScratchpadOutput.Summary(diagnostics, "/s/a.cs"));
    }

    [Fact]
    public void TheSummaryCountsWarningsWhenThereAreNoErrors()
    {
        Assert.Equal("1 warning", ScratchpadOutput.Summary([new("/s/a.cs", 2, 5, "warning", "CS0168", "x")], "/s/a.cs"));
        Assert.Equal("", ScratchpadOutput.Summary([], "/s/a.cs"));
    }

    [Fact]
    public void TheSummaryNamesTheFirstLineOnlyForErrorsInTheScratchpad() =>
        Assert.Equal("1 error", ScratchpadOutput.Summary([new("/s/a.cs.csproj", 0, 0, "error", "NU1101", "Unable to find package")], "/s/a.cs"));

    [Fact]
    public void TheBuildEndsAtTheScratchpadsOwnOutputLine()
    {
        const string file = "/home/me/scratchpads/Scratch 1.cs";
        Assert.True(ScratchpadOutput.IsBuildEnd("  Scratch 1.cs -> /root/.local/share/dotnet/runfile/Scratch 1-6503/bin/debug/Scratch 1.dll", file));
        Assert.False(ScratchpadOutput.IsBuildEnd("  Lib -> /repo/Lib/bin/Debug/net10.0/Lib.dll", file));
        Assert.False(ScratchpadOutput.IsBuildEnd("Scratch 1.cs -> printed by the program", file));
    }

    [Theory]
    [InlineData("  Determining projects to restore...", true)]
    [InlineData("  Restored /s/P.cs.csproj (in 255 ms).", true)]
    [InlineData("  All projects are up-to-date for restore.", true)]
    [InlineData("  1 of 2 projects are up-to-date for restore.", true)]
    [InlineData("  Failed to restore /s/W1.cs.csproj (in 337 ms).", true)]
    [InlineData("  Lib -> /repo/Lib/bin/Debug/net10.0/Lib.dll", true)]
    [InlineData("The build failed. Fix the build errors and run again.", true)]
    [InlineData("/s/a.cs(1,25): error CS1002: ; expected", true)]
    [InlineData("", true)]
    [InlineData("Hello from Scratch 1: the sum is 15", false)]
    [InlineData("Unhandled exception. System.InvalidOperationException: boom", false)]
    [InlineData("  indented program output", false)]
    public void BuildLinesAreToldFromTheProgramsOutput(string line, bool isBuild) => Assert.Equal(isBuild, ScratchpadOutput.IsBuildLine(line));

    [Fact]
    public void ReadsStackFramesThatNameASourceLine()
    {
        var lines = new[]
        {
            "Unhandled exception. System.InvalidOperationException: boom",
            "   at Program.<<Main>$>g__Fail|0_0(Int32 depth) in /home/me/scratch pads/Scratch 1.cs:line 7",
            "   at Program.<Main>$(String[] args) in /home/me/scratch pads/Scratch 1.cs:line 2",
            "   at System.Linq.Enumerable.First[TSource](IEnumerable`1 source)",
            "   at Lib.Greeter.Hello(String name) in /repo/Lib/Greeter.cs:line 3",
        };
        var frames = ScratchpadOutput.FramesIn(lines, "/home/me/scratch pads/Scratch 1.cs");
        Assert.Equal([("Program.<<Main>$>g__Fail|0_0(Int32 depth)", 7), ("Program.<Main>$(String[] args)", 2)], frames.Select(frame => (frame.Method, frame.Line)));
        Assert.Equal(new ScratchpadStackFrame("Lib.Greeter.Hello(String name)", "/repo/Lib/Greeter.cs", 3), ScratchpadOutput.ParseFrame(lines[4]));
        Assert.Null(ScratchpadOutput.ParseFrame(lines[3]));
    }

    [Fact]
    public void ReadsAWindowsStackFrame() =>
        Assert.Equal(new ScratchpadStackFrame("Program.<Main>$(String[] args)", @"C:\Users\Ann (work)\scratchpads\Scratch 1.cs", 12),
            ScratchpadOutput.ParseFrame(@"   at Program.<Main>$(String[] args) in C:\Users\Ann (work)\scratchpads\Scratch 1.cs:line 12"));

    [Fact]
    public void TimesAreShownInSecondsOrMilliseconds()
    {
        Assert.Equal("350 ms", ScratchpadOutput.Seconds(TimeSpan.FromMilliseconds(350)));
        Assert.Equal("2.1 s", ScratchpadOutput.Seconds(TimeSpan.FromMilliseconds(2149)));
        Assert.Equal("0 ms", ScratchpadOutput.Seconds(TimeSpan.Zero));
    }

    [Theory]
    [InlineData("10.0.405", true)]
    [InlineData("10.0.100", true)]
    [InlineData("11.0.100-preview.1.26101.1", true)]
    [InlineData("10.0.100-rc.2.25502.107", true)]
    [InlineData("10.0.100-preview.3.25201.16", false)]
    [InlineData("9.0.306", false)]
    [InlineData("8.0.414", false)]
    public void TheSdkMustBeTenOrLater(string version, bool canRun)
    {
        var check = ScratchpadRunner.ReadSdkVersion(0, version + Environment.NewLine);
        Assert.Equal(canRun, check.CanRun);
        Assert.Equal(version, check.Version);
        if (!canRun) Assert.Equal($"Scratchpads need the .NET 10 SDK or later, which can run a single C# file. dotnet here is SDK {version}; install a newer SDK from https://dot.net (a global.json can also select an older one).", check.Message);
        else Assert.Equal("", check.Message);
    }

    [Fact]
    public void NoSdkSaysWhatToInstall()
    {
        var check = ScratchpadRunner.ReadSdkVersion(-2147450735, "The command could not be loaded, possibly because:\n  * You intended to execute a .NET application:");
        Assert.False(check.CanRun);
        Assert.Null(check.Version);
        Assert.Equal("No .NET SDK was found. Install the .NET 10 SDK or later from https://dot.net to run scratchpads. dotnet said: The command could not be loaded, possibly because:", check.Message);
    }

    [Fact]
    public void TheVersionIsTheLastLineThatStartsWithADigit() =>
        Assert.Equal("10.0.405", ScratchpadRunner.ReadSdkVersion(0, "Welcome to .NET!\n10.0.405\n").Version);

    [Theory]
    [InlineData("Humanizer.Core", null)]
    [InlineData("Microsoft.Extensions.Logging.Abstractions", null)]
    [InlineData("my-package_2", null)]
    [InlineData("", null)]
    [InlineData("Two..Dots", "A package id is letters, digits and underscores, in parts joined by single dots or dashes (for example Humanizer.Core).")]
    [InlineData(".Leading", "A package id is letters, digits and underscores, in parts joined by single dots or dashes (for example Humanizer.Core).")]
    [InlineData("With space", "A package id is letters, digits and underscores, in parts joined by single dots or dashes (for example Humanizer.Core).")]
    [InlineData("Id@1.0.0", "A package id is letters, digits and underscores, in parts joined by single dots or dashes (for example Humanizer.Core).")]
    public void PackageIdsFollowNuGetsRules(string id, string? error)
    {
        Assert.Equal(error, ScratchpadPackages.IdError(id));
        Assert.Equal(error is null && id.Length > 0, ScratchpadPackages.IsValidId(id));
    }

    [Fact]
    public void APackageIdHasAtMostAHundredCharacters()
    {
        Assert.Equal("A package id has at most 100 characters.", ScratchpadPackages.IdError(new string('a', 101)));
        Assert.True(ScratchpadPackages.IsValidId(new string('a', 100)));
    }

    // Captured from `dotnet package search Humanizer.Core --exact-match --prerelease --format json` with SDK 10.0.405, shortened.
    private const string ExactSearch = """
        {
          "version": 2,
          "problems": [],
          "searchResult": [
            {
              "sourceName": "nuget.org",
              "packages": [
                { "id": "Humanizer.Core", "version": "2.14.1" },
                { "id": "Humanizer.Core", "version": "3.0.0-beta.54" },
                { "id": "Humanizer.Core", "version": "2.8.26" },
                { "id": "Humanizer.Core", "version": "3.0.10" }
              ]
            },
            {
              "sourceName": "local",
              "packages": [ { "id": "humanizer.core", "version": "2.14.1" } ]
            }
          ]
        }
        """;

    [Fact]
    public void VersionsAreNewestFirstWithoutDuplicates()
    {
        var search = ScratchpadPackages.ReadSearch(ExactSearch);
        Assert.Equal("", search.Problem);
        Assert.Equal(["3.0.10", "2.14.1", "2.8.26"], ScratchpadPackages.Versions(search, "humanizer.core", includePrerelease: false));
        Assert.Equal(["3.0.10", "3.0.0-beta.54", "2.14.1", "2.8.26"], ScratchpadPackages.Versions(search, "Humanizer.Core", includePrerelease: true));
    }

    [Fact]
    public void SearchProblemsAreReadAndIdsKeepTheirRanking()
    {
        const string json = """
            Some notice before the JSON
            {
              "version": 2,
              "problems": [ { "text": "Top-level problem.", "problemType": "Warning" } ],
              "searchResult": [
                { "sourceName": "nuget.org", "problems": [ { "text": "Failed to retrieve metadata from source 'https://example/query'.", "problemType": "Error" } ], "packages": [] },
                { "sourceName": "other", "packages": [ { "id": "Zeta", "latestVersion": "1.0.0" }, { "id": "Alpha", "latestVersion": "2.0.0" }, { "id": "zeta", "latestVersion": "1.0.0" } ] }
              ]
            }
            """;
        var search = ScratchpadPackages.ReadSearch(json);
        Assert.Equal("Top-level problem. Failed to retrieve metadata from source 'https://example/query'.", search.Problem);
        Assert.Equal(["Zeta", "Alpha"], ScratchpadPackages.Ids(search));
        Assert.Equal(["1.0.0"], ScratchpadPackages.Versions(search, "Zeta", includePrerelease: true));
    }

    [Fact]
    public void UnreadableSearchOutputSaysWhatCameBack()
    {
        Assert.Equal("error: Unrecognized command or argument 'search'", ScratchpadPackages.ReadSearch("error: Unrecognized command or argument 'search'\n").Problem);
        Assert.Empty(ScratchpadPackages.ReadSearch("{ not json").Packages);
    }
}
