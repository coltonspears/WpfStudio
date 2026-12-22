using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects.Dependencies;

namespace WpfStudio.Workspace;

// Which references a project really uses, for Tools > Project dependencies. The compiler answers for C#: it lists the references
// its code needed once every method body is bound. XAML is not compiled here, so its files are read for the assemblies and XAML
// namespaces they name. Nothing is kept: the question is asked on demand, one project at a time, and compiles the project.
public sealed partial class WorkspaceEngine
{
    private const int DependencyXamlCharacters = 4_000_000;

    public async Task<ProjectDependencyUseResult> GetProjectDependencyUseAsync(ProjectDependencyUseRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var path = Path.GetFullPath(request.ProjectPath);
        Solution solution;
        Project[] projects;
        string[]? xamlFiles;
        lock (_gate)
        {
            if (CurrentSolution is null) return new([], "The language service has no solution loaded.");
            // Project files changed since this model was saved; its references may be the old ones. A refresh follows.
            if (_lifetime.IsModelOutOfDate) return new([], "The project model is being refreshed. Try again in a moment.");
            solution = CurrentSolution;
            projects = solution.Projects.Where(project => string.Equals(project.FilePath, path, StringComparison.OrdinalIgnoreCase)).ToArray();
            // What the project was evaluated with at load: right for a project with one framework. A project with several was
            // evaluated once for all of them, so XAML that a condition on the framework includes may be missing; see XamlFilesOfAsync.
            xamlFiles = projects.Select(project => _ownership.IsEvaluated(project.Id) ? _ownership.Files[project.Id] : null).FirstOrDefault(files => files is not null);
        }
        if (projects.Length == 0) return new([], "The language service did not load this project.");

        // One scan per framework, read the first time the compiler leaves a reference unused.
        var scans = new Dictionary<string, (DependencyXamlScan? Scan, string? Problem, int Count)>(StringComparer.OrdinalIgnoreCase);
        var compilations = new List<ProjectDependencyCompilationUse>();
        foreach (var project in projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var framework = FrameworkOf(project);
            if (project.Language != LanguageNames.CSharp || await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is not { } compilation)
            {
                compilations.Add(new(path, framework, project.Language, 0, null, []));
                continue;
            }
            var errors = compilation.GetDiagnostics(cancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length > 0)
            {
                compilations.Add(new(path, framework, project.Language, errors.Length, $"{errors[0].Id}: {errors[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture)}", []));
                continue;
            }
            var used = compilation.GetUsedAssemblyReferences(cancellationToken).ToHashSet();
            // A project reference reaches the compiler as that project's compilation; its assembly name says which project it is.
            var projectFiles = project.ProjectReferences.Select(reference => solution.GetProject(reference.ProjectId)).OfType<Project>()
                .Where(referenced => referenced.FilePath is not null).GroupBy(referenced => referenced.AssemblyName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().FilePath!, StringComparer.OrdinalIgnoreCase);
            var references = new List<ProjectDependencyReferenceUse>();
            (DependencyXamlScan? Scan, string? Problem, int Count) xaml = (null, null, 0);
            bool scanned = false;
            foreach (var reference in compilation.References)
            {
                var assembly = compilation.GetAssemblyOrModuleSymbol(reference) as IAssemblySymbol;
                var file = (reference as PortableExecutableReference)?.FilePath;
                var name = assembly?.Identity.Name ?? (file is null ? "" : Path.GetFileNameWithoutExtension(file));
                string? owner = reference is CompilationReference && projectFiles.TryGetValue(name, out var referenced) ? referenced : null;
                if (file is null && owner is null) continue;
                bool isUsed = used.Contains(reference), inXaml = false;
                if (!isUsed)
                {
                    // Read only when the compiler leaves something unused, which is when the XAML can change the answer.
                    if (!scanned)
                    {
                        var key = projects.Length > 1 ? framework ?? "" : "";
                        if (!scans.TryGetValue(key, out xaml))
                        {
                            var (files, problem) = await XamlFilesOfAsync(path, projects.Length > 1 ? framework : null, xamlFiles, request.Configuration, cancellationToken).ConfigureAwait(false);
                            xaml = problem is not null ? (null, problem, 0) : await ScanXamlAsync(files, request.Overlays, cancellationToken).ConfigureAwait(false);
                            scans[key] = xaml;
                        }
                        scanned = true;
                    }
                    inXaml = xaml.Scan?.Mentions(name, assembly is null ? [] : XmlnsDefinitions(assembly)) == true;
                }
                references.Add(new(file, owner, name, isUsed, inXaml));
            }
            compilations.Add(new(path, framework, project.Language, 0, null, references, xaml.Count, xaml.Problem));
        }
        return new(compilations);
    }

    /// <summary>
    /// The XAML files of one compilation. A project with several frameworks was evaluated once at load, without a framework (or
    /// with the one the workspace was loaded for), so a file that a condition on the framework includes may be missing from that
    /// list. Each framework is evaluated here instead, on demand; when that fails, the reason leaves its references open.
    /// </summary>
    private static async Task<(string[]? Files, string? Problem)> XamlFilesOfAsync(string projectPath, string? framework, string[]? loaded, string? configuration, CancellationToken cancellationToken)
    {
        if (framework is null) return (loaded, null);
        try
        {
            var evaluated = await ProjectDiscovery.EvaluateAsync(projectPath, configuration ?? "Debug", framework, cancellationToken).ConfigureAwait(false);
            return (evaluated.Files.Where(file => !file.IsGenerated && !IsGenerated(file.Path) && file.Path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                .Select(file => Path.GetFullPath(file.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (null, $"The project's XAML files for {framework} could not be listed, so XAML that only {framework} includes is not known.");
        }
    }

    /// <summary>The framework of one of a multi-target project's compilations, which MSBuild names <c>App(net8.0)</c>; null for a project with one framework.</summary>
    private static string? FrameworkOf(Project project) =>
        project.Name.EndsWith(')') && project.Name.LastIndexOf('(') is var open and > 0 ? project.Name[(open + 1)..^1] : null;

    /// <summary>The XAML namespace URIs an assembly maps its types to, as XAML files declare them with xmlns.</summary>
    private static IEnumerable<string> XmlnsDefinitions(IAssemblySymbol assembly) => assembly.GetAttributes()
        .Where(attribute => attribute.AttributeClass?.Name == "XmlnsDefinitionAttribute" && attribute.ConstructorArguments.Length > 0)
        .Select(attribute => attribute.ConstructorArguments[0].Value as string).OfType<string>();

    /// <summary>
    /// What the project's XAML names, read once for all its compilations. Open documents stand in for their files. Null with the
    /// reason when its XAML is unknown or a file could not be read, since then no reference can be called unused.
    /// </summary>
    private static async Task<(DependencyXamlScan? Scan, string? Problem, int Count)> ScanXamlAsync(string[]? files, IReadOnlyList<XamlDocumentOverlay>? overlays, CancellationToken cancellationToken)
    {
        if (files is null) return (null, "MSBuild could not evaluate the project, so its XAML files are not known.", 0);
        var open = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var overlay in overlays ?? []) open[Path.GetFullPath(overlay.Path)] = overlay.Text;
        var scan = new DependencyXamlScan();
        foreach (var file in files)
        {
            if (open.TryGetValue(file, out var text))
            {
                scan.Add(text);
                continue;
            }
            var read = await ReadBoundedTextAsync(file, DependencyXamlCharacters, cancellationToken).ConfigureAwait(false);
            // A file deleted since the project was evaluated names nothing.
            if (read.State == "Missing") continue;
            if (read.Text is null) return (null, $"{Path.GetFileName(file)}: {read.Status}", files.Length);
            scan.Add(read.Text);
        }
        return (scan, null, files.Length);
    }
}
