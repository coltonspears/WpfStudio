using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Which solution folder each project of a solution is in, as Solution Explorer groups them. No MSBuild runs here.</summary>
public sealed class SolutionFolderTests : IDisposable
{
    private const string FolderType = "2150E333-8FDC-42A3-9474-1A3956D46DE8";
    private const string ProjectType = "FAE04EC0-301F-11D3-BF4B-00C04F79EFBC";
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-SolutionFolders-").FullName;

    [Fact]
    public void ASolutionFileSaysByIdWhichFolderAProjectIsIn()
    {
        var solution = WriteSolution(
        [
            Entry(FolderType, "src", "src", 1),
            Entry(ProjectType, "App", @"src\App\App.csproj", 2),
            // Written after a project that is in it, and named otherwise than any folder on disk.
            Entry(FolderType, "Build tools", "Build tools", 3),
            Entry(ProjectType, "Packer", @"src\Packer\Packer.csproj", 4),
            Entry(ProjectType, "Loose", @"src\Loose\Loose.csproj", 5)
        ],
        // The ids of a section can be in another case than those of the entries.
        [$"{Id(2)} = {Id(1)}", $"{Id(4)} = {Id(3).ToLowerInvariant()}", $"{Id(3)} = {Id(1)}"]);

        var layout = ProjectDiscovery.ReadLayout(solution);

        Assert.Equal([("App", "src"), ("Packer", "src/Build tools"), ("Loose", "")], layout.Projects.Select(project => (project.Name, project.Folder)));
        Assert.Equal(2, layout.SolutionFolders!.Count);
        Assert.Equal("src/Build tools", layout.SolutionFolders[Path.Combine(_root, "src", "Packer", "Packer.csproj")]);
    }

    [Fact]
    public void ASolutionXmlFileNamesAFolderByItsWholePath()
    {
        var solution = Write("Shop.slnx", """
            <Solution>
              <Folder Name="/src/"><File Path="notes.md" /><Project Path="src/App/App.csproj" /></Folder>
              <Folder Name="/src/Build tools/"><Project Path="src/Packer/Packer.csproj" /></Folder>
              <Project Path="src/Loose/Loose.csproj" />
            </Solution>
            """);

        var layout = ProjectDiscovery.ReadLayout(solution);

        Assert.Equal([("App", "src"), ("Packer", "src/Build tools"), ("Loose", "")], layout.Projects.Select(project => (project.Name, project.Folder)));
    }

    [Fact]
    public void FoldersInsideOneAnotherInADamagedFileDoNotHoldUpTheRead()
    {
        var solution = WriteSolution(
        [
            Entry(FolderType, "a", "a", 1),
            Entry(FolderType, "b", "b", 2),
            Entry(ProjectType, "App", @"App\App.csproj", 3),
            Entry(ProjectType, "Lost", @"Lost\Lost.csproj", 4)
        ],
        // Lost is in a folder the file no longer has.
        [$"{Id(1)} = {Id(2)}", $"{Id(2)} = {Id(1)}", $"{Id(3)} = {Id(1)}", $"{Id(4)} = {Id(9)}"]);

        var layout = ProjectDiscovery.ReadLayout(solution);

        Assert.Equal([("App", "b/a"), ("Lost", "")], layout.Projects.Select(project => (project.Name, project.Folder)));
    }

    [Fact]
    public void TheOutlineHasTheFoldersOfTheSolutionBehindAFilter()
    {
        Write("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("Shop.slnx", "<Solution><Folder Name=\"/src/\"><Project Path=\"src/App/App.csproj\" /></Folder></Solution>");
        var filter = Write("Shop.slnf", """{ "solution": { "path": "Shop.slnx", "projects": [ "src\\App\\App.csproj" ] } }""");

        var outline = SolutionOutline.Read(new LoadWorkspaceRequest(filter), out _)!;

        var (project, folder) = Assert.Single(outline.SolutionFolders!);
        Assert.Equal(Assert.Single(outline.Projects).ProjectPath, project);
        Assert.Equal("src", folder);

        // A project opened on its own is in no solution.
        Assert.Null(SolutionOutline.Read(new LoadWorkspaceRequest(project), out _)!.SolutionFolders);
    }

    private static string Id(int number) => $"{{{number:D8}-AAAA-4AAA-8AAA-AAAAAAAAAAAA}}";

    private static string Entry(string type, string name, string path, int id) => $"Project(\"{{{type}}}\") = \"{name}\", \"{path}\", \"{Id(id)}\"\r\nEndProject";

    private string WriteSolution(string[] entries, string[] nested) => Write("Shop.sln", string.Join("\r\n",
    [
        "Microsoft Visual Studio Solution File, Format Version 12.00",
        .. entries,
        "Global",
        "\tGlobalSection(SolutionConfigurationPlatforms) = preSolution",
        "\t\tDebug|Any CPU = Debug|Any CPU",
        "\tEndGlobalSection",
        "\tGlobalSection(NestedProjects) = preSolution",
        .. nested.Select(line => "\t\t" + line),
        "\tEndGlobalSection",
        "EndGlobal",
        ""
    ]));

    private string Write(string name, string text)
    {
        var path = Path.GetFullPath(Path.Combine(_root, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
