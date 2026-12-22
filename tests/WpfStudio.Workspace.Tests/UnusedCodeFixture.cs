using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// An in-memory solution for Find unused code: projects with C# and XAML, project references, and test projects (by name). XAML uses
/// are read with the same XAML services the worker uses, against WPF's reference assemblies.
/// </summary>
internal sealed class UnusedCodeFixture
{
    public static readonly string Root = Path.Combine(Path.GetTempPath(), "WpfStudio.UnusedCode");
    private static readonly Lazy<MetadataReference[]> References = new(CreateReferences);
    private readonly List<(string Name, OutputKind Kind, string[] References)> _projects = [];
    private readonly List<(string Project, string File, string Text)> _code = [], _xaml = [];

    public UnusedCodeFixture Project(string name, OutputKind kind = OutputKind.DynamicallyLinkedLibrary, params string[] references)
    {
        _projects.Add((name, kind, references));
        return this;
    }

    /// <summary>C# in <paramref name="project"/>; a project not declared yet is added as a console application.</summary>
    public UnusedCodeFixture Code(string text, string file = "Code.cs", string project = "App")
    {
        Ensure(project);
        _code.Add((project, file, text));
        return this;
    }

    /// <summary>Text for <see cref="Xaml"/> that stands for a XAML file that could not be read.</summary>
    public const string Unreadable = "\0unreadable";

    public UnusedCodeFixture Xaml(string text, string file = "View.xaml", string project = "App")
    {
        Ensure(project);
        _xaml.Add((project, file, text));
        return this;
    }

    private void Ensure(string project)
    {
        if (!_projects.Any(item => item.Name == project)) Project(project, OutputKind.ConsoleApplication);
    }

    public static string PathOf(string project, string file) => Path.Combine(Root, project, file);

    public Solution Build()
    {
        var workspace = new AdhocWorkspace();
        var ids = _projects.ToDictionary(project => project.Name, _ => ProjectId.CreateNewId());
        var solution = workspace.CurrentSolution;
        foreach (var (name, kind, references) in _projects)
        {
            solution = solution.AddProject(ProjectInfo.Create(ids[name], VersionStamp.Create(), name, name, LanguageNames.CSharp,
                filePath: PathOf(name, name + ".csproj"),
                parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
                compilationOptions: new CSharpCompilationOptions(kind, nullableContextOptions: NullableContextOptions.Enable),
                metadataReferences: References.Value,
                projectReferences: references.Select(reference => new ProjectReference(ids[reference]))));
        }
        foreach (var (project, file, text) in _code)
        {
            // A rooted path can be given to more than one project, as a linked file is.
            var path = Path.IsPathRooted(file) ? file : PathOf(project, file);
            solution = solution.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(ids[project]), Path.GetFileName(file),
                loader: TextLoader.From(TextAndVersion.Create(SourceText.From(text), VersionStamp.Create(), path)), filePath: path));
        }
        return solution;
    }

    public static bool IsTest(Project project) => project.Name.EndsWith("Tests", StringComparison.Ordinal);

    public async Task<UnusedCodeAnalysis> FindAsync(UnusedCodeSettings? settings = null, string? project = null, string? file = null,
        IReadOnlyList<string>? xamlLimits = null, int maximum = 5000, CancellationToken token = default, Solution? solution = null)
    {
        solution ??= Build();
        var xaml = new List<UnusedCodeXamlFile>();
        foreach (var (owner, path, text) in _xaml)
        {
            var context = solution.Projects.Single(item => item.Name == owner);
            if (text == Unreadable)
            {
                xaml.Add(new(context.Id, PathOf(owner, path), null, []));
                continue;
            }
            var compilation = (await context.GetCompilationAsync(token))!;
            var bindings = new XamlLanguageService().GetSymbolOccurrences(text, compilation, token);
            var events = new XamlEventService().GetSymbolOccurrences(text, compilation, token);
            xaml.Add(new(context.Id, PathOf(owner, path), text, [.. bindings.Occurrences, .. events.Occurrences]));
        }
        var projects = solution.Projects.Where(item => project is null || item.Name == project).Select(item => item.Id).ToArray();
        return await UnusedCodeFinder.FindAsync(new(solution, projects, file is null ? null : PathOf(project ?? "App", file), settings ?? new(),
            xaml, xamlLimits ?? [], maximum, IsTest, Parallelism: 2), token);
    }

    /// <summary>A session over every project, as the language worker opens for a search sent project by project.</summary>
    public (UnusedCodeFinder.UnusedCodeSession Session, Solution Solution) Session(UnusedCodeSettings? settings = null)
    {
        var solution = Build();
        return (new(new(solution, [.. solution.Projects.Select(item => item.Id)], null, settings ?? new(), [], [], 5000, IsTest, Parallelism: 2)), solution);
    }

    private static MetadataReference[] CreateReferences()
    {
        string[] wpf = Directory.GetFiles(WindowsDesktopReferences.Directory(), "*.dll");
        var names = wpf.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => !names.Contains(Path.GetFileName(path))).Concat(wpf).Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)).ToArray();
    }
}

internal static class UnusedCodeAssertions
{
    public static UnusedCodeFinding Single(this UnusedCodeAnalysis analysis, string name) => Assert.Single(analysis.Findings, finding => finding.Name == name);

    public static void Lacks(this UnusedCodeAnalysis analysis, params string[] names)
    {
        foreach (var name in names) Assert.DoesNotContain(analysis.Findings, finding => finding.Name == name);
    }

    public static void Unused(this UnusedCodeAnalysis analysis, string name, string reason = "Nothing refers to it")
    {
        var finding = analysis.Single(name);
        Assert.Equal((UnusedCodeGroups.Unused, reason), (finding.Group, finding.Reason));
    }

    public static UnusedCodeFinding Probably(this UnusedCodeAnalysis analysis, string name)
    {
        var finding = analysis.Single(name);
        Assert.Equal(UnusedCodeGroups.Probably, finding.Group);
        return finding;
    }
}
