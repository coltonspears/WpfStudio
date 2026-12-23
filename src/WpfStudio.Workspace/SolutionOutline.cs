using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.Workspace;

/// <summary>
/// The projects and files of a workspace as far as they can be told without MSBuild or the language worker, so that Solution Explorer
/// shows the solution at once and the tabs come back while language services are still loading. The model saved by the last full
/// load has them as MSBuild saw them; without one the project files are read as XML. The snapshot the worker answers with replaces it.
/// </summary>
public static class SolutionOutline
{
    /// <summary>The part of a saved model an outline needs. The compiler options, references and evaluations beside it are skipped unread.</summary>
    private sealed record SavedModel(string Path, string Sdk, IReadOnlyList<WorkspaceProject> Models);

    /// <summary>
    /// Null when the workspace file cannot be read as a solution, filter or project. The load that follows says why, so nothing is
    /// thrown here. The snapshot is <see cref="WorkspaceSnapshot.Cached"/>: whatever takes its projects as final has to wait.
    /// </summary>
    /// <param name="saved">True when the outline came from a saved model, which the worker will start from as well.</param>
    public static WorkspaceSnapshot? Read(LoadWorkspaceRequest request, out bool saved, CancellationToken cancellationToken = default)
    {
        saved = false;
        WorkspaceLayout layout;
        try
        {
            layout = ProjectDiscovery.ReadLayout(request.Path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or XmlException)
        {
            return null;
        }
        cancellationToken.ThrowIfCancellationRequested();
        var model = ReadSaved(request);
        saved = model is not null;
        var projects = model is null ? ReadProjects(request, layout, cancellationToken) : StillThere(model.Models, cancellationToken);
        var configurations = ProjectDiscovery.GetDeclaredConfigurations(layout.Path);
        return new(layout.Path, model?.Sdk ?? "…", projects, [], configurations.Count > 0 ? configurations : null, Cached: true, layout.SolutionPath,
            layout.SolutionPath is null ? null : layout.Projects.Select(project => project.Path).ToArray(), SolutionFolders: layout.SolutionFolders);
    }

    private static SavedModel? ReadSaved(LoadWorkspaceRequest request)
    {
        try
        {
            var file = SolutionCache.FileFor(request);
            if (!File.Exists(file)) return null;
            using var stream = SharedFile.OpenRead(file);
            var model = JsonSerializer.Deserialize<SavedModel>(stream);
            return model is { Models.Count: > 0 } && string.Equals(model.Path, Path.GetFullPath(request.Path), StringComparison.OrdinalIgnoreCase) ? model : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The saved projects without the projects and files deleted since. Each file is looked up on its own, so this runs in parallel.</summary>
    private static WorkspaceProject[] StillThere(IReadOnlyList<WorkspaceProject> projects, CancellationToken cancellationToken) =>
        projects.AsParallel().AsOrdered().WithCancellation(cancellationToken).Where(project => File.Exists(project.ProjectPath))
            .Select(project => project with { Files = project.Files.Where(file => File.Exists(file.Path)).ToArray() }).ToArray();

    private static WorkspaceProject[] ReadProjects(LoadWorkspaceRequest request, WorkspaceLayout layout, CancellationToken cancellationToken)
    {
        var roots = ProjectDiscovery.RootsOf(layout, request.Projects);
        var references = ProjectDiscovery.ReadProjectReferences(roots, cancellationToken);
        // As in a full load: the projects asked for in the solution's order, then the ones only reached by a reference.
        var paths = roots.Concat(ProjectDiscovery.ReferenceClosure(roots, references).Order(StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToArray();
        return paths.AsParallel().AsOrdered().WithCancellation(cancellationToken).Select(ReadProject).ToArray();
    }

    private static WorkspaceProject ReadProject(string projectPath)
    {
        var name = Path.GetFileNameWithoutExtension(projectPath);
        var sdkStyle = ProjectDiscovery.IsSdkStyle(projectPath);
        XDocument? xml = null;
        try
        {
            using var stream = SharedFile.OpenRead(projectPath);
            xml = XDocument.Load(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
        {
            // A half-merged project file still has its folder to show.
        }
        string? Property(string property) => xml?.Descendants().FirstOrDefault(element => element.Name.LocalName == property)?.Value.Trim() is { Length: > 0 } value
            && !value.Contains("$(", StringComparison.Ordinal) ? value : null;
        // An SDK-style project takes in its folder; an older one lists every file it has.
        var files = (sdkStyle || xml is null ? FolderFiles(projectPath) : ListedFiles(xml, projectPath)).DistinctBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
            .OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var framework = Property("TargetFramework") ?? Property("TargetFrameworks")?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return new(projectPath, name, projectPath, framework, null, Property("OutputType") is { } output && output.EndsWith("exe", StringComparison.OrdinalIgnoreCase),
            files, Property("AssemblyName"), null, sdkStyle, null, ProjectDiscovery.ReadDeclaredDependencies(projectPath));
    }

    /// <summary>What the .NET SDK takes in by default: everything below the project but build output, user files and folders with a leading dot.</summary>
    private static IEnumerable<WorkspaceFile> FolderFiles(string projectPath)
    {
        var directory = Path.GetDirectoryName(projectPath)!;
        return ProjectDiscovery.FallbackFiles(projectPath)
            .Where(file => !file.Path.EndsWith(".user", StringComparison.OrdinalIgnoreCase)
                && !Path.GetDirectoryName(file.Path.AsSpan())[directory.Length..].Contains(@"\.", StringComparison.Ordinal))
            .Select(file => file with { Kind = KindOf(file.Path) });
    }

    private static string KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" => "Compile",
        ".xaml" => "Page",
        _ => "None"
    };

    private static IEnumerable<WorkspaceFile> ListedFiles(XDocument xml, string projectPath)
    {
        var directory = Path.GetDirectoryName(projectPath)!;
        foreach (var item in xml.Descendants().Where(element => element.Parent?.Name.LocalName == "ItemGroup" && ProjectDiscovery.IsFileItem(element.Name.LocalName)))
        {
            // A path made of MSBuild properties or wildcards names no file until MSBuild has expanded it.
            if ((string?)item.Attribute("Include") is not { Length: > 0 } include || include.Contains("$(", StringComparison.Ordinal) || include.Contains('*')) continue;
            var path = Path.GetFullPath(Uri.UnescapeDataString(include), directory);
            if (File.Exists(path)) yield return new(path, Path.GetFileName(path), item.Name.LocalName);
        }
    }
}
