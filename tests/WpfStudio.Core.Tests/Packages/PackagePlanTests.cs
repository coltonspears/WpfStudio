using WpfStudio.Core.Packages;

namespace WpfStudio.Core.Tests.Packages;

public sealed class PackagePlanTests
{
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "package-plan");
    private string? Read(string path) => _files.GetValueOrDefault(Path.GetFullPath(path));
    private string File(string relative, string text) { var path = Path.GetFullPath(Path.Combine(_root, relative)); _files[path] = text; return path; }

    private const string CentralProps = """
        <Project>
          <PropertyGroup>
            <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
          </PropertyGroup>
          <ItemGroup>
            <PackageVersion Include="Newtonsoft.Json" Version="12.0.1" />
          </ItemGroup>
        </Project>
        """;

    [Fact]
    public void ASharedCentralVersionIsChangedOnceForEveryProject()
    {
        var props = File("Directory.Packages.props", CentralProps);
        var app = File("App/App.csproj", "<Project><ItemGroup><PackageReference Include=\"Newtonsoft.Json\" /></ItemGroup></Project>");
        var lib = File("Lib/Lib.csproj", "<Project><ItemGroup><PackageReference Include=\"Newtonsoft.Json\" VersionOverride=\"13.0.1\" /></ItemGroup></Project>");
        var plan = new PackageEditPlanner(Read).SetVersions([new(app, "Newtonsoft.Json", "13.0.4"), new(lib, "Newtonsoft.Json", "13.0.4"), new(Path.Combine(_root, "Other", "Other.csproj"), "Newtonsoft.Json", "13.0.4")]);
        Assert.Equal([props, lib], plan.Files.Select(file => file.Path));
        Assert.Equal(CentralProps.Replace("12.0.1", "13.0.4", StringComparison.Ordinal), plan.Files[0].After);
        Assert.Equal(CentralProps, plan.Files[0].Before);
        Assert.Contains("VersionOverride=\"13.0.4\"", plan.Files[1].After);
        Assert.Equal("Newtonsoft.Json → 13.0.4", plan.Files[0].Summary);
        Assert.Contains("Other.csproj could not be read", Assert.Single(plan.Skipped));
    }

    [Fact]
    public void TwoChoicesForOneSharedCentralVersionKeepTheFirstAndSaySo()
    {
        File("Directory.Packages.props", CentralProps);
        var a = File("A/A.csproj", "<Project><ItemGroup><PackageReference Include=\"Newtonsoft.Json\" /></ItemGroup></Project>");
        var b = File("B/B.csproj", "<Project><ItemGroup><PackageReference Include=\"Newtonsoft.Json\" /></ItemGroup></Project>");
        var plan = new PackageEditPlanner(Read).SetVersions([new(a, "Newtonsoft.Json", "13.0.4"), new(b, "Newtonsoft.Json", "12.0.3")]);
        Assert.Contains("13.0.4", Assert.Single(plan.Files).After);
        Assert.Contains("set to 13.0.4", Assert.Single(plan.Skipped));
    }

    [Fact]
    public void SeveralPackagesInOneProjectAccumulateInOneFile()
    {
        var project = File("A/A.csproj", "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"A\" Version=\"1.0.0\" />\n    <PackageReference Include=\"B\" Version=\"$(BVersion)\" />\n    <PackageReference Include=\"C\" Version=\"1.0.0\" />\n  </ItemGroup>\n</Project>\n");
        var plan = new PackageEditPlanner(Read).SetVersions([new(project, "A", "2.0.0"), new(project, "B", "2.0.0"), new(project, "C", "3.0.0")]);
        var file = Assert.Single(plan.Files);
        Assert.Equal("<Project>\n  <ItemGroup>\n    <PackageReference Include=\"A\" Version=\"2.0.0\" />\n    <PackageReference Include=\"B\" Version=\"$(BVersion)\" />\n    <PackageReference Include=\"C\" Version=\"3.0.0\" />\n  </ItemGroup>\n</Project>\n", file.After);
        Assert.Equal("A → 2.0.0; C → 3.0.0", file.Summary);
        Assert.Contains("$(BVersion)", Assert.Single(plan.Skipped));
    }

    [Fact]
    public void AVersionDeclaredInDirectoryBuildPropsIsChangedThere()
    {
        var build = File("Directory.Build.props", "<Project><ItemGroup><PackageReference Update=\"StyleCop.Analyzers\" Version=\"1.1.118\" /></ItemGroup></Project>");
        var project = File("A/A.csproj", "<Project><ItemGroup><PackageReference Include=\"StyleCop.Analyzers\" /></ItemGroup></Project>");
        var plan = new PackageEditPlanner(Read).SetVersions([new(project, "StyleCop.Analyzers", "1.2.0-beta.556")]);
        Assert.Equal(build, Assert.Single(plan.Files).Path);
        Assert.Contains("Version=\"1.2.0-beta.556\"", plan.Files[0].After);
    }

    [Fact]
    public void ADirectReferenceOverridesATransitiveVersion()
    {
        var project = File("A/A.csproj", "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"WindowsAzure.Storage\" Version=\"9.3.3\" />\n  </ItemGroup>\n</Project>\n");
        var plan = new PackageEditPlanner(Read).AddDirectReferences([new(project, "Newtonsoft.Json", "13.0.4")]);
        Assert.Contains("    <PackageReference Include=\"WindowsAzure.Storage\" Version=\"9.3.3\" />\n    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.4\" />\n", Assert.Single(plan.Files).After);
    }

    [Fact]
    public void UnderCentralManagementADirectReferenceGetsItsVersionInThePropsFile()
    {
        var props = File("Directory.Packages.props", CentralProps);
        var project = File("A/A.csproj", "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"WindowsAzure.Storage\" />\n  </ItemGroup>\n</Project>\n");
        var plan = new PackageEditPlanner(Read).AddDirectReferences([new(project, "System.Text.Json", "8.0.5"), new(project, "Newtonsoft.Json", "13.0.4")]);
        Assert.Equal([project, props], plan.Files.Select(file => file.Path).Order(StringComparer.Ordinal));
        var propsAfter = plan.Files.Single(file => file.Path == props).After;
        Assert.Contains("<PackageVersion Include=\"Newtonsoft.Json\" Version=\"13.0.4\" />\n    <PackageVersion Include=\"System.Text.Json\" Version=\"8.0.5\" />", propsAfter);
        var projectAfter = plan.Files.Single(file => file.Path == project).After;
        Assert.Contains("<PackageReference Include=\"System.Text.Json\" />", projectAfter);
        Assert.Contains("<PackageReference Include=\"Newtonsoft.Json\" />", projectAfter);
    }

    [Fact]
    public void ConvertingMovesEveryVersionIntoANewPropsFile()
    {
        var a = File("A/A.csproj", "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.4\" />\n    <PackageReference Include=\"Polly\" Version=\"8.4.0\" PrivateAssets=\"all\" />\n  </ItemGroup>\n</Project>\n");
        var b = File("B/B.csproj", "<Project>\n  <ItemGroup>\n    <PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.4\" />\n  </ItemGroup>\n</Project>\n");
        var props = Path.Combine(_root, "Directory.Packages.props");
        var plan = new PackageEditPlanner(Read).ConvertToCentral([a, b], props);
        Assert.Empty(plan.Skipped);
        Assert.Equal("<Project>\n  <ItemGroup>\n    <PackageReference Include=\"Newtonsoft.Json\" />\n    <PackageReference Include=\"Polly\" PrivateAssets=\"all\" />\n  </ItemGroup>\n</Project>\n", plan.Files.Single(f => f.Path == a).After);
        var created = plan.Files.Single(f => f.Path == props);
        Assert.Equal("", created.Before);
        Assert.Equal("<Project>\n  <PropertyGroup>\n    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageVersion Include=\"Newtonsoft.Json\" Version=\"13.0.4\" />\n    <PackageVersion Include=\"Polly\" Version=\"8.4.0\" />\n  </ItemGroup>\n</Project>\n", created.After);
    }

    [Fact]
    public void ConvertingRefusesConflictingVersionsAndPointsAtConsolidate()
    {
        var a = File("A/A.csproj", "<Project><ItemGroup><PackageReference Include=\"Newtonsoft.Json\" Version=\"12.0.1\" /></ItemGroup></Project>");
        var b = File("B/B.csproj", "<Project><ItemGroup><PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.1\" /></ItemGroup></Project>");
        var plan = new PackageEditPlanner(Read).ConvertToCentral([a, b], Path.Combine(_root, "Directory.Packages.props"));
        Assert.True(plan.IsEmpty);
        Assert.Equal("Newtonsoft.Json is at 12.0.1 and 13.0.1. Consolidate it first on the Consolidate tab.", Assert.Single(plan.Skipped));
        File("Directory.Packages.props", CentralProps);
        Assert.Contains("already exists", Assert.Single(new PackageEditPlanner(Read).ConvertToCentral([a], Path.Combine(_root, "Directory.Packages.props")).Skipped));
    }
}
