using WpfStudio.Contracts;
using WpfStudio.Core.Projects.Dependencies;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// The language worker's answer for a project restored for real: which of its packages the code uses. The packages are ones this
/// repository restores itself, so the restore is served from the machine's package folder.
/// </summary>
public sealed class ProjectDependenciesWorkerTests
{
    private const string Code = "namespace Fixture;\npublic partial class Model : CommunityToolkit.Mvvm.ComponentModel.ObservableObject { }\n";

    [Fact]
    public async Task UsedUnusedAndAnalyzerOnlyPackagesAreToldApartAndAnErrorLeavesThemOpen()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WpfStudio-Dependencies-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var projectPath = Path.Combine(directory, "Fixture.csproj");
            await File.WriteAllTextAsync(projectPath, "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup><ItemGroup>"
                + "<PackageReference Include='CommunityToolkit.Mvvm' Version='8.4.2'/><PackageReference Include='Newtonsoft.Json' Version='13.0.4'/>"
                + "<PackageReference Include='WpfAnalyzers' Version='4.1.1' PrivateAssets='all'/></ItemGroup></Project>");
            var model = Path.Combine(directory, "Model.cs");
            await File.WriteAllTextAsync(model, Code);
            Assert.Equal(0, (await new BuildService().RunAsync(new(projectPath, BuildOperation.Restore))).ExitCode);

            await using var client = new WorkspaceClient();
            var project = Assert.Single((await client.LoadAsync(new(projectPath))).Projects);
            var report = ProjectDependencyAnalysis.Read(project);
            Assert.NotNull(report.Assets);
            Assert.Equal(["CommunityToolkit.Mvvm", "Newtonsoft.Json", "WpfAnalyzers"], report.References.Select(reference => reference.Name));

            var use = await client.GetProjectDependencyUseAsync(new(project.ProjectPath));
            var compilation = Assert.Single(use.Compilations);
            Assert.Equal(0, compilation.ErrorCount);
            var found = ProjectDependencyAnalysis.Check(report, use);
            ProjectDependencyEntry Entry(string name) => found.References.Single(reference => reference.Name == name);
            Assert.Equal(DependencyVerdict.Used, Entry("CommunityToolkit.Mvvm").Verdict);
            Assert.Equal(DependencyVerdict.AppearsUnused, Entry("Newtonsoft.Json").Verdict);
            Assert.Equal(DependencyVerdict.CannotTell, Entry("WpfAnalyzers").Verdict);
            Assert.Contains("analyzers", Entry("WpfAnalyzers").Reason, StringComparison.Ordinal);
            Assert.Equal("1 project, 3 direct references. 1 appears unused, 1 cannot be judged.", ProjectDependencyAnalysis.Summary([found]));

            // With an error in the code nothing can be called unused.
            Assert.True((await client.UpdateDocumentAsync(new(model, Code + "public class Broken { public int Value() => \"text\"; }\n", 1, Analyze: false))).Accepted);
            var broken = ProjectDependencyAnalysis.Check(report, await client.GetProjectDependencyUseAsync(new(project.ProjectPath)));
            Assert.All(broken.References, reference => Assert.Equal(DependencyVerdict.CannotTell, reference.Verdict));
            Assert.Contains("1 compiler error", broken.References[0].Reason, StringComparison.Ordinal);

            // A project the worker did not load gets a reason, not an answer.
            var missing = await client.GetProjectDependencyUseAsync(new(Path.Combine(directory, "Other", "Other.csproj")));
            Assert.Empty(missing.Compilations);
            Assert.False(string.IsNullOrEmpty(missing.Status));
        }
        finally
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public async Task XamlThatOnlyOneTargetFrameworkIncludesIsReadForThatFramework()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WpfStudio-Dependencies-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            // The project is loaded without a chosen framework, so the files listed at load are the outer build's, which has
            // no TargetFramework and so not this Page item. Only the net8.0 build names Newtonsoft.Json, and only in XAML.
            var projectPath = Path.Combine(directory, "Fixture.csproj");
            await File.WriteAllTextAsync(projectPath, "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFrameworks>net10.0;net8.0</TargetFrameworks><Nullable>enable</Nullable></PropertyGroup>"
                + "<ItemGroup><PackageReference Include='Newtonsoft.Json' Version='13.0.4'/><None Remove='Only8.xaml'/></ItemGroup>"
                + "<ItemGroup Condition=\"'$(TargetFramework)' == 'net8.0'\"><Page Include='Only8.xaml'/></ItemGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(directory, "Model.cs"), "namespace Fixture;\npublic class Model { }\n");
            await File.WriteAllTextAsync(Path.Combine(directory, "Only8.xaml"),
                "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:json=\"clr-namespace:Newtonsoft.Json;assembly=Newtonsoft.Json\" />");
            Assert.Equal(0, (await new BuildService().RunAsync(new(projectPath, BuildOperation.Restore))).ExitCode);

            await using var client = new WorkspaceClient();
            var project = (await client.LoadAsync(new(projectPath))).Projects.First();
            var report = ProjectDependencyAnalysis.Read(project);
            var use = await client.GetProjectDependencyUseAsync(new(project.ProjectPath));
            Assert.Equal(["net10.0", "net8.0"], use.Compilations.Select(compilation => compilation.TargetFramework).Order(StringComparer.Ordinal));
            Assert.All(use.Compilations, compilation => Assert.Null(compilation.XamlProblem));
            bool InXaml(string framework) => use.Compilations.Single(compilation => compilation.TargetFramework == framework)
                .References.Single(reference => reference.AssemblyName == "Newtonsoft.Json").InXaml;
            Assert.True(InXaml("net8.0"));
            Assert.False(InXaml("net10.0"));
            var json = ProjectDependencyAnalysis.Check(report, use).References.Single(reference => reference.Name == "Newtonsoft.Json");
            Assert.NotEqual(DependencyVerdict.AppearsUnused, json.Verdict);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
