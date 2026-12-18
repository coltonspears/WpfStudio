using WpfStudio.Core.Scratchpad;

namespace WpfStudio.Core.Tests.Scratchpad;

/// <summary>Referencing the current project from a scratchpad, with the Windows framework a WPF project needs.</summary>
public sealed class ScratchpadProjectsTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "scratch-root");
    private static readonly string File = Path.Combine(Root, "data", "scratchpads", "Scratch 1.cs");
    private static readonly string Project = Path.Combine(Root, "repo", "My App", "My App.csproj");
    private static string Relative => Path.Combine("..", "..", "repo", "My App", "My App.csproj");
    private static readonly string NL = Environment.NewLine;

    [Fact]
    public void ThePathIsRelativeToTheScratchpadsFolder() => Assert.Equal(Relative, ScratchpadProjects.RelativePath(File, Project));

    [Fact]
    public void AddingAPlainProjectWritesOnlyTheProjectLine()
    {
        var change = ScratchpadProjects.Toggle("x();", File, Project, "My App", ["net10.0"]);
        Assert.True(change.Added);
        Assert.Equal("#:project " + Relative + NL + NL + "x();", change.Text);
        Assert.Equal("The scratchpad now references My App", change.Status);
    }

    [Fact]
    public void AddingAWindowsProjectAlsoSetsItsFramework()
    {
        var change = ScratchpadProjects.Toggle("#:property PublishAot=false\n\nx();\n", File, Project, "My App", ["net8.0-windows"]);
        Assert.Equal("#:property PublishAot=false\n#:project " + Relative + "\n#:property TargetFramework=net8.0-windows\n\nx();\n", change.Text);
        Assert.Equal("The scratchpad now references My App and builds for net8.0-windows, as it does", change.Status);
    }

    [Fact]
    public void ToggleAgainRemovesTheReferenceAndTheFrameworkItAdded()
    {
        var original = "#:property PublishAot=false\n\nx();\n";
        var added = ScratchpadProjects.Toggle(original, File, Project, "My App", ["net8.0-windows"]).Text;
        var removed = ScratchpadProjects.Toggle(added, File, Project, "My App", ["net8.0-windows"]);
        Assert.False(removed.Added);
        Assert.Equal(original, removed.Text);
        Assert.Equal("Removed the reference to My App", removed.Status);
    }

    [Fact]
    public void RemovingKeepsAFrameworkTheUserChangedThemselves()
    {
        var text = "#:project " + Relative + "\n#:property TargetFramework=net10.0-windows\n\nx();\n";
        Assert.Equal("#:property TargetFramework=net10.0-windows\n\nx();\n", ScratchpadProjects.Toggle(text, File, Project, "My App", ["net8.0-windows"]).Text);
    }

    [Fact]
    public void RemovingOneOfTwoWindowsProjectsKeepsTheFrameworkTheOtherNeeds()
    {
        var other = Path.Combine(Root, "repo", "Controls", "Controls.csproj");
        var withBoth = ScratchpadProjects.Toggle("x();\n", File, Project, "My App", ["net8.0-windows"]).Text;
        withBoth = ScratchpadProjects.Toggle(withBoth, File, other, "Controls", ["net8.0-windows"]).Text;

        var withoutApp = ScratchpadProjects.Toggle(withBoth, File, Project, "My App", ["net8.0-windows"]).Text;
        Assert.False(ScratchpadDirectives.HasProject(withoutApp, Relative));
        Assert.Equal("net8.0-windows", ScratchpadDirectives.Property(withoutApp, "TargetFramework"));

        var withoutEither = ScratchpadProjects.Toggle(withoutApp, File, other, "Controls", ["net8.0-windows"]).Text;
        Assert.Null(ScratchpadDirectives.Property(withoutEither, "TargetFramework"));
        Assert.Equal("x();\n", withoutEither);
    }

    [Fact]
    public void TheNewestWindowsFrameworkOfAMultiTargetedProjectIsUsed()
    {
        Assert.Equal("net10.0-windows10.0.19041.0", ScratchpadProjects.WindowsTarget(["net48", "net8.0-windows", "net10.0-windows10.0.19041.0", "net9.0"]));
        Assert.Null(ScratchpadProjects.WindowsTarget(["net8.0", "netstandard2.0"]));
    }

    [Fact]
    public void FrameworksComeFromTheLanguageServiceOrTheProjectFile()
    {
        Assert.Equal(["net8.0-windows"], ScratchpadProjects.Frameworks("net8.0-windows", "<TargetFrameworks>net48;net9.0</TargetFrameworks>"));
        Assert.Equal(["net48", "net9.0-windows"], ScratchpadProjects.Frameworks(null, "<Project><PropertyGroup>\n  <TargetFrameworks> net48; net9.0-windows </TargetFrameworks>\n</PropertyGroup></Project>"));
        Assert.Equal(["net8.0"], ScratchpadProjects.Frameworks("", "<TargetFramework>net8.0</TargetFramework>"));
        Assert.Empty(ScratchpadProjects.Frameworks(null, null));
    }

    [Theory]
    [InlineData("net48", true)]
    [InlineData("net472", true)]
    [InlineData("net35", true)]
    [InlineData("net8.0", false)]
    [InlineData("net8.0-windows", false)]
    [InlineData("netstandard2.0", false)]
    public void DotNetFrameworkMonikersAreRecognized(string framework, bool isNetFramework) => Assert.Equal(isNetFramework, ScratchpadProjects.IsNetFramework(framework));

    [Fact]
    public void ADotNetFrameworkProjectCannotBeReferenced()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ScratchpadProjects.Toggle("x();", File, Project, "Legacy", ["net48"]));
        Assert.Equal("Legacy targets .NET Framework. A scratchpad runs on .NET 10 and can reference only .NET (SDK-style) projects.", error.Message);
        Assert.Throws<InvalidOperationException>(() => ScratchpadProjects.Toggle("x();", File, Project, "Legacy", [], isSdkStyle: false));
    }

    [Fact]
    public void AnExistingReferenceIsRemovedEvenWhenTheProjectNowTargetsDotNetFramework() =>
        Assert.False(ScratchpadProjects.Toggle("#:project " + Relative + "\nx();", File, Project, "Legacy", ["net48"]).Added);
}
