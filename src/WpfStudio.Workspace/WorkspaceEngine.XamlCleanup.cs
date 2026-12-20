using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    private const int CleanupFileCharacters = 2_000_000;
    private const long CleanupTotalCharacters = 256_000_000;

    /// <summary>
    /// Reads every XAML and C# file of the solution once and reports XAML nobody uses. Open buffers stand in for their files.
    /// Nothing is cached here: the request is on demand, and the caller keeps the result until a source file changes.
    /// </summary>
    public async Task<XamlCleanupResult> AnalyzeXamlCleanupAsync(XamlCleanupRequest request, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var gathered = await GatherXamlFilesAsync(request.Overlays, request.ProjectPath, true, cancellationToken).ConfigureAwait(false);
        if (gathered.Status is { } status) return new(request.Generation, false, [], 0, 0, clock.ElapsedMilliseconds, Status: status);
        var (projects, models, files, limits, scope) = (gathered.Projects, gathered.Models, gathered.Files, gathered.Limits, gathered.Scope);

        var code = new List<string>();
        int unreadCode = 0;
        foreach (var document in projects.Where(item => item.Project.Language == LanguageNames.CSharp).SelectMany(item => item.Project.Documents)
                     .Where(document => document.FilePath is { } path && !IsGenerated(path)).GroupBy(document => document.FilePath!, StringComparer.OrdinalIgnoreCase)
                     .Select(group => group.First()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                code.Add((await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString());
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                unreadCode++;
            }
        }
        if (unreadCode > 0) limits.Add(unreadCode == 1 ? "1 C# file could not be read" : $"{unreadCode} C# files could not be read");

        var input = new XamlCleanupInput(models, files, XamlCleanupSources.Read(code, cancellationToken), limits, scope, request.MaximumFindings);
        var (findings, truncated) = await Task.Run(() => XamlCleanupAnalyzer.Analyze(input, cancellationToken), cancellationToken).ConfigureAwait(false);
        var unread = files.Count(file => file.Text is null);
        if (unread > 0) limits.Insert(0, unread == 1 ? "1 XAML file could not be read" : $"{unread} XAML files could not be read");
        return new(request.Generation, true, findings, files.Length, models.Length, clock.ElapsedMilliseconds, truncated, limits);
    }

    /// <summary>The solution's XAML files as cleanup and the repeated-values search read them, or why they cannot be read.</summary>
    private sealed record GatheredXaml(List<(Project Project, string[] Xaml, ResourceInventory? Inventory)> Projects, XamlCleanupProject[] Models,
        XamlCleanupFile[] Files, List<string> Limits, string? Scope, string? Status = null);

    /// <summary>
    /// Reads every XAML file of the evaluated projects once, open buffers standing in for their files, with the projects that own each
    /// and the logical path pack URIs name it by. <paramref name="countLoose"/> also notes XAML in project folders no item includes.
    /// </summary>
    private async Task<GatheredXaml> GatherXamlFilesAsync(IReadOnlyList<XamlDocumentOverlay>? requestOverlays, string? projectPath, bool countLoose, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Solution solution;
        var limits = new List<string>();
        var projects = new List<(Project Project, string[] Xaml, ResourceInventory? Inventory)>();
        lock (_gate)
        {
            if (CurrentSolution is null) return new([], [], [], limits, null, "The language workspace is unavailable.");
            // The texts are a snapshot; the caller marks the result stale when a source file changes afterwards.
            solution = CurrentSolution;
            // A project with several target frameworks is one set of files.
            foreach (var group in solution.Projects.Where(project => project.FilePath is not null).GroupBy(project => project.FilePath!, StringComparer.OrdinalIgnoreCase))
            {
                var project = group.First();
                if (!_ownership.IsEvaluated(project.Id))
                {
                    limits.Add($"{project.Name} could not be evaluated, so its XAML is not included");
                    continue;
                }
                projects.Add((project, _ownership.Files[project.Id], _ownership.Resources.GetValueOrDefault(project.Id)));
            }
        }
        if (projects.Count == 0) return new([], [], [], limits, null, "No project of this solution could be evaluated.");
        string? scope = projectPath is null ? null : Path.GetFullPath(projectPath);
        if (scope is not null && !projects.Any(item => string.Equals(item.Project.FilePath, scope, StringComparison.OrdinalIgnoreCase)))
            return new([], [], [], limits, null, "The selected project is not part of the loaded solution.");

        var models = projects.Select(item => new XamlCleanupProject(item.Project.FilePath!, DisplayName(item.Project), item.Project.AssemblyName,
            item.Inventory?.IsExecutable ?? item.Project.CompilationOptions?.OutputKind is OutputKind.ConsoleApplication or OutputKind.WindowsApplication,
            item.Project.ProjectReferences.Select(reference => solution.GetProject(reference.ProjectId)?.FilePath).OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray())).ToArray();
        if (countLoose)
            foreach (var item in projects.Where(item => item.Project.Language != LanguageNames.CSharp))
                limits.Add($"{item.Project.Name} is not a C# project, so its code is not searched for keys and names");

        // Which projects own each XAML file, and the logical path and item type its project evaluated for it.
        var owners = new Dictionary<string, (List<string> Projects, string? ResourcePath, string Kind)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (project, xaml, inventory) in projects)
        {
            var evaluated = inventory?.Items.GroupBy(item => Path.GetFullPath(item.Path), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase) ?? [];
            foreach (var path in xaml)
            {
                evaluated.TryGetValue(path, out var resource);
                if (owners.TryGetValue(path, out var known))
                {
                    known.Projects.Add(project.FilePath!);
                    continue;
                }
                owners[path] = ([project.FilePath!], resource?.ResourcePath, resource?.Kind ?? "None");
            }
        }

        // XAML in a project folder that no item includes (loaded by XamlReader from an embedded resource or a path) is never read,
        // so whatever it uses is not seen and nothing may be called certainly unused.
        int loose = countLoose ? LooseXaml(projects.Select(item => Path.GetDirectoryName(item.Project.FilePath!)!), owners.Keys, cancellationToken) : 0;
        if (loose > 0) limits.Add(loose == 1 ? "1 XAML file in a project folder belongs to no project item, so what it uses is not seen"
            : $"{loose} XAML files in project folders belong to no project item, so what they use is not seen");

        var overlays = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var overlay in requestOverlays ?? []) overlays[Path.GetFullPath(overlay.Path)] = overlay.Text;
        var texts = new ConcurrentDictionary<string, DiskText>(StringComparer.OrdinalIgnoreCase);
        long characters = 0;
        await Parallel.ForEachAsync(owners.Keys, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken }, async (path, token) =>
        {
            DiskText read = overlays.TryGetValue(path, out var open) ? new(open, "Read")
                : await ReadBoundedTextAsync(path, CleanupFileCharacters, token).ConfigureAwait(false);
            if (read.Text is { } text && Interlocked.Add(ref characters, text.Length) > CleanupTotalCharacters)
                read = new(null, "TooLarge", "The solution's XAML exceeds the cleanup text budget.");
            texts[path] = read;
        }).ConfigureAwait(false);
        var files = owners.Select(owner => new XamlCleanupFile(owner.Key, texts[owner.Key].Text, owner.Value.Projects, owner.Value.ResourcePath,
            owner.Value.Kind, texts[owner.Key].Status)).OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(projects, models, files, limits, scope);

        static int LooseXaml(IEnumerable<string> folders, ICollection<string> owned, CancellationToken token)
        {
            var loose = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
            foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var path in Directory.EnumerateFiles(folder, "*.xaml", options))
                {
                    token.ThrowIfCancellationRequested();
                    var parts = Path.GetRelativePath(folder, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    // Build output holds copies and generated files, not sources.
                    if (parts.Any(part => part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase) || part.StartsWith('.'))) continue;
                    var full = Path.GetFullPath(path);
                    if (!owned.Contains(full)) loose.Add(full);
                }
            }
            return loose.Count;
        }

        static string DisplayName(Project project)
        {
            // Roslyn names each target framework's context "Name(net8.0)".
            int framework = project.Name.LastIndexOf('(');
            return framework > 0 && project.Name.EndsWith(')') ? project.Name[..framework] : project.Name;
        }
    }
}
