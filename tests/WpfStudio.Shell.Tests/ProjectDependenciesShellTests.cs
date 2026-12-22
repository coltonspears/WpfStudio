using System.Text.Json;
using WpfStudio.App.Features.Dependencies;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects.Dependencies;

namespace WpfStudio.Shell.Tests;

/// <summary>Tools > Project dependencies: the command, the tree with its verdicts, the filter, "why is this here" and removal.</summary>
public sealed class ProjectDependenciesShellTests
{
    private const string ProjectText = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Used.Pkg" Version="1.0.0" />
            <PackageReference Include="Unused.Pkg" Version="1.0.0" />
            <PackageReference Include="Mid.Pkg" Version="1.0.0" />
            <PackageReference Include="Tool.Analyzers" Version="1.0.0" PrivateAssets="all" />
          </ItemGroup>
        </Project>
        """;

    [Fact]
    public async Task ThePaletteOffersItAndItNeedsASolution()
    {
        await using var test = new ShellTestContext();
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">project dependencies";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Project dependencies" && entry.Category == "Tools");

        test.Shell.OpenProjectDependenciesCommand.Execute(null);
        Assert.False(test.Shell.ProjectDependencies.IsOpen);
        Assert.Equal("Open a solution to see its project dependencies", test.Shell.Status);
    }

    [Fact]
    public async Task OpeningShowsTheVerdictsFiltersExplainsAndRemovesThroughTheReview()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-DependenciesShell-" + Guid.NewGuid().ToString("N"));
        try
        {
            var host = new FakeHost(root);
            var dependencies = new ProjectDependenciesViewModel(host);
            dependencies.OpenCommand.Execute(null);
            Assert.True(dependencies.IsOpen);
            await dependencies.Checking;

            Assert.Equal(["All projects", "App"], dependencies.Projects.Select(choice => choice.Name));
            Assert.Equal(1, host.Asked);
            var project = Assert.Single(dependencies.Roots);
            Assert.Equal("App", project.Name);
            Assert.True(project.IsExpanded);
            var rows = project.Children.ToDictionary(row => row.Name, StringComparer.Ordinal);
            Assert.Equal(DependencyVerdict.Used, rows["Used.Pkg"].Verdict);
            Assert.Null(rows["Used.Pkg"].Badge);
            Assert.Equal(DependencyVerdict.AppearsUnused, rows["Unused.Pkg"].Verdict);
            Assert.Equal("appears unused", rows["Unused.Pkg"].Badge);
            Assert.Equal(DependencyVerdict.Used, rows["Mid.Pkg"].Verdict);
            Assert.Equal(DependencyVerdict.CannotTell, rows["Tool.Analyzers"].Verdict);
            Assert.Equal("cannot tell", rows["Tool.Analyzers"].Badge);
            Assert.Contains("1 appears unused", dependencies.Summary, StringComparison.Ordinal);
            Assert.Equal("", dependencies.Status);

            // The filter keeps the reference that brings the match in, opened on it.
            dependencies.Filter = "leaf";
            var filtered = Assert.Single(Assert.Single(dependencies.Roots).Children);
            Assert.Equal("Mid.Pkg", filtered.Name);
            Assert.True(filtered.IsExpanded);
            var leaf = Assert.Single(filtered.Children);
            Assert.Equal("Leaf.Pkg", leaf.Name);
            Assert.Equal(DependencyNodeKind.Transitive, leaf.Kind);

            leaf.IsSelected = true;
            Assert.Same(leaf, dependencies.SelectedNode);
            Assert.Equal("WHY IT IS HERE", dependencies.WhyTitle);
            Assert.Equal(["Mid.Pkg 1.0.0 → Leaf.Pkg 1.0.0"], dependencies.WhyPaths);
            Assert.False(dependencies.RemoveCommand.CanExecute(null));

            // Removing goes through the review with the project file editor's change; declined, nothing changes.
            dependencies.Filter = "";
            var unused = Assert.Single(dependencies.Roots).Children.Single(row => row.Name == "Unused.Pkg");
            unused.IsSelected = true;
            Assert.True(dependencies.RemoveCommand.CanExecute(null));
            await dependencies.RemoveCommand.ExecuteAsync(null);
            var change = Assert.Single(host.Reviewed);
            Assert.Equal(host.ProjectPath, change.Path);
            Assert.DoesNotContain("Unused.Pkg", change.After, StringComparison.Ordinal);
            Assert.Contains("Used.Pkg", change.After, StringComparison.Ordinal);
            Assert.Equal("Nothing was removed.", dependencies.Status);
            Assert.Equal(0, host.Restored);

            dependencies.CloseCommand.Execute(null);
            Assert.False(dependencies.IsOpen);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AFailedCheckLeavesEveryReferenceWithoutAnUnusedVerdict()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-DependenciesShell-" + Guid.NewGuid().ToString("N"));
        try
        {
            var host = new FakeHost(root) { Failure = new InvalidOperationException("The language service stopped.") };
            var dependencies = new ProjectDependenciesViewModel(host);
            dependencies.OpenCommand.Execute(null);
            await dependencies.Checking;

            var rows = Assert.Single(dependencies.Roots).Children;
            Assert.Equal(4, rows.Count);
            Assert.All(rows, row => Assert.Equal(DependencyVerdict.CannotTell, row.Verdict));
            Assert.All(rows, row => Assert.Equal("The language service could not check it: The language service stopped.", row.Reason));
            Assert.DoesNotContain("appears unused", dependencies.Summary, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task WhatOnlyOneFrameworkBringsInIsShownFilteredAndExplained()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-DependenciesShell-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Mid.Pkg brings in Leaf.Pkg for both frameworks, and Extra.Pkg only for net8.0, the second graph in the file.
            var host = new FakeHost(root, TwoFrameworkAssets, "net10.0", "net8.0");
            var dependencies = new ProjectDependenciesViewModel(host);
            dependencies.OpenCommand.Execute(null);
            await dependencies.Checking;

            var mid = Assert.Single(Assert.Single(dependencies.Roots).Children);
            Assert.Equal("Mid.Pkg", mid.Name);
            var children = mid.Children.ToDictionary(row => row.Name, StringComparer.Ordinal);
            Assert.Equal(["Extra.Pkg", "Leaf.Pkg"], children.Keys.Order(StringComparer.Ordinal));
            Assert.Equal("1.0.0", children["Leaf.Pkg"].Detail);
            Assert.Equal("1.0.0 · net8.0 only", children["Extra.Pkg"].Detail);

            dependencies.Filter = "extra";
            var filtered = Assert.Single(Assert.Single(dependencies.Roots).Children);
            Assert.Equal("Mid.Pkg", filtered.Name);
            var extra = Assert.Single(filtered.Children);
            Assert.Equal("Extra.Pkg", extra.Name);
            extra.IsSelected = true;
            Assert.Equal(["net8.0: Mid.Pkg 1.0.0 → Extra.Pkg 1.0.0"], dependencies.WhyPaths);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static string TwoFrameworkAssets(string projectPath) => $$"""
        {
          "version": 4,
          "targets": {
            "net10.0": {
              "Mid.Pkg/1.0.0": { "type": "package", "dependencies": { "Leaf.Pkg": "1.0.0" }, "compile": { "lib/net10.0/Mid.Pkg.dll": {} } },
              "Leaf.Pkg/1.0.0": { "type": "package", "compile": { "lib/net10.0/Leaf.Pkg.dll": {} } }
            },
            "net8.0": {
              "Mid.Pkg/1.0.0": { "type": "package", "dependencies": { "Leaf.Pkg": "1.0.0", "Extra.Pkg": "1.0.0" }, "compile": { "lib/net8.0/Mid.Pkg.dll": {} } },
              "Leaf.Pkg/1.0.0": { "type": "package", "compile": { "lib/net8.0/Leaf.Pkg.dll": {} } },
              "Extra.Pkg/1.0.0": { "type": "package", "compile": { "lib/net8.0/Extra.Pkg.dll": {} } }
            }
          },
          "libraries": {
            "Mid.Pkg/1.0.0": { "type": "package", "path": "mid.pkg/1.0.0", "files": [ "lib/net10.0/Mid.Pkg.dll", "lib/net8.0/Mid.Pkg.dll" ] },
            "Leaf.Pkg/1.0.0": { "type": "package", "path": "leaf.pkg/1.0.0", "files": [ "lib/net10.0/Leaf.Pkg.dll", "lib/net8.0/Leaf.Pkg.dll" ] },
            "Extra.Pkg/1.0.0": { "type": "package", "path": "extra.pkg/1.0.0", "files": [ "lib/net8.0/Extra.Pkg.dll" ] }
          },
          "projectFileDependencyGroups": {
            "net10.0": [ "Mid.Pkg >= 1.0.0" ],
            "net8.0": [ "Mid.Pkg >= 1.0.0" ]
          },
          "packageFolders": { "/packages/": {} },
          "project": {
            "version": "1.0.0",
            "restore": { "projectName": "App", "projectPath": {{JsonSerializer.Serialize(projectPath)}}, "frameworks": { "net10.0": { "targetAlias": "net10.0" }, "net8.0": { "targetAlias": "net8.0" } } },
            "frameworks": {
              "net10.0": { "framework": "net10.0", "targetAlias": "net10.0", "dependencies": { "Mid.Pkg": { "target": "Package", "version": "[1.0.0, )" } } },
              "net8.0": { "framework": "net8.0", "targetAlias": "net8.0", "dependencies": { "Mid.Pkg": { "target": "Package", "version": "[1.0.0, )" } } }
            }
          }
        }
        """;

    private sealed class FakeHost : IProjectDependenciesHost
    {
        public FakeHost(string root, Func<string, string>? assetsText = null, params string[] frameworks)
        {
            var directory = Path.Combine(root, "App");
            Directory.CreateDirectory(Path.Combine(directory, "obj"));
            ProjectPath = Path.Combine(directory, "App.csproj");
            File.WriteAllText(ProjectPath, ProjectText);
            var assets = Path.Combine(directory, "obj", "project.assets.json");
            File.WriteAllText(assets, (assetsText ?? Assets)(ProjectPath));
            Frameworks = frameworks.Length > 0 ? frameworks : ["net10.0"];
            // The restore file is newer than the project file, as after a restore, whatever the clock's resolution.
            var now = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(ProjectPath, now.AddMinutes(-5));
            File.SetLastWriteTimeUtc(assets, now);
            Workspace = new WorkspaceSnapshot(Path.Combine(root, "App.sln"), "test",
                [new WorkspaceProject("app", "App", ProjectPath, "net10.0", null, false, [], ProjectAssetsPath: assets)], []);
        }

        public string ProjectPath { get; }
        public IReadOnlyList<string> Frameworks { get; }
        public Exception? Failure { get; init; }
        public int Asked { get; private set; }
        public int Restored { get; private set; }
        public List<FileChange> Reviewed { get; } = [];

        public WorkspaceSnapshot? Workspace { get; }
        public CancellationToken Lifetime => CancellationToken.None;
        public void ShowStatus(string status) { }
        public IReadOnlyList<XamlDocumentOverlay> OpenXamlOverlays() => [];

        public Task<ProjectDependencyUseResult> GetProjectDependencyUseAsync(ProjectDependencyUseRequest request, CancellationToken cancellationToken)
        {
            Asked++;
            if (Failure is not null) return Task.FromException<ProjectDependencyUseResult>(Failure);
            const string packages = "/packages/";
            ProjectDependencyReferenceUse[] references =
            [
                new(packages + "used.pkg/1.0.0/lib/net10.0/Used.Pkg.dll", null, "Used.Pkg", Used: true),
                new(packages + "unused.pkg/1.0.0/lib/net10.0/Unused.Pkg.dll", null, "Unused.Pkg", Used: false),
                new(packages + "leaf.pkg/1.0.0/lib/net10.0/Leaf.Pkg.dll", null, "Leaf.Pkg", Used: true),
                new("/dotnet/packs/Microsoft.NETCore.App.Ref/10.0.0/ref/net10.0/System.Runtime.dll", null, "System.Runtime", Used: true),
            ];
            return Task.FromResult(new ProjectDependencyUseResult([.. Frameworks.Select(framework => new ProjectDependencyCompilationUse(request.ProjectPath, framework, "C#", 0, null, references))]));
        }

        public Task<string> ReadProjectFileAsync(string projectPath) => File.ReadAllTextAsync(projectPath);

        public Task<bool> ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string notes)
        {
            Reviewed.AddRange(changes);
            return Task.FromResult(false);
        }

        public Task RestoreProjectAsync(string projectPath)
        {
            Restored++;
            return Task.CompletedTask;
        }

        public void ProjectFilesChanged(string status) { }
        public void DependenciesOverlayChanged() { }

        private static string Assets(string projectPath) => $$"""
            {
              "version": 4,
              "targets": {
                "net10.0": {
                  "Used.Pkg/1.0.0": { "type": "package", "compile": { "lib/net10.0/Used.Pkg.dll": {} }, "runtime": { "lib/net10.0/Used.Pkg.dll": {} } },
                  "Unused.Pkg/1.0.0": { "type": "package", "compile": { "lib/net10.0/Unused.Pkg.dll": {} }, "runtime": { "lib/net10.0/Unused.Pkg.dll": {} } },
                  "Mid.Pkg/1.0.0": { "type": "package", "dependencies": { "Leaf.Pkg": "1.0.0" }, "compile": { "lib/net10.0/_._": {} } },
                  "Leaf.Pkg/1.0.0": { "type": "package", "compile": { "lib/net10.0/Leaf.Pkg.dll": {} }, "runtime": { "lib/net10.0/Leaf.Pkg.dll": {} } },
                  "Tool.Analyzers/1.0.0": { "type": "package" }
                }
              },
              "libraries": {
                "Used.Pkg/1.0.0": { "type": "package", "path": "used.pkg/1.0.0", "files": [ "lib/net10.0/Used.Pkg.dll" ] },
                "Unused.Pkg/1.0.0": { "type": "package", "path": "unused.pkg/1.0.0", "files": [ "lib/net10.0/Unused.Pkg.dll" ] },
                "Mid.Pkg/1.0.0": { "type": "package", "path": "mid.pkg/1.0.0", "files": [ "lib/net10.0/_._" ] },
                "Leaf.Pkg/1.0.0": { "type": "package", "path": "leaf.pkg/1.0.0", "files": [ "lib/net10.0/Leaf.Pkg.dll" ] },
                "Tool.Analyzers/1.0.0": { "type": "package", "path": "tool.analyzers/1.0.0", "files": [ "analyzers/dotnet/cs/Tool.Analyzers.dll" ] }
              },
              "projectFileDependencyGroups": {
                "net10.0": [ "Mid.Pkg >= 1.0.0", "Tool.Analyzers >= 1.0.0", "Unused.Pkg >= 1.0.0", "Used.Pkg >= 1.0.0" ]
              },
              "packageFolders": { "/packages/": {} },
              "project": {
                "version": "1.0.0",
                "restore": { "projectName": "App", "projectPath": {{JsonSerializer.Serialize(projectPath)}}, "frameworks": { "net10.0": { "targetAlias": "net10.0", "projectReferences": {} } } },
                "frameworks": {
                  "net10.0": {
                    "framework": "net10.0", "targetAlias": "net10.0",
                    "dependencies": {
                      "Mid.Pkg": { "target": "Package", "version": "[1.0.0, )" },
                      "Tool.Analyzers": { "suppressParent": "All", "target": "Package", "version": "[1.0.0, )" },
                      "Unused.Pkg": { "target": "Package", "version": "[1.0.0, )" },
                      "Used.Pkg": { "target": "Package", "version": "[1.0.0, )" }
                    }
                  }
                }
              }
            }
            """;
    }
}
