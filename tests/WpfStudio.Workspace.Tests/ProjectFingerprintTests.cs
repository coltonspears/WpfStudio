namespace WpfStudio.Workspace.Tests;

/// <summary>A start does without MSBuild only while this stays the same, so everything MSBuild would notice has to change it.</summary>
public sealed class ProjectFingerprintTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-Fingerprint-").FullName;
    private readonly string _project;

    public ProjectFingerprintTests()
    {
        _project = Write("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"..\\build\\common.props\" /></Project>");
        Write("build/common.props", "<Project><Import Project=\"$(MSBuildThisFileDirectory)versions.props\" /></Project>");
        Write("build/versions.props", "<Project />");
        Write("App/Program.cs", "");
        Write("App/Views/View.xaml", "");
        Write("Shared/Linked.cs", "");
    }

    [Theory]
    [InlineData("App/Added.cs")]
    [InlineData("App/Views/Added.xaml")]
    [InlineData("App/New/Folder/Added.txt")]
    [InlineData("Shared/BesideTheLinkedFile.cs")]
    [InlineData("App/App.csproj.user")]
    [InlineData(".editorconfig")]
    [InlineData("Directory.Build.rsp")]
    [InlineData("build/versions.props")]
    [InlineData("build/common.props")]
    public void WhatMSBuildWouldReadChangesIt(string file)
    {
        var before = Compute();
        Write(file, "<Project><!-- changed --></Project>");

        Assert.NotNull(before);
        Assert.NotEqual(before, Compute());
    }

    [Theory]
    [InlineData("App/Program.cs")]
    [InlineData("App/obj/project.g.cs")]
    [InlineData("App/bin/Debug/App.dll")]
    [InlineData("App/.vs/state.json")]
    [InlineData("App/node_modules/library/index.js")]
    [InlineData("Unrelated/File.cs")]
    public void WhatMSBuildDoesNotReadLeavesIt(string file)
    {
        var before = Compute();
        Write(file, "changed");

        Assert.NotNull(before);
        Assert.Equal(before, Compute());
    }

    [Fact]
    public void ADeletedOrRenamedFileChangesIt()
    {
        var before = Compute();
        File.Move(Path.Combine(_root, "App", "Program.cs"), Path.Combine(_root, "App", "Main.cs"));
        var renamed = Compute();
        File.Delete(Path.Combine(_root, "App", "Main.cs"));

        Assert.NotEqual(before, renamed);
        Assert.NotEqual(renamed, Compute());
    }

    [Theory]
    [InlineData("<Import Project=\"$(SomeFolder)\\custom.props\" />")]
    [InlineData("<Import Project=\"..\\build\\*.props\" />")]
    [InlineData("<ItemGroup><Compile Include=\"$(Generated)\\**\\*.cs\" /></ItemGroup>")]
    public void WhatOnlyMSBuildCanWorkOutGivesNone(string element)
    {
        File.WriteAllText(_project, $"<Project Sdk=\"Microsoft.NET.Sdk\">{element}</Project>");

        Assert.Null(Compute());
    }

    [Theory]
    [InlineData("<Import Project=\"$(MSBuildToolsPath)\\Microsoft.CSharp.targets\" />")]
    [InlineData("<ItemGroup><None Remove=\"x\" /><Compile Include=\"Generated\\**\\*.cs\" /></ItemGroup>")]
    [InlineData("<Target Name=\"Late\"><ItemGroup><Copied Include=\"$(OutDir)\\*.dll\" /></ItemGroup></Target>")]
    public void WhatTheToolsetOrABuildBringsDoesNotMatter(string element)
    {
        File.WriteAllText(_project, $"<Project Sdk=\"Microsoft.NET.Sdk\">{element}</Project>");

        Assert.NotNull(Compute());
    }

    [Fact]
    public void AWildcardOutsideTheProjectIsFollowed()
    {
        File.WriteAllText(_project, "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"..\\Extra\\**\\*.cs\" /></ItemGroup></Project>");
        Write("Extra/One.cs", "");
        var before = Compute();
        Write("Extra/Deep/Two.cs", "");

        Assert.NotNull(before);
        Assert.NotEqual(before, Compute());
    }

    [Fact]
    public void AChangeSeenSinceTheModelStartedLoadingGivesNone()
    {
        Assert.NotNull(ProjectFingerprint.Compute([_project], [], null, DateTime.UtcNow.AddMinutes(1)));
        Assert.Null(ProjectFingerprint.Compute([_project], [], null, DateTime.UtcNow.AddMinutes(-1)));
    }

    [Fact]
    public void AnOutputFolderTheLoadItselfCreatedIsNoChange()
    {
        var folder = Path.Combine(_root, "Fresh");
        var project = Write("Fresh/Fresh.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var loading = DateTime.UtcNow.AddMinutes(-1);
        File.SetLastWriteTimeUtc(project, loading.AddMinutes(-1));
        File.SetCreationTimeUtc(project, loading.AddMinutes(-1));
        Directory.CreateDirectory(Path.Combine(folder, "bin"));
        Assert.NotNull(ProjectFingerprint.Compute([project], [], null, loading));

        // A source file that came with it may have missed the load.
        Write("Fresh/Late.cs", "");
        Assert.Null(ProjectFingerprint.Compute([project], [], null, loading));
    }

    private string? Compute() => ProjectFingerprint.Compute([_project], [Path.Combine(_root, "Shared", "Linked.cs")], null, unchangedSince: null);

    private string Write(string name, string text)
    {
        var path = Path.GetFullPath(Path.Combine(_root, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
