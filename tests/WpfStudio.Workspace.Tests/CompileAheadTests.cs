using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace WpfStudio.Workspace.Tests;

/// <summary>Compiling the projects of a saved model before anything asks for them.</summary>
public sealed class CompileAheadTests
{
    [Fact]
    public async Task EveryProjectIsCompiledDependenciesFirst()
    {
        using var workspace = new AdhocWorkspace();
        var solution = Chain(workspace, 4);
        var started = new List<string>();
        await WorkspaceEngine.CompileAsync(solution.GetProjectDependencyGraph().GetTopologicallySortedProjects(), id =>
        {
            started.Add(solution.GetProject(id)!.Name);
            return solution.GetProject(id);
        }, atOnce: 1);
        Assert.Equal(["P0", "P1", "P2", "P3"], started);
        Assert.All(solution.Projects, project => Assert.True(project.TryGetCompilation(out _), project.Name));
    }

    [Fact]
    public async Task NothingMoreIsCompiledOnceAnotherLoadBegan()
    {
        using var workspace = new AdhocWorkspace();
        var solution = Chain(workspace, 4);
        int asked = 0;
        await WorkspaceEngine.CompileAsync(solution.GetProjectDependencyGraph().GetTopologicallySortedProjects(), id => ++asked > 2 ? null : solution.GetProject(id), atOnce: 1);
        Assert.Equal(4, asked);
        Assert.Equal(["P0", "P1"], solution.Projects.Where(project => project.TryGetCompilation(out _)).Select(project => project.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>Projects that each reference the one before, added in the opposite order.</summary>
    private static Solution Chain(AdhocWorkspace workspace, int count)
    {
        var ids = Enumerable.Range(0, count).Select(_ => ProjectId.CreateNewId()).ToArray();
        var solution = workspace.CurrentSolution;
        for (var i = count - 1; i >= 0; i--)
        {
            solution = solution.AddProject(ProjectInfo.Create(ids[i], VersionStamp.Create(), "P" + i, "P" + i, LanguageNames.CSharp, compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)))
                .AddDocument(DocumentId.CreateNewId(ids[i]), $"Type{i}.cs", SourceText.From($"public class Type{i} {{ }}"));
        }
        for (var i = 1; i < count; i++)
            solution = solution.AddProjectReference(ids[i], new ProjectReference(ids[i - 1]));
        return solution;
    }
}
