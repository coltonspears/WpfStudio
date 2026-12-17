using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Tests;

/// <summary>Remove reference… in Tools > Project dependencies: the project file edit the change review shows.</summary>
public sealed class ProjectDependenciesRemovalTests
{
    private static readonly string ProjectPath = Path.Combine(Path.GetTempPath(), "Shop", "App", "App.csproj");

    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net8.0</TargetFramework>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
            <PackageReference Include="Serilog" Version="4.0.0" />
          </ItemGroup>
          <ItemGroup>
            <PackageReference Include="Contoso.Analyzers" Version="1.0.0">
              <PrivateAssets>all</PrivateAssets>
            </PackageReference>
          </ItemGroup>
          <ItemGroup>
            <ProjectReference Include="..\Library\Library.csproj" />
          </ItemGroup>
        </Project>
        """;

    [Fact]
    public void APackageReferenceIsRemovedWithItsLineAndAGroupLeftEmpty()
    {
        var text = Project.ReplaceLineEndings("\n");
        var change = new ProjectFileEditor(ProjectPath, text).RemoveDependencyPackageReference("newtonsoft.json")!;
        Assert.Equal(text.Replace("    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />\n", "", StringComparison.Ordinal), change.After);
        Assert.Equal("Remove the newtonsoft.json package reference", change.Summary);
        Assert.Equal(ProjectPath, change.Path);

        var analyzers = new ProjectFileEditor(ProjectPath, text).RemoveDependencyPackageReference("Contoso.Analyzers")!;
        Assert.DoesNotContain("Contoso.Analyzers", analyzers.After, StringComparison.Ordinal);
        Assert.Equal(2, analyzers.After.Split("<ItemGroup>").Length - 1);
        Assert.Contains("  </ItemGroup>\n  <ItemGroup>\n    <ProjectReference", analyzers.After, StringComparison.Ordinal);
    }

    [Fact]
    public void WindowsLineEndingsAreKept()
    {
        var text = Project.ReplaceLineEndings("\r\n");
        var change = new ProjectFileEditor(ProjectPath, text).RemoveDependencyPackageReference("Serilog")!;
        Assert.Equal(text.Replace("    <PackageReference Include=\"Serilog\" Version=\"4.0.0\" />\r\n", "", StringComparison.Ordinal), change.After);
    }

    [Fact]
    public void AReferenceTheFileDoesNotMakeGivesNoChange() =>
        Assert.Null(new ProjectFileEditor(ProjectPath, Project).RemoveDependencyPackageReference("Microsoft.Extensions.Logging"));

    [Fact]
    public void AProjectReferenceIsRemovedByItsPath()
    {
        var text = Project.ReplaceLineEndings("\n");
        var library = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ProjectPath)!, "..", "Library", "Library.csproj"));
        var change = new ProjectFileEditor(ProjectPath, text).RemoveItems([library])!;
        Assert.DoesNotContain("ProjectReference", change.After, StringComparison.Ordinal);
        Assert.Contains("Newtonsoft.Json", change.After, StringComparison.Ordinal);
    }
}
