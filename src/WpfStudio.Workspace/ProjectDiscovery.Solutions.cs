using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.Workspace;

/// <summary>
/// A project as its solution lists it. <paramref name="Listed"/> is the path as the solution file writes it, which a
/// solution filter has to repeat for MSBuild to find the project in the solution. <paramref name="Folder"/> is the solution folder
/// it is in, with the folders around that one before it, such as <c>src/Tools</c>; empty at the top of the solution.
/// </summary>
public sealed record SolutionProject(string Path, string Listed, string Folder = "")
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
}

/// <summary>
/// What a workspace file names. <paramref name="SolutionPath"/> is the solution itself: the file, or the one a solution
/// filter points at; a project opened on its own has none. <paramref name="Projects"/> are all the C# projects of that
/// solution in its order, and <paramref name="Chosen"/> the ones a solution filter lists, null when the file is not a filter.
/// </summary>
public sealed record WorkspaceLayout(string Path, string? SolutionPath, IReadOnlyList<SolutionProject> Projects, IReadOnlyList<string>? Chosen, IReadOnlyList<string> Issues)
{
    /// <summary>The <see cref="SolutionProject.Folder"/> of each project that is in one, by project path; null when there is no solution.</summary>
    public IReadOnlyDictionary<string, string>? SolutionFolders => SolutionPath is null
        ? null
        : Projects.Where(project => project.Folder.Length > 0).ToDictionary(project => project.Path, project => project.Folder, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Solutions, the solution filters (.slnf) that name part of one, and which projects need which.</summary>
public static partial class ProjectDiscovery
{
    private static readonly JsonDocumentOptions FilterJson = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>A Visual Studio solution filter: a JSON file that names a solution and the projects of it to load.</summary>
    public static bool IsSolutionFilter(string path) => path.EndsWith(".slnf", StringComparison.OrdinalIgnoreCase);

    /// <summary>A file that can be opened as a workspace: a solution, a solution filter or a C# project.</summary>
    public static bool IsWorkspaceFile(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".sln" or ".slnx" or ".slnf" or ".csproj";

    /// <summary>The solution a filter file points at, otherwise the file itself: the place its SDK is chosen from. A filter that cannot be read stands for itself.</summary>
    public static string SolutionOf(string workspacePath)
    {
        if (!IsSolutionFilter(workspacePath)) return workspacePath;
        try { return ReadSolutionFilter(System.IO.Path.GetFullPath(workspacePath)).SolutionPath; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException) { return workspacePath; }
    }

    /// <summary>
    /// Reads what <paramref name="workspacePath"/> names without evaluating any project. A filter that lists a project its solution
    /// does not have is read without it, and says so in <see cref="WorkspaceLayout.Issues"/>; MSBuild refuses such a filter outright.
    /// </summary>
    /// <exception cref="InvalidDataException">The solution filter is not valid JSON, or lacks the solution path or project list.</exception>
    /// <exception cref="FileNotFoundException">The solution a filter points at does not exist.</exception>
    public static WorkspaceLayout ReadLayout(string workspacePath)
    {
        workspacePath = System.IO.Path.GetFullPath(workspacePath);
        if (workspacePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            return new(workspacePath, null, [new(workspacePath, System.IO.Path.GetFileName(workspacePath))], null, []);
        if (!IsSolutionFilter(workspacePath)) return new(workspacePath, workspacePath, ReadSolutionProjects(workspacePath), null, []);
        var (solutionPath, listed) = ReadSolutionFilter(workspacePath);
        if (!File.Exists(solutionPath))
            throw new FileNotFoundException($"{System.IO.Path.GetFileName(workspacePath)} points at a solution that does not exist: {solutionPath}", solutionPath);
        var projects = ReadSolutionProjects(solutionPath);
        var chosen = listed.Select(project => project.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A project of the solution in another language is listed rightly; only the C# projects load.
        var known = ReadSolutionEntries(solutionPath).Select(project => project.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var issues = listed.Select(project => project.Path).Where(path => !known.Contains(path)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => $"{System.IO.Path.GetFileName(workspacePath)} lists {path}, which {System.IO.Path.GetFileName(solutionPath)} does not contain. It was left out.").ToArray();
        return new(workspacePath, solutionPath, projects, projects.Select(project => project.Path).Where(chosen.Contains).ToArray(), issues);
    }

    /// <summary>
    /// The projects a load or a build starts from: the ones asked for, otherwise the ones a filter file lists, otherwise all of
    /// them. Asked-for projects that the solution no longer has are dropped, and when none is left the file decides again.
    /// </summary>
    public static IReadOnlyList<string> RootsOf(WorkspaceLayout layout, IReadOnlyList<string>? requested)
    {
        var all = layout.Projects.Select(project => project.Path).ToArray();
        if (layout.SolutionPath is null) return all;
        if (requested is { Count: > 0 })
        {
            var asked = new HashSet<string>(requested.Select(path => System.IO.Path.GetFullPath(path)), StringComparer.OrdinalIgnoreCase);
            var roots = all.Where(asked.Contains).ToArray();
            if (roots.Length > 0) return roots;
        }
        return layout.Chosen ?? all;
    }

    private static IReadOnlyList<SolutionProject> ReadSolutionProjects(string solutionPath) =>
        ReadSolutionEntries(solutionPath).Where(project => project.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToArray();

    /// <summary>Every project a solution lists, in any language, in its order. Solution folders are not projects.</summary>
    private static IReadOnlyList<SolutionProject> ReadSolutionEntries(string solutionPath)
    {
        var directory = System.IO.Path.GetDirectoryName(solutionPath)!;
        IEnumerable<(string Text, string Folder)> listed;
        if (solutionPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            listed = ListedInXml(XDocument.Load(solutionPath));
        else if (solutionPath.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
            listed = ListedInText(SharedFile.ReadAllText(solutionPath));
        else throw new ArgumentException("Open a .sln, .slnx, .slnf or .csproj file.", nameof(solutionPath));
        return listed.Select(entry => FullPath(entry.Text, directory) is { } path ? new SolutionProject(path, entry.Text, entry.Folder) : null).OfType<SolutionProject>()
            .DistinctBy(project => project.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>
    /// The projects of a .slnx, each with its solution folder. A folder's name there is its whole path, <c>/src/Tools/</c>, and
    /// folders are written side by side, never inside one another.
    /// </summary>
    private static IEnumerable<(string Text, string Folder)> ListedInXml(XDocument solution)
    {
        foreach (var project in solution.Descendants().Where(element => element.Name.LocalName == "Project"))
        {
            if ((string?)project.Attribute("Path") is not { } text)
                continue;
            var folder = project.Parent is { Name.LocalName: "Folder" } parent ? (string?)parent.Attribute("Name") : null;
            yield return (text, string.Join('/', (folder ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries)));
        }
    }

    /// <summary>
    /// The projects of a .sln, each with its solution folder. The folders are written among the projects, and a section of their
    /// own says by id what is in which.
    /// </summary>
    private static IEnumerable<(string Text, string Folder)> ListedInText(string solution)
    {
        var entries = SolutionProjectRegex().Matches(solution).ToLookup(entry => entry.Groups["type"].Value.Equals(SolutionFolderType, StringComparison.OrdinalIgnoreCase));
        var folderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in entries[true])
            folderNames[folder.Groups["id"].Value] = folder.Groups["name"].Value;
        var folderOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match nested in NestedProjectRegex().Matches(NestedProjectsRegex().Match(solution).Groups["entries"].Value))
            folderOf[nested.Groups["id"].Value] = nested.Groups["folder"].Value;
        foreach (var project in entries[false])
        {
            var folders = new Stack<string>();
            // A badly merged file can put a folder inside itself.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var id = project.Groups["id"].Value;
            while (folderOf.TryGetValue(id, out var folder) && folderNames.TryGetValue(folder, out var name) && seen.Add(folder))
            {
                folders.Push(name);
                id = folder;
            }
            yield return (project.Groups["path"].Value, string.Join('/', folders));
        }
    }

    /// <summary>The project type a .sln gives a solution folder.</summary>
    private const string SolutionFolderType = "2150E333-8FDC-42A3-9474-1A3956D46DE8";

    /// <summary>
    /// The solution a filter file points at and the projects it lists, as full paths beside the text the filter writes for each.
    /// Visual Studio writes both relative, with backslashes.
    /// </summary>
    private static (string SolutionPath, IReadOnlyList<SolutionProject> Projects) ReadSolutionFilter(string filterPath)
    {
        var name = System.IO.Path.GetFileName(filterPath);
        try
        {
            using var json = JsonDocument.Parse(SharedFile.ReadAllText(filterPath), FilterJson);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("solution", out var solution) || solution.ValueKind != JsonValueKind.Object
                || !solution.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(path.GetString()))
                throw new InvalidDataException($"{name} is not a solution filter: it does not name a solution. A filter looks like {{ \"solution\": {{ \"path\": \"App.sln\", \"projects\": [ \"App\\\\App.csproj\" ] }} }}.");
            if (!solution.TryGetProperty("projects", out var projects) || projects.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"{name} is not a solution filter: it has no list of projects.");
            var solutionPath = FullPath(path.GetString()!, System.IO.Path.GetDirectoryName(filterPath)!)
                ?? throw new InvalidDataException($"{name} names a solution path that cannot be used: {path.GetString()}");
            var directory = System.IO.Path.GetDirectoryName(solutionPath)!;
            return (solutionPath, projects.EnumerateArray().Where(project => project.ValueKind == JsonValueKind.String)
                .Select(project => FullPath(project.GetString()!, directory) is { } full ? new SolutionProject(full, project.GetString()!) : null).OfType<SolutionProject>().ToArray());
        }
        catch (JsonException exception) { throw new InvalidDataException($"{name} is not a solution filter that can be read: {exception.Message}", exception); }
    }

    private static string? FullPath(string text, string directory)
    {
        try { return System.IO.Path.GetFullPath(text.Replace('\\', System.IO.Path.DirectorySeparatorChar), directory); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>
    /// The text of a solution filter that names <paramref name="projects"/> of the solution. Saved in <paramref name="filterDirectory"/>
    /// it names the solution relative to that folder, as Visual Studio writes it; with no folder it names the solution by its full
    /// path, for a filter that is kept away from the solution.
    /// </summary>
    public static string CreateSolutionFilter(string solutionPath, IEnumerable<SolutionProject> projects, string? filterDirectory = null)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteStartObject("solution");
            json.WriteString("path", filterDirectory is null ? solutionPath : System.IO.Path.GetRelativePath(filterDirectory, solutionPath).Replace('/', '\\'));
            json.WriteStartArray("projects");
            // Each project is written the way the solution writes it: MSBuild compares the two as text. Visual Studio sorts them.
            foreach (var project in projects.Select(project => project.Listed.Replace('/', '\\')).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
                json.WriteStringValue(project);
            json.WriteEndArray();
            json.WriteEndObject();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// The text Save as solution filter writes to <paramref name="target"/> for the workspace <paramref name="workspacePath"/>, whose
    /// projects <paramref name="chosen"/> were chosen to load (null: those its file names). It starts from the list in the target, when
    /// that is already a filter of the same solution, otherwise from the open filter, otherwise from every project of the solution. Of
    /// that list it changes only the C# projects whose load state was changed: a project unloaded since is taken out, and one loaded
    /// since is added. Everything else stays as it was: projects in other languages, projects that did not load, and entries the
    /// solution does not have.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="workspacePath"/> is a project opened on its own, which has no solution.</exception>
    public static string UpdateSolutionFilter(string workspacePath, IReadOnlyList<string>? chosen, string target)
    {
        var layout = ReadLayout(workspacePath);
        var solution = layout.SolutionPath ?? throw new ArgumentException("A project opened on its own has no solution to filter.", nameof(workspacePath));
        target = System.IO.Path.GetFullPath(target);
        var csharp = layout.Projects.Select(project => project.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var listed = FilterOfSolution(target, solution)
            ?? (IsSolutionFilter(layout.Path) ? ReadSolutionFilter(layout.Path).Projects : ReadSolutionEntries(solution));
        var references = ReadProjectReferences(csharp);
        HashSet<string> Loads(IEnumerable<string> roots) => ReferenceClosure(roots.Where(csharp.Contains), references).Where(csharp.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var before = Loads(listed.Select(project => project.Path));
        var roots = RootsOf(layout, chosen);
        var now = Loads(roots);
        var kept = listed.Where(project => !(before.Contains(project.Path) && !now.Contains(project.Path))).ToArray();
        // A project chosen since, unless one that is kept already brings it. The rest of what loads now comes with these.
        var brought = Loads(kept.Select(project => project.Path));
        var added = layout.Projects.Where(project => roots.Contains(project.Path, StringComparer.OrdinalIgnoreCase) && !brought.Contains(project.Path));
        return CreateSolutionFilter(solution, kept.Concat(added), System.IO.Path.GetDirectoryName(target));
    }

    /// <summary>What <paramref name="path"/> lists when it is a solution filter of <paramref name="solution"/> that can be read, otherwise null.</summary>
    private static IReadOnlyList<SolutionProject>? FilterOfSolution(string path, string solution)
    {
        if (!IsSolutionFilter(path) || !File.Exists(path)) return null;
        try { return ReadSolutionFilter(path) is var (pointsAt, projects) && string.Equals(pointsAt, solution, StringComparison.OrdinalIgnoreCase) ? projects : null; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    /// <summary>
    /// Writes a solution filter for <paramref name="projects"/> to a file of its own in the temporary folder and returns its path.
    /// MSBuild and the C# workspace take such a file in place of the solution. The caller deletes it when they are done.
    /// </summary>
    internal static string WriteTemporarySolutionFilter(string solutionPath, IEnumerable<SolutionProject> projects)
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WpfStudio", "SolutionFilters");
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, $"{System.IO.Path.GetFileNameWithoutExtension(solutionPath)}.{Guid.NewGuid():N}.slnf");
        File.WriteAllText(path, CreateSolutionFilter(solutionPath, projects), new UTF8Encoding(false));
        return path;
    }

    internal static void DeleteTemporary(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The project files that each of <paramref name="projects"/>, and each project reached from them, references. They are read
    /// from the project files as XML, which takes no MSBuild evaluation: a reference behind a condition counts, and one that an
    /// imported file adds is not seen. A project that cannot be read has none.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ReadProjectReferences(IEnumerable<string> projects, CancellationToken cancellationToken = default)
    {
        var references = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>(projects.Select(path => System.IO.Path.GetFullPath(path)));
        while (pending.TryDequeue(out var projectPath))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (references.ContainsKey(projectPath)) continue;
            var found = new List<string>();
            try
            {
                var directory = System.IO.Path.GetDirectoryName(projectPath)!;
                foreach (var reference in XDocument.Load(projectPath).Descendants().Where(element => element.Name.LocalName == "ProjectReference"))
                    // A path made of MSBuild properties or wildcards names no file until MSBuild has expanded it.
                    if (ProjectReferenceDependency((string?)reference.Attribute("Include"), directory)?.Path is { } referenced
                        && !found.Contains(referenced, StringComparer.OrdinalIgnoreCase) && File.Exists(referenced)) found.Add(referenced);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException) { }
            references[projectPath] = found;
            foreach (var referenced in found) pending.Enqueue(referenced);
        }
        return references;
    }

    /// <summary><paramref name="roots"/> and every project they reference, directly or through another, by <see cref="ReadProjectReferences"/>' map.</summary>
    public static IReadOnlySet<string> ReferenceClosure(IEnumerable<string> roots, IReadOnlyDictionary<string, IReadOnlyList<string>> references)
    {
        var closure = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(roots);
        while (pending.TryPop(out var project))
            if (closure.Add(project) && references.TryGetValue(project, out var referenced))
                foreach (var next in referenced) pending.Push(next);
        return closure;
    }

    /// <summary>
    /// The projects among <paramref name="roots"/> that need <paramref name="project"/> because they reference it, directly or
    /// through another: while one of them is loaded, so is it.
    /// </summary>
    public static IReadOnlyList<string> Dependents(string project, IEnumerable<string> roots, IReadOnlyDictionary<string, IReadOnlyList<string>> references) =>
        roots.Where(root => !string.Equals(root, project, StringComparison.OrdinalIgnoreCase) && ReferenceClosure([root], references).Contains(project)).ToArray();

    /// <summary>
    /// For every project that loads only because one of <paramref name="roots"/> references it, directly or through another, the
    /// roots that need it, in their order. A root that another root also needs is listed too. Each root's references are walked
    /// once, so a picker can call this on every click of a large solution.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> NeededBy(IEnumerable<string> roots, IReadOnlyDictionary<string, IReadOnlyList<string>> references)
    {
        var needed = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var project in ReferenceClosure([root], references))
                if (!string.Equals(project, root, StringComparison.OrdinalIgnoreCase))
                {
                    if (!needed.TryGetValue(project, out var by)) needed[project] = by = [];
                    by.Add(root);
                }
        return needed.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The project a file belongs to: the one that lists it, and of several that do (a linked or shared file) the one whose own
    /// folder holds it. A file no project lists, such as a new one or a note, goes to the project whose folder is nearest above it.
    /// </summary>
    public static WorkspaceProject? OwningProject(IEnumerable<WorkspaceProject> projects, string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        var all = projects as IReadOnlyCollection<WorkspaceProject> ?? projects.ToArray();
        // How deep the project's folder is when the file lies in it, otherwise -1.
        int Depth(WorkspaceProject project)
        {
            var folder = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetDirectoryName(project.ProjectPath) ?? "") + System.IO.Path.DirectorySeparatorChar;
            return filePath.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? folder.Length : -1;
        }
        var listing = all.Where(project => string.Equals(project.ProjectPath, filePath, StringComparison.OrdinalIgnoreCase)
            || project.Files.Any(file => string.Equals(file.Path, filePath, StringComparison.OrdinalIgnoreCase))).ToArray();
        return listing.Length > 0 ? listing.MaxBy(Depth) : all.Where(project => Depth(project) >= 0).MaxBy(Depth);
    }
}
