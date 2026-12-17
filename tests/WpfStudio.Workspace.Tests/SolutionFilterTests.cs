using System.Text.Json;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Solution filters (.slnf), the projects a load starts from, and which projects need which. No MSBuild runs here.</summary>
public sealed class SolutionFilterTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-SolutionFilter-").FullName;
    private string App => Path.Combine(_root, "src", "App", "App.csproj");
    private string Library => Path.Combine(_root, "src", "Library", "Library.csproj");
    private string Core => Path.Combine(_root, "src", "Core", "Core.csproj");
    private string Tools => Path.Combine(_root, "tools", "Tools.csproj");

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private string Write(string relativePath, string text)
    {
        var path = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Project(params string[] references) => "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup>"
        + string.Concat(references.Select(reference => $"<ProjectReference Include=\"{reference}\" />")) + "</ItemGroup></Project>";

    /// <summary>App references Library, Library references Core, Tools stands alone. The solution lists them with backslashes, as Visual Studio does.</summary>
    private string WriteSolution()
    {
        Write("src/App/App.csproj", Project(@"..\Library\Library.csproj"));
        Write("src/Library/Library.csproj", Project("../Core/Core.csproj"));
        Write("src/Core/Core.csproj", Project());
        Write("tools/Tools.csproj", Project());
        return Write("Shop.sln", string.Join("\r\n",
            "Microsoft Visual Studio Solution File, Format Version 12.00",
            "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"src\\App\\App.csproj\", \"{11111111-1111-1111-1111-111111111111}\"", "EndProject",
            "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"Library\", \"src\\Library\\Library.csproj\", \"{22222222-2222-2222-2222-222222222222}\"", "EndProject",
            "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"Core\", \"src\\Core\\Core.csproj\", \"{33333333-3333-3333-3333-333333333333}\"", "EndProject",
            "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"Tools\", \"tools\\Tools.csproj\", \"{44444444-4444-4444-4444-444444444444}\"", "EndProject",
            "Global", "GlobalSection(SolutionConfigurationPlatforms) = preSolution", "  Debug|Any CPU = Debug|Any CPU", "  Shipping|x64 = Shipping|x64", "EndGlobalSection", "EndGlobal", ""));
    }

    [Fact]
    public void AFilterNamesItsSolutionAndProjectsRelativeToTheSolutionWithBackslashes()
    {
        var solution = WriteSolution();
        // Kept in a folder of its own: the solution is found from the filter, the projects from the solution.
        var filter = Write("filters/App only.slnf", """
            {
              // Visual Studio writes no comments, but people do.
              "solution": {
                "path": "..\\Shop.sln",
                "projects": [ "src\\Library\\Library.csproj", "src\\App\\App.csproj", ],
              }
            }
            """);

        var layout = ProjectDiscovery.ReadLayout(filter);

        Assert.Equal(filter, layout.Path);
        Assert.Equal(solution, layout.SolutionPath);
        Assert.Equal([App, Library, Core, Tools], layout.Projects.Select(project => project.Path));
        Assert.Equal(@"src\App\App.csproj", layout.Projects[0].Listed);
        // In the solution's order, whatever order the filter lists them in.
        Assert.Equal([App, Library], layout.Chosen);
        Assert.Empty(layout.Issues);
        Assert.Equal([App, Library], ProjectDiscovery.GetProjectPaths(filter));
        Assert.Equal(["Debug", "Shipping"], ProjectDiscovery.GetDeclaredConfigurations(filter));
        Assert.Equal(solution, ProjectDiscovery.SolutionOf(filter));
        Assert.True(ProjectDiscovery.IsWorkspaceFile(filter));
    }

    [Fact]
    public void AFilterWithForwardSlashesAndAnAbsoluteSolutionPathReadsTheSame()
    {
        var solution = WriteSolution();
        var filter = Write("elsewhere/Part.SLNF", JsonSerializer.Serialize(new { solution = new { path = solution, projects = new[] { "tools/Tools.csproj" } } }));

        var layout = ProjectDiscovery.ReadLayout(filter);

        Assert.Equal(solution, layout.SolutionPath);
        Assert.Equal([Tools], layout.Chosen);
    }

    [Fact]
    public void AProjectTheSolutionDoesNotContainIsLeftOutAndSaidSo()
    {
        WriteSolution();
        var filter = Write("Shop.slnf", """{ "solution": { "path": "Shop.sln", "projects": [ "src\\App\\App.csproj", "src\\Gone\\Gone.csproj" ] } }""");

        var layout = ProjectDiscovery.ReadLayout(filter);

        Assert.Equal([App], layout.Chosen);
        var issue = Assert.Single(layout.Issues);
        Assert.Contains("Gone.csproj", issue);
        Assert.Contains("Shop.sln does not contain", issue);
        Assert.Equal([App], ProjectDiscovery.RootsOf(layout, null));
    }

    [Fact]
    public void AFilterWhoseSolutionIsMissingSaysWhichSolution()
    {
        var filter = Write("Shop.slnf", """{ "solution": { "path": "Moved\\Shop.sln", "projects": [] } }""");

        var error = Assert.Throws<FileNotFoundException>(() => ProjectDiscovery.ReadLayout(filter));

        Assert.Contains("Shop.slnf points at a solution that does not exist", error.Message);
        Assert.Equal(Path.Combine(_root, "Moved", "Shop.sln"), error.FileName);
        // The SDK is still chosen from somewhere, and configurations fall back to the defaults.
        Assert.Equal(Path.Combine(_root, "Moved", "Shop.sln"), ProjectDiscovery.SolutionOf(filter));
        Assert.Empty(ProjectDiscovery.GetDeclaredConfigurations(filter));
        Assert.False(ProjectDiscovery.RequiresFrameworkMSBuild(filter));
    }

    [Theory]
    [InlineData("{ \"solution\": { \"path\": \"Shop.sln\", \"projects\": [ ")]
    [InlineData("not json at all")]
    [InlineData("[]")]
    [InlineData("{ \"solution\": \"Shop.sln\" }")]
    [InlineData("{ \"solution\": { \"projects\": [] } }")]
    [InlineData("{ \"solution\": { \"path\": \"\", \"projects\": [] } }")]
    [InlineData("{ \"solution\": { \"path\": \"Shop.sln\" } }")]
    [InlineData("{ \"solution\": { \"path\": \"Shop.sln\", \"projects\": \"src\\\\App\\\\App.csproj\" } }")]
    public void AMalformedFilterIsRefusedWithItsName(string text)
    {
        WriteSolution();
        var filter = Write("Broken.slnf", text);

        var error = Assert.Throws<InvalidDataException>(() => ProjectDiscovery.ReadLayout(filter));

        Assert.StartsWith("Broken.slnf is not a solution filter", error.Message);
        Assert.Throws<InvalidDataException>(() => ProjectDiscovery.GetProjectPaths(filter));
        Assert.Equal(filter, ProjectDiscovery.SolutionOf(filter));
        Assert.Empty(ProjectDiscovery.GetDeclaredConfigurations(filter));
    }

    [Fact]
    public void AnEntryThatIsNotTextIsSkipped()
    {
        WriteSolution();
        var filter = Write("Shop.slnf", """{ "solution": { "path": "Shop.sln", "projects": [ 7, null, "tools\\Tools.csproj" ] } }""");

        Assert.Equal([Tools], ProjectDiscovery.ReadLayout(filter).Chosen);
    }

    [Fact]
    public void ASolutionOrAProjectIsALayoutWithNothingChosen()
    {
        var solution = WriteSolution();

        var whole = ProjectDiscovery.ReadLayout(solution);
        Assert.Equal(solution, whole.SolutionPath);
        Assert.Null(whole.Chosen);
        Assert.Equal(4, whole.Projects.Count);

        var alone = ProjectDiscovery.ReadLayout(App);
        Assert.Null(alone.SolutionPath);
        Assert.Equal([App], alone.Projects.Select(project => project.Path));
        // A project opened on its own has no solution to choose from.
        Assert.Equal([App], ProjectDiscovery.RootsOf(alone, [Tools]));
        Assert.Throws<ArgumentException>(() => ProjectDiscovery.ReadLayout(Path.Combine(_root, "notes.txt")));
    }

    [Fact]
    public void TheProjectsAskedForWinOverTheFileAndUnknownOnesAreDropped()
    {
        var solution = WriteSolution();
        var filter = Write("Shop.slnf", """{ "solution": { "path": "Shop.sln", "projects": [ "src\\App\\App.csproj" ] } }""");
        var whole = ProjectDiscovery.ReadLayout(solution);
        var filtered = ProjectDiscovery.ReadLayout(filter);

        Assert.Equal(4, ProjectDiscovery.RootsOf(whole, null).Count);
        Assert.Equal(4, ProjectDiscovery.RootsOf(whole, []).Count);
        // In the solution's order, whatever the casing and order asked for.
        Assert.Equal([Library, Tools], ProjectDiscovery.RootsOf(whole, [Tools.ToUpperInvariant(), Library, Path.Combine(_root, "Gone.csproj")]));
        Assert.Equal([App], ProjectDiscovery.RootsOf(filtered, null));
        // A personal choice made on top of a filter file can add projects the file leaves out.
        Assert.Equal([Core, Tools], ProjectDiscovery.RootsOf(filtered, [Tools, Core]));
        // Everything asked for is gone from the solution: the file decides again.
        Assert.Equal([App], ProjectDiscovery.RootsOf(filtered, [Path.Combine(_root, "Gone.csproj")]));
        Assert.Equal(4, ProjectDiscovery.RootsOf(whole, [Path.Combine(_root, "Gone.csproj")]).Count);
    }

    [Fact]
    public void AWrittenFilterRepeatsTheSolutionsOwnProjectTextAndReadsBack()
    {
        var solution = WriteSolution();
        var projects = ProjectDiscovery.ReadLayout(solution).Projects;
        var chosen = projects.Where(project => project.Path == Tools || project.Path == App).ToArray();

        // Saved by the user: the solution relative to the filter's folder, with backslashes, as Visual Studio writes it.
        var saved = ProjectDiscovery.CreateSolutionFilter(solution, chosen, Path.Combine(_root, "filters"));
        using (var json = JsonDocument.Parse(saved))
        {
            var written = json.RootElement.GetProperty("solution");
            Assert.Equal(@"..\Shop.sln", written.GetProperty("path").GetString());
            Assert.Equal([@"src\App\App.csproj", @"tools\Tools.csproj"], written.GetProperty("projects").EnumerateArray().Select(project => project.GetString()));
        }
        Assert.Equal([App, Tools], ProjectDiscovery.ReadLayout(Write("filters/Saved.slnf", saved)).Chosen);

        // Written for one load or build: kept away from the solution, so it names the solution by its full path.
        var temporary = ProjectDiscovery.WriteTemporarySolutionFilter(solution, chosen);
        try
        {
            Assert.False(temporary.StartsWith(_root, StringComparison.OrdinalIgnoreCase));
            var layout = ProjectDiscovery.ReadLayout(temporary);
            Assert.Equal(solution, layout.SolutionPath);
            Assert.Equal([App, Tools], layout.Chosen);
        }
        finally { ProjectDiscovery.DeleteTemporary(temporary); }
        Assert.False(File.Exists(temporary));
        ProjectDiscovery.DeleteTemporary(temporary);
    }

    [Fact]
    public void ASolutionXmlFileKeepsItsForwardSlashesAsBackslashesInAFilter()
    {
        Write("src/App/App.csproj", Project());
        var solution = Write("Shop.slnx", "<Solution><Folder Name=\"/src/\"><Project Path=\"src/App/App.csproj\" /></Folder><Project Path=\"docs/Docs.shproj\" /></Solution>");

        var layout = ProjectDiscovery.ReadLayout(solution);
        var project = Assert.Single(layout.Projects);
        Assert.Equal("src/App/App.csproj", project.Listed);
        using var json = JsonDocument.Parse(ProjectDiscovery.CreateSolutionFilter(solution, layout.Projects, _root));
        Assert.Equal("Shop.slnx", json.RootElement.GetProperty("solution").GetProperty("path").GetString());
        Assert.Equal(@"src\App\App.csproj", Assert.Single(json.RootElement.GetProperty("solution").GetProperty("projects").EnumerateArray()).GetString());
    }

    [Fact]
    public void ReferencesAreReadFromProjectFilesAndFollowedToTheEnd()
    {
        WriteSolution();

        var references = ProjectDiscovery.ReadProjectReferences([App, Tools]);

        Assert.Equal([Library], references[App]);
        Assert.Equal([Core], references[Library]);
        Assert.Empty(references[Core]);
        Assert.Empty(references[Tools]);
        Assert.Equal([App, Core, Library], ProjectDiscovery.ReferenceClosure([App], references).Order(StringComparer.Ordinal));
        Assert.Equal([Tools], ProjectDiscovery.ReferenceClosure([Tools], references));
        Assert.Empty(ProjectDiscovery.ReferenceClosure([], references));
        // A project nobody read is still itself.
        Assert.Equal([Path.Combine(_root, "Unknown.csproj")], ProjectDiscovery.ReferenceClosure([Path.Combine(_root, "Unknown.csproj")], references));
    }

    [Fact]
    public void UnreadableMissingAndCircularReferencesDoNotStopTheWalk()
    {
        var first = Write("a/A.csproj", Project(@"..\b\B.csproj", @"..\broken\Broken.csproj", @"..\gone\Gone.csproj", @"$(Shared)\Shared.csproj", @"..\b\B.csproj"));
        var second = Write("b/B.csproj", Project(@"..\a\A.csproj"));
        var broken = Write("broken/Broken.csproj", "<Project><ItemGroup><ProjectReference Include=");

        var references = ProjectDiscovery.ReadProjectReferences([first]);

        // The missing project and the one named by a property are no files to load; the broken one is, with nothing known beyond it.
        Assert.Equal([second, broken], references[first]);
        Assert.Equal([first], references[second]);
        Assert.Empty(references[broken]);
        Assert.Equal([first, second, broken], ProjectDiscovery.ReferenceClosure([second], references).Order(StringComparer.Ordinal));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => ProjectDiscovery.ReadProjectReferences([first], cancelled.Token));
    }

    [Fact]
    public void AProjectIsNeededByTheChosenProjectsThatReachIt()
    {
        WriteSolution();
        var references = ProjectDiscovery.ReadProjectReferences([App, Library, Core, Tools]);

        Assert.Equal([App, Library], ProjectDiscovery.Dependents(Core, [App, Library, Core, Tools], references));
        Assert.Equal([App], ProjectDiscovery.Dependents(Library, [App, Tools], references));
        Assert.Empty(ProjectDiscovery.Dependents(App, [App, Library, Core, Tools], references));
        Assert.Empty(ProjectDiscovery.Dependents(Tools, [App], references));
    }

    [Fact]
    public void EachProjectLoadedForAnotherNamesTheChosenProjectsThatNeedIt()
    {
        WriteSolution();
        var references = ProjectDiscovery.ReadProjectReferences([App, Library, Core, Tools]);

        var needed = ProjectDiscovery.NeededBy([App, Tools, App], references);

        Assert.Equal([App], needed[Library]);
        Assert.Equal([App], needed[Core]);
        Assert.False(needed.ContainsKey(App));
        Assert.False(needed.ContainsKey(Tools));
        // A chosen project that another chosen project needs is listed under it, so it cannot be left out alone.
        var both = ProjectDiscovery.NeededBy([Library, App], references);
        Assert.Equal([App], both[Library]);
        Assert.Equal([Library, App], both[Core]);
        Assert.Empty(ProjectDiscovery.NeededBy([], references));
    }

    [Fact]
    public void AFileBelongsToTheProjectThatListsItAndOtherwiseToTheNearestProjectFolder()
    {
        string shared = Path.Combine(_root, "shared", "Version.cs"), view = Path.Combine(_root, "src", "App", "Views", "Main.xaml");
        string nested = Path.Combine(_root, "src", "App", "Plugins", "Plugin.csproj"), pluginFile = Path.Combine(_root, "src", "App", "Plugins", "Start.cs");
        WorkspaceProject Model(string path, params string[] files) =>
            new(path, Path.GetFileNameWithoutExtension(path), path, "net10.0", null, false, files.Select(file => new WorkspaceFile(file, Path.GetFileName(file), "Compile")).ToArray());
        WorkspaceProject[] projects = [Model(Library, shared), Model(App, view, shared, pluginFile), Model(nested, pluginFile), Model(Tools)];

        Assert.Equal(App, ProjectDiscovery.OwningProject(projects, view)?.ProjectPath);
        Assert.Equal(App, ProjectDiscovery.OwningProject(projects, view.ToUpperInvariant())?.ProjectPath);
        // Two projects list it and neither folder holds it: the first in the solution's order.
        Assert.Equal(Library, ProjectDiscovery.OwningProject(projects, shared)?.ProjectPath);
        // Two projects list it; the one whose own folder is nearest holds it.
        Assert.Equal(nested, ProjectDiscovery.OwningProject(projects, pluginFile)?.ProjectPath);
        // Listed by none: a new file, a note, the folder of a project.
        Assert.Equal(nested, ProjectDiscovery.OwningProject(projects, Path.Combine(_root, "src", "App", "Plugins", "New.cs"))?.ProjectPath);
        Assert.Equal(App, ProjectDiscovery.OwningProject(projects, Path.Combine(_root, "src", "App", "notes.md"))?.ProjectPath);
        Assert.Equal(Tools, ProjectDiscovery.OwningProject(projects, Tools)?.ProjectPath);
        // "App2" is not inside "App".
        Assert.Null(ProjectDiscovery.OwningProject(projects, Path.Combine(_root, "src", "App2", "Other.cs")));
        Assert.Null(ProjectDiscovery.OwningProject(projects, Path.Combine(_root, "README.md")));
        Assert.Null(ProjectDiscovery.OwningProject(projects, null));
        Assert.Null(ProjectDiscovery.OwningProject(projects, ""));
        Assert.Null(ProjectDiscovery.OwningProject([], view));
    }
}
