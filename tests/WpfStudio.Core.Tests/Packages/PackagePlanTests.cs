using WpfStudio.Core.Packages;

namespace WpfStudio.Core.Tests.Packages;

public sealed class PackagePlanTests
{
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "package-plan");
    private string? Read(string path) => _files.GetValueOrDefault(Path.GetFullPath(path));

    private string File(string relative, string text)
    {
        var path = Path.GetFullPath(Path.Combine(_root, relative));
        _files[path] = text;
        return path;
    }

    // This file's line endings are CRLF in a Windows checkout. The fixture uses LF there too, as the expected text does.
    private static readonly string CentralProps = """
        <Project>
          <PropertyGroup>
            <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
          </PropertyGroup>
          <ItemGroup>
            <PackageVersion Include="Newtonsoft.Json" Version="12.0.1" />
          </ItemGroup>
        </Project>
        """.ReplaceLineEndings("\n");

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
    public void ADirectoryBuildPropsCountsOnlyWhenTheNearerOneImportsIt()
    {
        var outer = File("Directory.Build.props", "<Project><ItemGroup><PackageReference Update=\"StyleCop.Analyzers\" Version=\"1.1.118\" /></ItemGroup></Project>");
        File("A/Directory.Build.props", "<Project />");
        var shadowed = File("A/A.csproj", "<Project><ItemGroup><PackageReference Include=\"StyleCop.Analyzers\" /></ItemGroup></Project>");
        var refused = new PackageEditPlanner(Read).SetVersions([new(shadowed, "StyleCop.Analyzers", "1.2.0")]);
        Assert.True(refused.IsEmpty);
        Assert.Contains("no version was found", Assert.Single(refused.Skipped));
        File("B/Directory.Build.props", "<Project><Import Project=\"$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))\" /></Project>");
        var imported = File("B/B.csproj", "<Project><ItemGroup><PackageReference Include=\"StyleCop.Analyzers\" /></ItemGroup></Project>");
        Assert.Equal(outer, Assert.Single(new PackageEditPlanner(Read).SetVersions([new(imported, "StyleCop.Analyzers", "1.2.0")]).Files).Path);
    }

    [Fact]
    public void EachFileIsReadOnceSoBeforeIsTheTextTheEditWasMadeFrom()
    {
        var project = File("A/A.csproj", "<Project><ItemGroup><PackageReference Include=\"A\" Version=\"1.0.0\" /></ItemGroup></Project>");
        var reads = 0;
        // A change on disk after the first read must not become the Before of the edit, or the write would not notice it.
        var plan = new PackageEditPlanner(path =>
        {
            var text = Read(path);
            if (text is not null && path == project && reads++ > 0) return text + "<!-- changed -->";
            return text;
        })
            .SetVersions([new(project, "A", "2.0.0")]);
        var file = Assert.Single(plan.Files);
        Assert.Equal(_files[project], file.Before);
        Assert.Equal(1, reads);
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
        var computed = File("C/C.csproj", "<Project><ItemGroup><PackageReference Include=\"Polly\" Version=\"$(PollyVersion)\" /></ItemGroup></Project>");
        var refused = new PackageEditPlanner(Read).ConvertToCentral([computed], Path.Combine(_root, "Directory.Packages.props"));
        Assert.True(refused.IsEmpty);
        Assert.Contains("$(PollyVersion)", refused.Skipped[0]);
        var optedOut = File("D/D.csproj", "<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup><PackageReference Include=\"Polly\" Version=\"8.4.0\" /></ItemGroup></Project>");
        var off = new PackageEditPlanner(Read).ConvertToCentral([a, optedOut], Path.Combine(_root, "Directory.Packages.props"));
        Assert.True(off.IsEmpty);
        Assert.Contains("D.csproj turns central package management off itself", Assert.Single(off.Skipped));
        var nearer = File("E/Directory.Packages.props", "<Project />");
        var shadowed = new PackageEditPlanner(Read).ConvertToCentral([File("E/E.csproj", "<Project><ItemGroup><PackageReference Include=\"Polly\" Version=\"8.4.0\" /></ItemGroup></Project>")], Path.Combine(_root, "Directory.Packages.props"));
        Assert.True(shadowed.IsEmpty);
        Assert.Contains(nearer, Assert.Single(shadowed.Skipped));
        var outside = File("shared/Lib/Lib.csproj", "<Project><ItemGroup><PackageReference Include=\"Polly\" Version=\"8.4.0\" /></ItemGroup></Project>");
        var away = new PackageEditPlanner(Read).ConvertToCentral([File("sln/App/App.csproj", "<Project />"), outside], Path.Combine(_root, "sln", "Directory.Packages.props"));
        Assert.True(away.IsEmpty);
        Assert.Contains("Lib.csproj is outside", Assert.Single(away.Skipped));
        var lowercase = File("F/F.csproj", "<Project><ItemGroup><PackageReference Include=\"Polly\" version=\"8.4.0\" /><PackageReference Update=\"Polly\" Version=\"8.4.0\" /></ItemGroup></Project>");
        var leftovers = new PackageEditPlanner(Read).ConvertToCentral([lowercase], Path.Combine(_root, "Directory.Packages.props"));
        Assert.True(leftovers.IsEmpty);
        Assert.Contains(leftovers.Skipped, reason => reason.Contains("Polly in F.csproj sets its version in an Update item", StringComparison.Ordinal));
        var fromBuild = File("G/G.csproj", "<Project><ItemGroup><PackageReference Include=\"Polly\" Version=\"8.4.0\" /></ItemGroup></Project>");
        var build = File("G/Directory.Build.props", "<Project><ItemGroup><PackageReference Include=\"StyleCop.Analyzers\" Version=\"1.1.118\" /></ItemGroup></Project>");
        var refusedBuild = new PackageEditPlanner(Read).ConvertToCentral([fromBuild], Path.Combine(_root, "Directory.Packages.props"));
        Assert.True(refusedBuild.IsEmpty);
        Assert.Contains($"{build} sets the version of StyleCop.Analyzers", Assert.Single(refusedBuild.Skipped));
        var moved = new PackageEditPlanner(Read).ConvertToCentral([File("H/H.csproj", "<Project><ItemGroup><PackageReference Include=\"Polly\" version=\"8.4.0\" /></ItemGroup></Project>")], Path.Combine(_root, "Directory.Packages.props"));
        Assert.Empty(moved.Skipped);
        Assert.Equal("<Project><ItemGroup><PackageReference Include=\"Polly\" /></ItemGroup></Project>", moved.Files.Single(f => f.Path.EndsWith("H.csproj", StringComparison.Ordinal)).After);
        File("Directory.Packages.props", CentralProps);
        Assert.Contains("already exists", Assert.Single(new PackageEditPlanner(Read).ConvertToCentral([a], Path.Combine(_root, "Directory.Packages.props")).Skipped));
    }
}

public sealed class PackageEditFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("package-files ").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public async Task WritingKeepsTheByteOrderMarkAndLineEndingsAndUndoRestoresTheBytes()
    {
        var project = Path.Combine(_root, "With Space.csproj");
        var original = "<Project>\r\n  <ItemGroup>\r\n    <PackageReference Include=\"A\" Version=\"1.0.0\" />\r\n  </ItemGroup>\r\n</Project>\r\n";
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(original)];
        await File.WriteAllBytesAsync(project, bytes);
        var props = Path.Combine(_root, "Directory.Packages.props");
        var plan = new PackageEditPlan([
            new(project, PackageEditFiles.ReadText(project)!, original.Replace("1.0.0", "2.0.0", StringComparison.Ordinal), "A → 2.0.0"),
            new(props, "", "<Project />\n", "new")], []);
        var written = await PackageEditFiles.WriteAsync(plan, default);
        Assert.Equal([0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(original.Replace("1.0.0", "2.0.0", StringComparison.Ordinal))], await File.ReadAllBytesAsync(project));
        Assert.True(written[1].Created);
        Assert.Empty(await PackageEditFiles.UndoAsync(written));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(project));
        Assert.False(File.Exists(props));
    }

    [Fact]
    public async Task AFileChangedSinceThePlanStopsTheWholeWrite()
    {
        var first = Path.Combine(_root, "A.csproj");
        var second = Path.Combine(_root, "B.csproj");
        await File.WriteAllTextAsync(first, "<Project />");
        await File.WriteAllTextAsync(second, "<Project />");
        var plan = new PackageEditPlan([new(first, "<Project />", "<Project></Project>", ""), new(second, "<Project/>", "<Project></Project>", "")], []);
        var error = await Assert.ThrowsAsync<IOException>(() => PackageEditFiles.WriteAsync(plan, default));
        Assert.Contains("B.csproj", error.Message);
        Assert.Equal("<Project />", await File.ReadAllTextAsync(first));
    }

    [Fact]
    public async Task AWriteThatFailsPartWayPutsBackTheFilesAlreadyWrittenAndNamesTheOneThatFailed()
    {
        var first = Path.Combine(_root, "A.csproj");
        await File.WriteAllTextAsync(first, "<Project />");
        // A file where the new props file's folder should be: creating it fails after A.csproj is written.
        var blocker = Path.Combine(_root, "blocked");
        await File.WriteAllTextAsync(blocker, "");
        var props = Path.Combine(blocker, "Directory.Packages.props");
        var plan = new PackageEditPlan([new(first, "<Project />", "<Project></Project>", ""), new(props, "", "<Project />", "new")], []);
        var error = await Assert.ThrowsAsync<IOException>(() => PackageEditFiles.WriteAsync(plan, default));
        Assert.Contains(props, error.Message);
        Assert.Contains("The 1 file already written was put back.", error.Message);
        Assert.Equal("<Project />", await File.ReadAllTextAsync(first));
    }

    [Fact]
    public async Task AReadOnlyFileStopsTheWholeWrite()
    {
        var first = Path.Combine(_root, "A.csproj");
        var second = Path.Combine(_root, "B.csproj");
        await File.WriteAllTextAsync(first, "<Project />");
        await File.WriteAllTextAsync(second, "<Project />");
        File.SetAttributes(second, FileAttributes.ReadOnly);
        try
        {
            var plan = new PackageEditPlan([new(first, "<Project />", "<Project></Project>", ""), new(second, "<Project />", "<Project></Project>", "")], []);
            var error = await Assert.ThrowsAsync<IOException>(() => PackageEditFiles.WriteAsync(plan, default));
            Assert.Contains("B.csproj is read-only", error.Message);
            Assert.Equal("<Project />", await File.ReadAllTextAsync(first));
        }
        finally
        {
            File.SetAttributes(second, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task UndoLeavesAFileThatWasEditedAgainAlone()
    {
        var path = Path.Combine(_root, "A.csproj");
        await File.WriteAllTextAsync(path, "edited by hand");
        var kept = await PackageEditFiles.UndoAsync([new(path, "before", "after", false)]);
        Assert.Equal([path], kept);
        Assert.Equal("edited by hand", await File.ReadAllTextAsync(path));
    }
}
