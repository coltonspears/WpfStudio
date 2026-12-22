using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

public sealed class SolutionOutlineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-Outline-").FullName;

    [Fact]
    public void WithoutASavedModelTheProjectFilesSayWhatThereIs()
    {
        Write("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>WinExe</OutputType><TargetFrameworks>net10.0-windows;net8.0-windows</TargetFrameworks></PropertyGroup><ItemGroup><PackageReference Include=\"Demo\" Version=\"1.2.3\" /><ProjectReference Include=\"..\\Shared\\Shared.csproj\" /></ItemGroup></Project>");
        Write("App/MainWindow.xaml", "<Window />");
        Write("App/Views/OrderView.xaml.cs", "");
        Write("App/obj/Generated.cs", "");
        Write("App/bin/Debug/Copy.cs", "");
        Write("App/.vs/state.json", "");
        Write("App/App.csproj.user", "<Project />");
        Write("Shared/Shared.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        Write("Shared/Order.cs", "");
        // Only the application is listed: the library comes with it because it is referenced.
        var solution = Write("Shop.slnx", "<Solution><Project Path=\"App/App.csproj\" /></Solution>");

        var outline = SolutionOutline.Read(new LoadWorkspaceRequest(solution), out bool saved)!;

        Assert.False(saved);
        Assert.True(outline.Cached);
        Assert.False(outline.Verified);
        Assert.Equal(solution, outline.SolutionPath);
        Assert.Equal(["App", "Shared"], outline.Projects.Select(project => project.Name));
        var app = outline.Projects[0];
        Assert.True(app.IsExecutable);
        Assert.False(outline.Projects[1].IsExecutable);
        Assert.Equal("net10.0-windows", app.TargetFramework);
        Assert.Equal([("MainWindow.xaml", "Page"), ("OrderView.xaml.cs", "Compile")], app.Files.Where(file => file.Name != "App.csproj").Select(file => (file.Name, file.Kind)).Order());
        Assert.Contains(app.Dependencies!, dependency => dependency is { Kind: "Package", Name: "Demo", Version: "1.2.3" });
        Assert.Contains(app.Dependencies!, dependency => dependency is { Kind: "Project", Name: "Shared" });
    }

    [Fact]
    public void AnOlderProjectShowsTheFilesItLists()
    {
        var project = Write("Old/Old.csproj", """
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup><OutputType>Library</OutputType><AssemblyName>Old.Core</AssemblyName></PropertyGroup>
              <ItemGroup><Compile Include="Listed.cs" /><Compile Include="Missing.cs" /><Page Include="View.xaml" /><Reference Include="System.Xaml" /></ItemGroup>
              <Import Project="$(MSBuildToolsPath)\Microsoft.CSharp.targets" />
            </Project>
            """);
        Write("Old/Listed.cs", "");
        Write("Old/NotListed.cs", "");
        Write("Old/View.xaml", "<UserControl />");

        var outline = SolutionOutline.Read(new LoadWorkspaceRequest(project), out _)!;

        var old = Assert.Single(outline.Projects);
        Assert.False(old.IsSdkStyle);
        Assert.Equal("Old.Core", old.AssemblyName);
        Assert.Equal(["Listed.cs", "View.xaml"], old.Files.Select(file => file.Name));
    }

    [Fact]
    public void AFileThatIsNoSolutionHasNoOutline()
    {
        Assert.Null(SolutionOutline.Read(new LoadWorkspaceRequest(Write("Broken.slnx", "<Solution><Project")), out _));
        Assert.Null(SolutionOutline.Read(new LoadWorkspaceRequest(Path.Combine(_root, "Gone.sln")), out _));
    }

    private string Write(string name, string text)
    {
        var path = Path.GetFullPath(Path.Combine(_root, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
