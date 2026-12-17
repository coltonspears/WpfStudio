using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>The code metrics request through a real language worker: a loaded project, an open buffer, one file, and a project it does not know.</summary>
public sealed class CodeMetricsIntegrationTests
{
    [Fact]
    public async Task TheWorkerMeasuresALoadedProjectAndItsOpenBuffers()
    {
        string directory = Path.Combine(Path.GetTempPath(), "WpfStudio-CodeMetrics " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string project = Path.Combine(directory, "Shop.csproj");
        string order = Path.Combine(directory, "Order.cs");
        await File.WriteAllTextAsync(project, "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(order, "namespace Shop;\npublic class Order\n{\n    public int Save(int a) { if (a > 0) return 1; return 0; }\n}\n");
        await File.WriteAllTextAsync(Path.Combine(directory, "Customer.cs"), "namespace Shop;\npublic class Customer { }\n");
        await File.WriteAllTextAsync(Path.Combine(directory, "Order.g.cs"), "namespace Shop;\npublic partial class Generated { }\n");
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await using var client = new WorkspaceClient();
        var loaded = await client.LoadAsync(new(project));
        Assert.DoesNotContain(loaded.Issues, issue => issue.Severity == "Error");

        var result = await client.GetCodeMetricsAsync(new(5, project));
        Assert.True(result.Accepted, result.Status);
        Assert.Equal((5L, "Shop", 2), (result.Generation, result.ProjectName, result.FilesMeasured));
        // Order.g.cs, and the files the build writes under obj (global usings, assembly attributes), which depend on the SDK.
        Assert.True(result.GeneratedFilesSkipped >= 1);
        Assert.Equal(["Customer", "Order"], result.Types.Select(type => type.Name).Order(StringComparer.Ordinal));
        Assert.Equal(2, result.Types.Single(type => type.Name == "Order").Members.Single().Complexity);

        // The editor's unsaved text is what is measured.
        Assert.True((await client.UpdateDocumentAsync(new(order, "namespace Shop;\npublic class Order\n{\n    public int Save(int a) => a > 0 && a < 9 ? 1 : 0;\n}\n", 2, Analyze: false))).Accepted);
        var edited = await client.GetCodeMetricsAsync(new(6, project, order));
        Assert.Equal(3, Assert.Single(edited.Types).Members.Single().Complexity);
        Assert.Equal(1, edited.FilesMeasured);

        var elsewhere = await client.GetCodeMetricsAsync(new(7, Path.Combine(directory, "Other.csproj")));
        Assert.False(elsewhere.Accepted);
        Assert.Contains("not part of the loaded solution", elsewhere.Status, StringComparison.Ordinal);
    }
}
