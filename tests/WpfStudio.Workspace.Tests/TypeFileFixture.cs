using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Core.Documents;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// A small in-memory solution for the type-file refactorings: projects with a project file path under a temporary folder (which
/// only exists when a test writes into it), documents at real-looking paths, and the platform's assemblies as references.
/// </summary>
internal sealed class TypeFileFixture : IDisposable
{
    private static readonly IReadOnlyList<MetadataReference> Platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "WpfStudio-TypeFiles-" + Guid.NewGuid().ToString("N"));
    public AdhocWorkspace Workspace { get; } = new();
    public Solution Solution => Workspace.CurrentSolution;

    public ProjectId Project(string name, string? rootNamespace = null, string? assemblyName = null, params ProjectId[] references)
    {
        var id = ProjectId.CreateNewId();
        Workspace.AddProject(ProjectInfo.Create(id, VersionStamp.Create(), name, assemblyName ?? name, LanguageNames.CSharp, ProjectFile(name),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Parse, preprocessorSymbols: ["DEBUG"]),
            metadataReferences: Platform, projectReferences: references.Select(reference => new ProjectReference(reference))).WithDefaultNamespace(rootNamespace));
        return id;
    }

    public string ProjectFile(string name) => Path.Combine(Root, name, name + ".csproj");

    /// <summary>The full path of a file of a project, from a path relative to the project's folder written with slashes.</summary>
    public string PathOf(ProjectId project, string relative) =>
        Path.GetFullPath(Path.Combine(Root, Solution.GetProject(project)!.Name, relative.Replace('/', Path.DirectorySeparatorChar)));

    public Document File(ProjectId project, string relative, string text)
    {
        var path = PathOf(project, relative);
        return Workspace.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(project), Path.GetFileName(path),
            loader: TextLoader.From(TextAndVersion.Create(SourceText.From(text), VersionStamp.Create(), path)), filePath: path));
    }

    /// <summary>Writes a real file, for what the refactorings read from disk such as a project file.</summary>
    public void Disk(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
    }

    /// <summary>The solution with the planned texts in place of the documents, and new documents added.</summary>
    public Solution With(IReadOnlyDictionary<string, string> texts)
    {
        var solution = Solution;
        foreach (var (path, text) in texts)
        {
            var ids = solution.GetDocumentIdsWithFilePath(path);
            if (ids.Length > 0)
            {
                foreach (var id in ids) solution = solution.WithDocumentText(id, SourceText.From(text));
                continue;
            }
            if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;
            var owner = solution.Projects.First(project => path.StartsWith(Path.GetDirectoryName(project.FilePath!)! + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            solution = solution.AddDocument(DocumentId.CreateNewId(owner.Id), Path.GetFileName(path), SourceText.From(text), filePath: path);
        }
        return solution;
    }

    /// <summary>The compiler errors of every project, as "File: message" lines.</summary>
    public static async Task<IReadOnlyList<string>> ErrorsAsync(Solution solution)
    {
        var errors = new List<string>();
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync();
            errors.AddRange(compilation!.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => $"{Path.GetFileName(diagnostic.Location.SourceTree?.FilePath)}: {diagnostic.Id} {diagnostic.GetMessage()}"));
        }
        return errors;
    }

    public static string Apply(string text, IReadOnlyList<WpfStudio.Contracts.TextEdit> edits) => WorkspaceEditTransaction.ApplyTextEdits(text, edits);

    public void Dispose()
    {
        Workspace.Dispose();
        if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
    }
}
