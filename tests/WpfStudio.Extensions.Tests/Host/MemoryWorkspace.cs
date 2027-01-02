using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Ide.Building;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// A window with a solution of two projects, without a window.
/// </summary>
/// <param name="folder">Where the files are.</param>
/// <param name="messenger">Tells what happens.</param>
internal sealed class MemoryWorkspace(string folder, IMessenger messenger) : IIdeWorkspace, IIdeDocuments, IIdeBuild, IIdeProblems
{
    private readonly List<IIdeDocument> _open = [];

    public IdeSolution? Solution { get; private set; }

    public string Configuration { get; private set; } = "Debug";

    public IReadOnlyList<string> Configurations => ["Debug", "Release"];

    public string? StartupProject { get; private set; }

    public string? SelectedPath { get; set; }

    IReadOnlyList<IIdeDocument> IIdeDocuments.Open => _open;

    public IIdeDocument? Active { get; private set; }

    public bool IsBuilding { get; private set; }

    public Dictionary<string, IReadOnlyList<IdeProblem>> Found { get; } = [];

    public IReadOnlyList<IdeProblem> All => [.. Found.Values.SelectMany(problems => problems)];

    public List<string> Calls { get; } = [];

    /// <summary>
    /// The projects that were added.
    /// </summary>
    public List<string> Added { get; } = [];

    private IdeProject Project => Solution?.Projects[0] ?? throw new InvalidOperationException("No solution is open.");

    /// <summary>
    /// The path of a file of the solution.
    /// </summary>
    /// <param name="parts">The folders and the name.</param>
    public string PathOf(params string[] parts) => Path.Combine([folder, .. parts]);

    /// <summary>
    /// Shows a solution: a program with the given files, and an empty library.
    /// </summary>
    /// <param name="files">The files of the program.</param>
    public void Show(params string[] files)
    {
        Directory.CreateDirectory(PathOf("App"));
        foreach (var file in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf("App", file)) ?? folder);
            if (!File.Exists(PathOf("App", file)))
            {
                File.WriteAllText(PathOf("App", file), $"// {file}\r\nclass Sample\r\n{{\r\n}}\r\n");
            }
        }

        File.WriteAllText(PathOf("App", "App.csproj"), "<Project><PropertyGroup><Nullable>enable</Nullable><RootNamespace>Own</RootNamespace><Product Condition=\"1\">No</Product></PropertyGroup></Project>");
        File.WriteAllText(PathOf("Sample.sln"), "Project(\"{9A19103F-16F7-4668-BE54-9A1E7A4F7556}\") = \"App\", \"App\\App.csproj\", \"{11111111-2222-3333-4444-555555555555}\"\r\nEndProject\r\n");
        var app = new IdeProject(PathOf("App", "App.csproj"), "App")
        {
            IsExecutable = true,
            TargetFramework = "net10.0",
            OutputFile = PathOf("App", "bin", "Debug", "net10.0", "App.dll"),
            Files = [.. files.Select(file => new IdeFile(PathOf("App", file), file, "Compile"))]
        };
        var before = Solution;
        Solution = new IdeSolution(PathOf("Sample.sln"), [app, new IdeProject(PathOf("Library", "Library.csproj"), "Library")]);
        StartupProject = app.Path;
        messenger.Send(new SolutionChangedMessage(before, Solution));
    }

    public Task OpenAsync(string path)
    {
        Calls.Add($"open {Path.GetFileName(path)}");

        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        var before = Solution;
        Solution = null;
        messenger.Send(new SolutionChangedMessage(before, After: null));

        return Task.CompletedTask;
    }

    public void Start(string project) => StartupProject = project;

    public void Configure(string configuration) => Configuration = configuration;

    public Task AddProjectsAsync(IReadOnlyList<string> projects)
    {
        Added.AddRange(projects);
        var before = Solution;
        Solution = before is null ? null : before with { Projects = [.. before.Projects, .. projects.Select(project => new IdeProject(project, Path.GetFileNameWithoutExtension(project)))] };
        messenger.Send(new SolutionChangedMessage(before, Solution));

        return Task.CompletedTask;
    }

    public Task<bool> AddFilesAsync(string project, IReadOnlyList<string> files)
    {
        if (!project.Equals(Project.Path, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(true);
        }

        Show([.. Project.Files.Select(file => file.LogicalPath), .. files.Select(file => Path.GetRelativePath(PathOf("App"), file))]);

        return Task.FromResult(true);
    }

    public Task RemoveFilesAsync(string project, IReadOnlyList<string> files)
    {
        Show([.. Project.Files.Where(file => !files.Contains(file.Path)).Select(file => file.LogicalPath)]);

        return Task.CompletedTask;
    }

    public void Refresh() => Calls.Add("refresh");

    public IIdeDocument? Find(string path) => _open.Find(document => document.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    async Task<IIdeDocument?> IIdeDocuments.OpenAsync(string path)
    {
        // As in the window, something has to go through the queue of the UI thread before the file is open.
        await Task.Yield();
        var document = Find(path);
        if (document is null)
        {
            document = new MemoryDocument(path, File.ReadAllText(path));
            _open.Add(document);
            messenger.Send(new DocumentChangedMessage(document, DocumentChange.Opened));
        }

        if (!ReferenceEquals(Active, document))
        {
            Active = document;
            messenger.Send(new DocumentChangedMessage(document, DocumentChange.Activated));
        }

        return document;
    }

    public Task<IIdeDocument?> PreviewAsync(string path)
    {
        Calls.Add($"preview {Path.GetFileName(path)}");

        return ((IIdeDocuments)this).OpenAsync(path);
    }

    public async Task<bool> SaveAsync(IIdeDocument document)
    {
        messenger.Send(new DocumentChangedMessage(document, DocumentChange.Saving));
        await File.WriteAllTextAsync(document.Path, document.Text);
        if (document is MemoryDocument memory)
        {
            memory.IsDirty = false;
        }

        messenger.Send(new DocumentChangedMessage(document, DocumentChange.Saved));

        return true;
    }

    public Task<bool> CloseAsync(IIdeDocument document, UnsavedText unsaved)
    {
        Shut(document);

        return Task.FromResult(true);
    }

    /// <summary>
    /// Shows a document that the test has made.
    /// </summary>
    /// <param name="document">The document.</param>
    public void Open(IIdeDocument document)
    {
        _open.Add(document);
        Active = document;
        messenger.Send(new DocumentChangedMessage(document, DocumentChange.Opened));
    }

    /// <summary>
    /// Closes a document at once.
    /// </summary>
    /// <param name="document">The document.</param>
    public void Shut(IIdeDocument document)
    {
        _open.Remove(document);
        Active = _open.LastOrDefault();
        messenger.Send(new DocumentChangedMessage(document, DocumentChange.Closed));
    }

    /// <summary>
    /// Tells that the text of a file has changed.
    /// </summary>
    public void Change(IIdeDocument document) => messenger.Send(new DocumentChangedMessage(document, DocumentChange.Edited));

    public Task CompareAsync(string left, string right, string title) => Task.CompletedTask;

    public async Task<bool> RunAsync(BuildAction action, string? project = null)
    {
        IsBuilding = true;
        messenger.Send(new BuildStartedMessage(action, project));
        await Task.Yield();
        IsBuilding = false;
        messenger.Send(new BuildEndedMessage(action, project, BuildResultKind.Succeeded));

        return true;
    }

    public void Cancel() => Calls.Add("cancel");

    public void Set(string source, IReadOnlyList<IdeProblem> problems) => Found[source] = problems;

    void IIdeProblems.Show() => Calls.Add("problems");

    public Task GoToAsync(IdeProblem problem)
    {
        Calls.Add($"go to {problem.Line}");

        return Task.CompletedTask;
    }
}
