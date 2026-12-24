using System.Text.Json;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Asks MSBuild which assemblies a project references, the way a build resolves them: HintPath and file references,
/// project reference outputs, and the dependencies and satellites found beside them. Framework and NuGet reference
/// assemblies are left out; the preview takes package runtime assets from the build's .deps.json instead.
/// Referenced projects are followed, so their own HintPath references (often <c>Private=false</c>) are found too.
/// </summary>
public static class PreviewReferenceResolver
{
    public const int MaximumProjects = 32;

    /// <param name="References">The answer.</param>
    /// <param name="Projects">The projects it was put together from.</param>
    /// <param name="Inputs">Other files it depends on, whether they exist or not.</param>
    internal sealed record Resolution(PreviewReferenceSet References, IReadOnlyCollection<string> Projects, IReadOnlyCollection<string> Inputs);

    public static async Task<PreviewReferenceSet> ResolveAsync(string projectPath, string configuration, string? framework, CancellationToken cancellationToken, string? msbuildPath = null) =>
        (await ResolveProjectsAsync(projectPath, configuration, framework, msbuildPath, cancellationToken).ConfigureAwait(false)).References;

    internal static async Task<Resolution> ResolveProjectsAsync(string projectPath, string configuration, string? framework, string? msbuildPath, CancellationToken cancellationToken)
    {
        projectPath = Path.GetFullPath(projectPath);
        var graph = await PreviewReferenceGraph.ReadAsync(projectPath, configuration, framework, msbuildPath, cancellationToken).ConfigureAwait(false);
        var assemblies = new Dictionary<string, PreviewReference>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        var inputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<(string Project, string? Framework)>([(projectPath, framework)]);
        int asked = 0;
        while (pending.TryDequeue(out var next))
        {
            if (!visited.Add(next.Project)) continue;
            if (graph.Contains(next.Project))
            {
                // More than one when the project is referenced for several of its frameworks.
                foreach (var answer in graph[next.Project])
                {
                    Add(answer.Selection);
                    inputs.UnionWith(answer.Inputs);
                }
                continue;
            }
            // The others could not be resolved along with the project. Asked alone, each says why, or does have an answer.
            if (!File.Exists(next.Project))
            {
                warnings.Add($"References of {Path.GetFileName(next.Project)} could not be resolved: the project file does not exist.");
                continue;
            }
            if (++asked > MaximumProjects)
            {
                warnings.Add($"Only the first {MaximumProjects} projects' references were resolved.");
                break;
            }
            // Reading the answer is inside too: output that is not the expected JSON is this project's warning, not the failure of every project's references.
            try
            {
                Add(Select(await QueryAsync(next.Project, configuration, next.Framework, msbuildPath, cancellationToken).ConfigureAwait(false)));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                warnings.Add($"References of {Path.GetFileName(next.Project)} could not be resolved: {exception.Message}");
            }
        }
        var references = new PreviewReferenceSet([.. assemblies.Values.OrderBy(reference => reference.RelativePath, StringComparer.OrdinalIgnoreCase)], [.. directories.Order(StringComparer.OrdinalIgnoreCase)], warnings);
        return new(references, visited, inputs);

        void Add(Selection result)
        {
            // The previewed project's own copy-local choices come first; referenced projects add what is still missing.
            foreach (var reference in result.Assemblies) assemblies.TryAdd(reference.RelativePath, reference);
            directories.UnionWith(result.SearchDirectories);
            // A referenced project may target other frameworks; MSBuild picks its nearest match only when it has one.
            foreach (var project in result.ProjectReferences) pending.Enqueue((project, null));
        }
    }

    private static async Task<string> QueryAsync(string projectPath, string configuration, string? framework, string? msbuildPath, CancellationToken cancellationToken)
    {
        // BuildingProject=true makes ResolveAssemblyReferences search for dependencies, as a real build does;
        // BuildProjectReferences=false keeps it from compiling anything.
        var arguments = new List<string>
        {
            projectPath, "-nologo", "-t:ResolveAssemblyReferences", $"-p:Configuration={configuration}",
            "-p:BuildingProject=true", "-p:BuildProjectReferences=false",
            "-getItem:ReferencePath,ReferenceDependencyPaths,ReferenceSatellitePaths,ProjectReference"
        };
        if (!string.IsNullOrWhiteSpace(framework)) arguments.Add($"-p:TargetFramework={framework}");
        var directory = Path.GetDirectoryName(projectPath)!;
        var result = msbuildPath is null ? (ExitCode: -1, Output: "", Error: "")
            : await ProcessRunner.CaptureAsync(ProcessRunner.Create(msbuildPath, directory, arguments), cancellationToken).ConfigureAwait(false);
        // MSBuild before Visual Studio 2022 17.8 has no -getItem switch; the .NET SDK evaluates most legacy projects too.
        if (result.ExitCode != 0) result = await ProcessRunner.CaptureAsync(ProcessRunner.DotNet(directory, ["msbuild", .. arguments]), cancellationToken).ConfigureAwait(false);
        // The first line that opens with a brace: a notice or warning printed before the JSON can contain one.
        var start = ProjectDiscovery.JsonOutputStart(result.Output);
        if (result.ExitCode != 0 || start < 0)
            throw new InvalidOperationException(FirstLine(result.Error) ?? FirstLine(result.Output) ?? $"MSBuild exited with code {result.ExitCode}. Restore the project.");
        return result.Output[start..];
    }

    private static string? FirstLine(string text) => text.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0);

    public sealed record Selection(IReadOnlyList<PreviewReference> Assemblies, IReadOnlyList<string> SearchDirectories, IReadOnlyList<string> ProjectReferences);

    /// <summary>One resolved file as MSBuild describes it, with empty text for metadata it does not have.</summary>
    internal sealed record Item(string Group, string FullPath, string NuGetPackageId, string FrameworkReferenceName, string FrameworkFile, string ExternallyResolved,
        string ReferenceSourceTarget, string DestinationSubDirectory);

    /// <summary>Whether a project reference leads to more libraries. One made only to build first does not.</summary>
    internal static bool IsFollowed(string project, string? referenceOutputAssembly) =>
        project.EndsWith("proj", StringComparison.OrdinalIgnoreCase) && referenceOutputAssembly is not "false";

    /// <summary>Picks the references a preview needs from MSBuild's <c>-getItem</c> JSON.</summary>
    public static Selection Select(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
        var items = document.RootElement.GetProperty("Items");
        IEnumerable<JsonElement> Group(string name) => items.TryGetProperty(name, out var group) ? group.EnumerateArray() : [];
        string Metadata(JsonElement item, string name) => item.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
        return Select(
            new[] { "ReferencePath", "ReferenceDependencyPaths", "ReferenceSatellitePaths" }.SelectMany(group => Group(group).Select(item => new Item(group, Metadata(item, "FullPath"),
                Metadata(item, "NuGetPackageId"), Metadata(item, "FrameworkReferenceName"), Metadata(item, "FrameworkFile"), Metadata(item, "ExternallyResolved"),
                Metadata(item, "ReferenceSourceTarget"), Metadata(item, "DestinationSubDirectory")))),
            [.. Group("ProjectReference").Where(item => IsFollowed(Metadata(item, "FullPath"), Metadata(item, "ReferenceOutputAssembly"))).Select(item => Metadata(item, "FullPath"))]);
    }

    internal static Selection Select(IEnumerable<Item> items, IReadOnlyList<string> projects)
    {
        var assemblies = new List<PreviewReference>();
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var path = item.FullPath;
            if (path.Length == 0 || !Path.IsPathRooted(path)) continue;
            // Framework packs and NuGet packages resolve to compile-only reference assemblies.
            if (item.NuGetPackageId.Length > 0 || item.FrameworkReferenceName.Length > 0 || item.FrameworkFile == "true" || item.ExternallyResolved == "true") continue;
            if (Path.GetExtension(path).ToLowerInvariant() is not (".dll" or ".exe")) continue;
            var subdirectory = item.DestinationSubDirectory.Replace('\\', '/').Trim('/');
            if (subdirectory.Split('/').Any(part => part is "." or ".." || part.Contains(':'))) continue;
            assemblies.Add(new(path, subdirectory.Length == 0 ? Path.GetFileName(path) : subdirectory + "/" + Path.GetFileName(path)));
            // HintPath folders often hold further assemblies that load late, such as plugins and design-time parts.
            if (item.Group != "ReferenceSatellitePaths" && item.ReferenceSourceTarget != "ProjectReference" && Path.GetDirectoryName(path) is { } directory)
                directories.Add(directory);
        }
        return new([.. assemblies.DistinctBy(reference => reference.RelativePath, StringComparer.OrdinalIgnoreCase)], [.. directories], projects);
    }
}
