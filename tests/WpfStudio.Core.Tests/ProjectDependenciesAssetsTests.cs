using System.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects.Dependencies;

namespace WpfStudio.Core.Tests;

/// <summary>Reading restore files into dependency graphs: both format versions, several frameworks, Windows-shaped paths, and files that are missing or broken.</summary>
public sealed class ProjectDependenciesAssetsTests
{
    // Format 4, as the .NET 10 SDK writes it on Linux: graphs named by alias, a runtime-specific graph, an SDK-added reference.
    internal const string Version4 = """
        {
          "version": 4,
          "targets": {
            "net8.0": {
              "Newtonsoft.Json/13.0.3": { "type": "package", "compile": { "lib/net6.0/Newtonsoft.Json.dll": { "related": ".xml" } }, "runtime": { "lib/net6.0/Newtonsoft.Json.dll": {} } },
              "Contoso.Analyzers/1.0.0": { "type": "package" },
              "Contoso.Meta/2.0.0": { "type": "package", "dependencies": { "Contoso.Core": "2.0.0", "Contoso.Shared": "1.0.0" }, "compile": { "lib/net8.0/_._": {} } },
              "Contoso.Core/2.0.0": { "type": "package", "compile": { "lib/net8.0/Contoso.Core.dll": {} }, "runtime": { "lib/net8.0/Contoso.Core.dll": {} } },
              "Contoso.Shared/1.0.0": { "type": "package", "compile": { "lib/net8.0/Contoso.Shared.dll": {} } },
              "Contoso.Build/1.0.0": { "type": "package", "build": { "buildTransitive/Contoso.Build.targets": {} } },
              "Microsoft.NET.ILLink.Tasks/8.0.11": { "type": "package", "build": { "build/Microsoft.NET.ILLink.Tasks.props": {} } },
              "Library/1.0.0": { "type": "project", "framework": ".NETCoreApp,Version=v8.0", "dependencies": { "Contoso.Shared": "1.0.0" }, "compile": { "bin/placeholder/Library.dll": {} }, "runtime": { "bin/placeholder/Library.dll": {} } }
            },
            "net8.0/linux-x64": {
              "Newtonsoft.Json/13.0.3": { "type": "package" }
            }
          },
          "libraries": {
            "Newtonsoft.Json/13.0.3": { "sha512": "x", "type": "package", "path": "newtonsoft.json/13.0.3", "files": [ "lib/net6.0/Newtonsoft.Json.dll", "newtonsoft.json.nuspec" ] },
            "Contoso.Analyzers/1.0.0": { "type": "package", "path": "contoso.analyzers/1.0.0", "files": [ "analyzers/dotnet/cs/Contoso.Analyzers.dll", "contoso.analyzers.nuspec" ] },
            "Contoso.Meta/2.0.0": { "type": "package", "path": "contoso.meta/2.0.0", "files": [] },
            "Contoso.Core/2.0.0": { "type": "package", "path": "contoso.core/2.0.0", "files": [ "lib/net8.0/Contoso.Core.dll" ] },
            "Contoso.Shared/1.0.0": { "type": "package", "path": "contoso.shared/1.0.0", "files": [ "lib/net8.0/Contoso.Shared.dll" ] },
            "Contoso.Build/1.0.0": { "type": "package", "path": "contoso.build/1.0.0", "files": [ "buildTransitive/Contoso.Build.targets" ] },
            "Microsoft.NET.ILLink.Tasks/8.0.11": { "type": "package", "path": "microsoft.net.illink.tasks/8.0.11", "files": [] },
            "Library/1.0.0": { "type": "project", "path": "../Library/Library.csproj", "msbuildProject": "../Library/Library.csproj" }
          },
          "projectFileDependencyGroups": {
            "net8.0": [ "Contoso.Analyzers >= 1.0.0", "Contoso.Build >= 1.0.0", "Contoso.Meta >= 2.0.0", "Library >= 1.0.0", "Microsoft.NET.ILLink.Tasks >= 8.0.11", "Newtonsoft.Json >= 13.0.3" ]
          },
          "packageFolders": { "/home/dev/.nuget/packages/": {} },
          "project": {
            "version": "1.0.0",
            "restore": {
              "projectName": "App", "projectPath": "/src/App/App.csproj",
              "frameworks": { "net8.0": { "targetAlias": "net8.0", "projectReferences": { "/src/Library/Library.csproj": { "projectPath": "/src/Library/Library.csproj" } } } }
            },
            "frameworks": {
              "net8.0": {
                "framework": "net8.0", "targetAlias": "net8.0",
                "dependencies": {
                  "Contoso.Analyzers": { "suppressParent": "All", "target": "Package", "version": "[1.0.0, )" },
                  "Contoso.Build": { "target": "Package", "version": "[1.0.0, )" },
                  "Contoso.Meta": { "target": "Package", "version": "[2.0.0, )" },
                  "Microsoft.NET.ILLink.Tasks": { "suppressParent": "All", "target": "Package", "version": "[8.0.11, )", "autoReferenced": true },
                  "Newtonsoft.Json": { "target": "Package", "version": "[13.0.3, )" }
                }
              }
            }
          }
        }
        """;

    // Format 3, as Visual Studio wrote it on Windows: graphs named by framework, backslashes and a drive letter, two frameworks.
    internal const string Version3Windows = """
        {
          "version": 3,
          "targets": {
            "net8.0-windows7.0": {
              "Newtonsoft.Json/13.0.3": { "type": "package", "compile": { "lib/net6.0/Newtonsoft.Json.dll": {} } },
              "Library/1.0.0": { "type": "project", "compile": { "bin/placeholder/Library.dll": {} } }
            },
            ".NETFramework,Version=v4.7.2": {
              "Newtonsoft.Json/13.0.3": { "type": "package", "compile": { "lib/net45/Newtonsoft.Json.dll": {} } },
              "System.ValueTuple/4.5.0": { "type": "package", "compile": { "ref/net47/System.ValueTuple.dll": {} }, "frameworkAssemblies": [ "mscorlib" ] },
              "Library/1.0.0": { "type": "project", "compile": { "bin/placeholder/Library.dll": {} } }
            }
          },
          "libraries": {
            "Newtonsoft.Json/13.0.3": { "type": "package", "path": "newtonsoft.json/13.0.3", "files": [ "lib/net45/Newtonsoft.Json.dll", "lib/net6.0/Newtonsoft.Json.dll" ] },
            "System.ValueTuple/4.5.0": { "type": "package", "path": "system.valuetuple/4.5.0", "files": [] },
            "Library/1.0.0": { "type": "project", "path": "../Library/Library.csproj", "msbuildProject": "../Library/Library.csproj" }
          },
          "projectFileDependencyGroups": {
            "net8.0-windows7.0": [ "Library >= 1.0.0", "Newtonsoft.Json >= 13.0.3" ],
            ".NETFramework,Version=v4.7.2": [ "Library >= 1.0.0", "Newtonsoft.Json >= 13.0.3", "System.ValueTuple >= 4.5.0" ]
          },
          "packageFolders": { "C:\\Users\\dev\\.nuget\\packages\\": {}, "C:\\Program Files (x86)\\Microsoft Visual Studio\\Shared\\NuGetPackages": {} },
          "project": {
            "restore": {
              "projectName": "App", "projectPath": "C:\\src\\App\\App.csproj",
              "frameworks": {
                "net8.0-windows": { "targetAlias": "net8.0-windows", "projectReferences": { "C:\\src\\Library\\Library.csproj": { "projectPath": "C:\\src\\Library\\Library.csproj" } } },
                "net472": { "targetAlias": "net472", "projectReferences": { "C:\\src\\Library\\Library.csproj": { "projectPath": "C:\\src\\Library\\Library.csproj" } } }
              }
            },
            "frameworks": {
              "net8.0-windows": { "targetAlias": "net8.0-windows", "dependencies": { "Newtonsoft.Json": { "target": "Package", "version": "[13.0.3, )" } } },
              "net472": { "targetAlias": "net472", "dependencies": { "Newtonsoft.Json": { "target": "Package", "version": "[13.0.3, )" }, "System.ValueTuple": { "target": "Package", "version": "[4.5.0, )" } } }
            }
          }
        }
        """;

    internal static DependencyAssets Parse(string json) => DependencyAssetsReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Version4ReadsGraphsDirectReferencesAndWhatEachPackageAdds()
    {
        var assets = Parse(Version4);
        Assert.Equal(4, assets.Version);
        Assert.Equal("/src/App/App.csproj", assets.ProjectPath);
        Assert.Equal(["/home/dev/.nuget/packages/"], assets.PackageFolders);
        var target = Assert.Single(assets.Targets);
        Assert.Equal(("net8.0", "net8.0"), (target.Key, target.Framework));
        Assert.Equal(["Contoso.Analyzers", "Contoso.Build", "Contoso.Meta", "Library", "Microsoft.NET.ILLink.Tasks", "Newtonsoft.Json"], target.Direct.Select(reference => reference.Name));
        Assert.True(target.Direct.Single(reference => reference.Name == "Microsoft.NET.ILLink.Tasks").IsImplicit);
        Assert.Equal(DependencyDirectReference.ProjectKind, target.Direct.Single(reference => reference.Name == "Library").Kind);
        Assert.Equal(DependencyDirectReference.PackageKind, target.Direct.Single(reference => reference.Name == "Newtonsoft.Json").Kind);

        Assert.Equal(["lib/net6.0/Newtonsoft.Json.dll"], target.Find("Newtonsoft.Json")!.CompileAssets);
        Assert.Equal("newtonsoft.json/13.0.3", target.Find("Newtonsoft.Json")!.Path);
        Assert.True(target.Find("Contoso.Analyzers")!.HasAnalyzers);
        Assert.False(target.Find("Newtonsoft.Json")!.HasAnalyzers);
        Assert.Empty(target.Find("Contoso.Meta")!.CompileAssets); // Only a _._ placeholder.
        Assert.Equal(["buildTransitive/Contoso.Build.targets"], target.Find("Contoso.Build")!.BuildAssets);
        Assert.Equal("/src/Library/Library.csproj", target.Find("Library")!.ProjectPath);
        Assert.Equal(["Contoso.Core", "Contoso.Shared"], target.ChildrenOf("Contoso.Meta").Select(library => library.Name));
        Assert.Equal(["Contoso.Core", "Contoso.Meta", "Contoso.Shared"], target.Closure("Contoso.Meta").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Version3OnWindowsMatchesFrameworksToAliasesAndKeepsWindowsPaths()
    {
        var assets = Parse(Version3Windows);
        Assert.Equal(3, assets.Version);
        Assert.Equal(["net8.0-windows", "net472"], assets.Targets.Select(target => target.Framework));
        Assert.Contains(@"C:\Users\dev\.nuget\packages\", assets.PackageFolders);
        var modern = assets.Targets[0];
        var framework = assets.Targets[1];
        Assert.Equal(["Library", "Newtonsoft.Json"], modern.Direct.Select(reference => reference.Name));
        Assert.Equal(["Library", "Newtonsoft.Json", "System.ValueTuple"], framework.Direct.Select(reference => reference.Name));
        Assert.True(DependencyNames.SamePath(@"C:\src\Library\Library.csproj", modern.Find("Library")!.ProjectPath));
        Assert.Equal(@"C:\src\Library\Library.csproj", modern.Find("Library")!.ProjectPath, StringComparer.OrdinalIgnoreCase);
        Assert.True(framework.Find("System.ValueTuple")!.HasFrameworkReferences);
        Assert.Equal(["lib/net45/Newtonsoft.Json.dll"], framework.Find("Newtonsoft.Json")!.CompileAssets);
    }

    [Fact]
    public void ALargeFileIsReadInPiecesIncludingAValueLargerThanTheBuffer()
    {
        // Tens of thousands of file entries and one name longer than the stream's first buffer.
        var files = string.Join(",", Enumerable.Range(0, 40_000).Select(index => $"\"content/folder{index}/file{index}.txt\""));
        var longName = new string('x', 200_000);
        var json = Version4.Replace("\"files\": [ \"lib/net6.0/Newtonsoft.Json.dll\", \"newtonsoft.json.nuspec\" ]",
            $"\"files\": [ {files}, \"{longName}\", \"analyzers/dotnet/cs/Late.dll\" ]", StringComparison.Ordinal);
        Assert.True(json.Length > 1_000_000);
        var target = Assert.Single(Parse(json).Targets);
        Assert.True(target.Find("Newtonsoft.Json")!.HasAnalyzers);
        Assert.Equal(6, target.Direct.Count);
    }

    [Fact]
    public void AByteOrderMarkIsSkipped()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Version4)).ToArray();
        Assert.Single(DependencyAssetsReader.Read(new MemoryStream(bytes)).Targets);
    }

    [Theory]
    [InlineData("{ \"version\": 3, \"targets\": { \"net8.0\": { ")]
    [InlineData("[]")]
    [InlineData("not json")]
    public void ABrokenFileIsReportedAsInvalidData(string json) =>
        Assert.Throws<InvalidDataException>(() => Parse(json));

    [Fact]
    public void ReadingStopsWhenCancelled()
    {
        var files = string.Join(",", Enumerable.Range(0, 50_000).Select(index => $"\"f{index}\""));
        var json = Version4.Replace("\"files\": []", $"\"files\": [ {files} ]", StringComparison.Ordinal);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => DependencyAssetsReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(json)), cancelled.Token));
    }

    [Fact]
    public void AProjectWithoutARestoreFileListsItsOwnReferencesAndSaysWhy()
    {
        var directory = Directory.CreateTempSubdirectory("WpfStudio-Dependencies-");
        try
        {
            var projectPath = Path.Combine(directory.FullName, "App.csproj");
            File.WriteAllText(projectPath, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            var project = new WorkspaceProject("1", "App", projectPath, "net8.0", null, false, [],
                Dependencies: [new("Package", "Newtonsoft.Json", "13.0.3"), new("Framework", "Microsoft.NETCore.App"), new("Project", "Library", null, Path.Combine(directory.FullName, "Library", "Library.csproj"))]);
            var report = ProjectDependencyAnalysis.Read(project);
            Assert.Null(report.Assets);
            Assert.Contains("has not been restored", report.Note, StringComparison.Ordinal);
            Assert.Equal(["Library", "Newtonsoft.Json"], report.References.Select(reference => reference.Name));
            Assert.All(report.References, reference => Assert.Equal(DependencyVerdict.CannotTell, reference.Verdict));

            // A restore file that is not one is reported, not thrown.
            Directory.CreateDirectory(Path.Combine(directory.FullName, "obj"));
            File.WriteAllText(Path.Combine(directory.FullName, "obj", "project.assets.json"), "{ \"targets\": ");
            Assert.Contains("could not be read", ProjectDependencyAnalysis.Read(project).Note, StringComparison.Ordinal);

            // A good one is read, and a project file written after it is called out.
            File.WriteAllText(Path.Combine(directory.FullName, "obj", "project.assets.json"), Version4);
            File.SetLastWriteTimeUtc(Path.Combine(directory.FullName, "obj", "project.assets.json"), DateTime.UtcNow.AddHours(-1));
            File.SetLastWriteTimeUtc(projectPath, DateTime.UtcNow);
            var restored = ProjectDependencyAnalysis.Read(project);
            Assert.NotNull(restored.Assets);
            Assert.Contains("changed after its last restore", restored.Note, StringComparison.Ordinal);
            Assert.Equal(["Library", "Contoso.Analyzers", "Contoso.Build", "Contoso.Meta", "Newtonsoft.Json"], restored.References.Select(reference => reference.Name));
            Assert.All(restored.References, reference => Assert.Equal(DependencyVerdict.NotChecked, reference.Verdict));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void WhyListsEveryPathShortestFirst()
    {
        var target = new DependencyTarget("net8.0", "net8.0",
            [Library("A", "X", "C"), Library("B", "D"), Library("C", "X"), Library("D", "C"), Library("X")],
            [Direct("A"), Direct("B")]);
        var why = target.Why("X");
        Assert.False(why.Truncated);
        Assert.Equal(["A X", "A C X", "B D C X"], why.Paths.Select(path => string.Join(" ", path.Select(library => library.Name))));

        var direct = target.Why("A");
        Assert.Equal(["A"], direct.Paths.Select(path => string.Join(" ", path.Select(library => library.Name))));

        var limited = target.Why("X", limit: 2);
        Assert.True(limited.Truncated);
        Assert.Equal(2, limited.Paths.Count);
        Assert.Empty(target.Why("Missing").Paths);
    }

    [Fact]
    public void WhyStaysBoundedOnADenseGraph()
    {
        // Ten layers of ten packages, each depending on every package of the next: ten billion paths.
        var libraries = new List<DependencyLibrary>();
        for (int layer = 0; layer < 10; layer++)
            for (int item = 0; item < 10; item++)
                libraries.Add(Library($"L{layer}.{item}", layer == 9 ? [] : Enumerable.Range(0, 10).Select(next => $"L{layer + 1}.{next}").ToArray()));
        var target = new DependencyTarget("net8.0", "net8.0", libraries, Enumerable.Range(0, 10).Select(item => Direct($"L0.{item}")).ToArray());
        var why = target.Why("L9.0");
        Assert.True(why.Truncated);
        Assert.Equal(50, why.Paths.Count);
        Assert.All(why.Paths, path => Assert.Equal(10, path.Count));
    }

    [Theory]
    [InlineData(".NETCoreApp,Version=v8.0", "net8.0")]
    [InlineData(".NETCoreApp,Version=v3.1", "netcoreapp3.1")]
    [InlineData(".NETFramework,Version=v4.7.2", "net472")]
    [InlineData(".NETStandard,Version=v2.0", "netstandard2.0")]
    [InlineData("net8.0-windows7.0", "net8.0-windows7.0")]
    public void FrameworkNamesAreShortened(string name, string expected) => Assert.Equal(expected, DependencyNames.ShortFramework(name));

    [Theory]
    [InlineData("net8.0-windows7.0", "net8.0-windows", true)]
    [InlineData(".NETFramework,Version=v4.8", "net48", true)]
    [InlineData("NET8.0", "net8.0", true)]
    [InlineData("net8.0", "net9.0", false)]
    [InlineData("net8.0-windows", "net8.0", false)]
    public void FrameworksMatchAcrossSpellings(string first, string second, bool same) => Assert.Equal(same, DependencyNames.SameFramework(first, second));

    [Theory]
    [InlineData(@"C:\src\App\App.csproj", "../Lib/Lib.csproj", @"C:\src\Lib\Lib.csproj")]
    [InlineData(@"C:\src\App\App.csproj", @"..\..\..\..\Lib\Lib.csproj", @"C:\Lib\Lib.csproj")]
    [InlineData(@"\\server\share\App\App.csproj", "../Lib/Lib.csproj", @"\\server\share\Lib\Lib.csproj")]
    [InlineData("/src/App/App.csproj", "./Lib/Lib.csproj", "/src/App/Lib/Lib.csproj")]
    [InlineData("/src/App/App.csproj", "../../../Lib.csproj", "/Lib.csproj")]
    [InlineData("/src/App/App.csproj", @"D:\Other\Other.csproj", "D:/Other/Other.csproj")]
    public void RelativeProjectPathsResolveInTheRestoreFilesOwnStyle(string baseFile, string relative, string expected) =>
        Assert.Equal(expected, DependencyNames.Resolve(baseFile, relative));

    internal static DependencyLibrary Library(string name, params string[] dependencies) =>
        new() { Name = name, Version = "1.0.0", Type = "package", Dependencies = dependencies, Path = name.ToLowerInvariant() + "/1.0.0" };

    internal static DependencyDirectReference Direct(string name) => new(name, DependencyDirectReference.PackageKind, ">= 1.0.0", false, null);
}
