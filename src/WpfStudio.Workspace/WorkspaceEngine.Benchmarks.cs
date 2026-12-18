using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Benchmarks;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    // What a project's benchmarks were when it was in this state. A project in another state is read again as a whole.
    private readonly Dictionary<ProjectId, (VersionStamp Declarations, VersionStamp Text, IReadOnlyList<BenchmarkClassEntry> Classes)> _benchmarks = [];

    public async Task<BenchmarkCatalog> GetBenchmarksAsync(CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        Solution? solution;
        lock (_gate) solution = CurrentSolution;
        if (solution is null) return new([], [], Status: "Open a solution to find its benchmarks.");
        var projects = new List<BenchmarkProjectEntry>();
        var classes = new List<BenchmarkClassEntry>();
        foreach (var project in solution.Projects.Where(project => project.FilePath is not null && project.Language == LanguageNames.CSharp))
        {
            if (BenchmarkDiscovery.HasBenchmarkDotNet(project))
            {
                projects.Add(new(project.FilePath!, Path.GetFileNameWithoutExtension(project.FilePath!)));
                classes.AddRange(await BenchmarksOfAsync(project, cancellationToken).ConfigureAwait(false));
            }
            else if (BenchmarkDiscovery.NamesBenchmarkDotNet(project.FilePath!))
                projects.Add(new(project.FilePath!, Path.GetFileNameWithoutExtension(project.FilePath!), Restored: false));
        }
        lock (_benchmarks) foreach (var gone in _benchmarks.Keys.Where(id => !solution.ContainsProject(id)).ToArray()) _benchmarks.Remove(gone);
        // A project that targets several frameworks is loaded once for each; the restored load wins over one that is not.
        var listed = projects.OrderBy(project => project.Restored ? 0 : 1).DistinctBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase)
            .OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var found = classes.DistinctBy(entry => (entry.ProjectPath, entry.ClassName)).ToArray();
        var kept = new List<BenchmarkClassEntry>();
        int methods = 0;
        foreach (var entry in found)
        {
            if (methods + entry.Methods.Count > BenchmarkDiscovery.MaximumMethods) break;
            methods += entry.Methods.Count;
            kept.Add(entry);
        }
        bool truncated = kept.Count < found.Length;
        string? status = listed.Length == 0
            ? "No project of this solution references BenchmarkDotNet."
            : found.Length == 0 && listed.All(project => !project.Restored)
                ? "BenchmarkDotNet is in the project file but not restored yet: build or restore the project."
                : found.Length == 0 ? "The benchmark projects have no [Benchmark] methods yet."
                : truncated ? $"Only the first {methods} benchmark methods are listed." : null;
        return new(listed, kept, truncated, status);
    }

    private async Task<IReadOnlyList<BenchmarkClassEntry>> BenchmarksOfAsync(Project project, CancellationToken cancellationToken)
    {
        var declarations = await project.GetDependentSemanticVersionAsync(cancellationToken).ConfigureAwait(false);
        var edited = await project.GetLatestDocumentVersionAsync(cancellationToken).ConfigureAwait(false);
        lock (_benchmarks) if (_benchmarks.TryGetValue(project.Id, out var known) && known.Declarations == declarations && known.Text == edited) return known.Classes;
        var found = await BenchmarkDiscovery.FindAsync(project, cancellationToken).ConfigureAwait(false);
        lock (_benchmarks) _benchmarks[project.Id] = (declarations, edited, found);
        return found;
    }
}
