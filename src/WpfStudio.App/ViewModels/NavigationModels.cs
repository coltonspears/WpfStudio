using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.Features.Documents;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.App.ViewModels;

public enum ExplorerNodeKind { File, Folder, Solution, SolutionFolder, Project, Dependencies, DependencyGroup, Dependency }

public sealed partial class ExplorerNode : ObservableObject
{
    private Func<IEnumerable<ExplorerNode>>? _load;
    private readonly string? _iconKind;
    public ExplorerNode(string name, string path, bool isFolder, Func<IEnumerable<ExplorerNode>>? load = null, string? projectPath = null)
        : this(name, path, isFolder ? ExplorerNodeKind.Folder : ExplorerNodeKind.File, load, projectPath) { }
    public ExplorerNode(string name, string path, ExplorerNodeKind kind, Func<IEnumerable<ExplorerNode>>? load = null, string? projectPath = null, string? detail = null, ProjectDependency? dependency = null, string? iconKind = null)
    {
        Name = name; Path = path; Kind = kind; _load = load; ProjectPath = projectPath; Detail = detail ?? ""; Dependency = dependency; _iconKind = iconKind ?? dependency?.Kind;
        if (load != null) Children.Add(new ExplorerNode("Loading…", "", false));
    }
    public string Name { get; }
    public string Path { get; }
    public string? ProjectPath { get; }
    public ExplorerNodeKind Kind { get; }
    /// <summary>Muted text after the name, such as a package version.</summary>
    public string Detail { get; }
    public ProjectDependency? Dependency { get; }
    /// <summary>A project of the solution that is not loaded: shown greyed, without children, so that it can be loaded again.</summary>
    public bool IsUnloaded { get; private init; }
    /// <summary>A project the user keeps at the top of the tree, marked with a pin.</summary>
    public bool IsPinned { get; internal set; }
    public bool IsLoadedProject => Kind == ExplorerNodeKind.Project && !IsUnloaded;
    public bool IsSolution => Kind == ExplorerNodeKind.Solution;
    /// <summary>The name for a menu header, where a single underscore would mark the access key instead of showing.</summary>
    public string MenuName => Name.Replace("_", "__", StringComparison.Ordinal);
    public bool IsFolder => Kind is not (ExplorerNodeKind.File or ExplorerNodeKind.Dependency);
    /// <summary>Solutions and loaded projects can be built, rebuilt, cleaned and restored from their context menu.</summary>
    public bool CanBuild => Kind is ExplorerNodeKind.Solution || IsLoadedProject;
    /// <summary>The node stands for a file or a package of its own; the others only hold nodes and expand.</summary>
    public bool CanOpen => !IsFolder;
    public string ToolTip => Path.Length > 0 ? Path : Detail.Length > 0 ? $"{Name} {Detail}" : Name;
    public string IconKind => _iconKind ?? Kind switch
    {
        ExplorerNodeKind.Solution => "Solution",
        ExplorerNodeKind.Dependencies => "Dependencies",
        ExplorerNodeKind.Project => "Project",
        _ => IsFolder ? "Folder" : FileTypes.For(Path).Icon
    };
    /// <summary>Identifies the same node in a rebuilt tree, so a reload keeps what was expanded and selected.</summary>
    public string Key => Kind switch
    {
        ExplorerNodeKind.Project => $"{Kind}|{Path}", // MSBuild may name a project otherwise than its file.
        ExplorerNodeKind.SolutionFolder => $"{Kind}|{_solutionFolder}", // Two folders can hold one of the same name.
        _ => $"{Kind}|{ProjectPath}|{Path}|{Name}"
    };
    public ObservableCollection<ExplorerNode> Children { get; } = [];
    [ObservableProperty] public partial bool IsExpanded { get; set; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
    /// <summary>One of several that are selected at once.</summary>
    [ObservableProperty] public partial bool IsMarked { get; set; }
    partial void OnIsExpandedChanged(bool value)
    {
        if (!value || _load == null) return;
        var factory = _load; _load = null;
        Children.Clear(); foreach (var item in factory()) Children.Add(item);
    }

    /// <param name="solutionPath">The workspace file: the solution, or a solution filter, which a build of the node builds.</param>
    /// <param name="name">The solution the node is named after, when it is not <paramref name="solutionPath"/>, such as the one a filter points at.</param>
    /// <param name="detail">Says how many of the solution's projects are loaded, in place of the count of <paramref name="projects"/>.</param>
    /// <param name="folders">The solution folder of each project that is in one, by project path; the projects are put under them.</param>
    public static ExplorerNode ForSolution(string solutionPath, IReadOnlyList<ExplorerNode> projects, string? name = null, string? detail = null,
        IReadOnlyDictionary<string, string>? folders = null)
    {
        var children = InSolutionFolders(projects, folders);
        var node = new ExplorerNode($"Solution '{System.IO.Path.GetFileNameWithoutExtension(name ?? solutionPath)}'", solutionPath, ExplorerNodeKind.Solution,
            () => children, detail: detail ?? (projects.Count == 1 ? "1 project" : $"{projects.Count} projects"));
        node.IsExpanded = true;
        return node;
    }

    /// <summary>A project of the solution that is not loaded: no files or dependencies are known for it.</summary>
    public static ExplorerNode ForUnloadedProject(string projectPath) =>
        new(System.IO.Path.GetFileNameWithoutExtension(projectPath), projectPath, ExplorerNodeKind.Project, projectPath: projectPath, detail: "not loaded") { IsUnloaded = true };

    public static ExplorerNode ForProject(WorkspaceProject project, bool nestRelated = true) => ForProject(project, NestingFor(nestRelated));

    /// <summary>The project's node; its files are listed, and nested as <paramref name="nesting"/> says, when it is first expanded.</summary>
    public static ExplorerNode ForProject(WorkspaceProject project, FileNestingMode nesting)
    {
        var files = project.Files.Where(f => !f.IsGenerated).Select(f => f.Path).Append(project.ProjectPath).ToArray();
        var (name, framework) = ProjectNames.Shown(project);
        return new(name, project.ProjectPath, ExplorerNodeKind.Project, () =>
        {
            var children = FromFiles(System.IO.Path.GetDirectoryName(project.ProjectPath)!, files, project.ProjectPath, nesting, LinksOf(project, nesting));
            return project.Dependencies is { Count: > 0 } dependencies ? children.Prepend(ForDependencies(project, dependencies)) : children;
        }, project.ProjectPath, detail: framework);
    }

    /// <summary>
    /// The project with only the files and dependencies whose name contains <paramref name="filter"/>, or null when nothing matches.
    /// A filter with a path separator matches the path relative to the project folder instead.
    /// </summary>
    public static ExplorerNode? ForFilteredProject(WorkspaceProject project, string filter, bool nestRelated = true) => ForFilteredProject(project, filter, NestingFor(nestRelated));

    /// <inheritdoc cref="ForFilteredProject(WorkspaceProject, string, bool)"/>
    /// <remarks>A match nested under a file that does not match is shown under it all the same, so it is found where it lives.</remarks>
    public static ExplorerNode? ForFilteredProject(WorkspaceProject project, string filter, FileNestingMode nesting)
    {
        var root = System.IO.Path.GetDirectoryName(project.ProjectPath)!;
        var byPath = filter.Contains('/') || filter.Contains('\\');
        var needle = byPath ? filter.Replace('/', System.IO.Path.DirectorySeparatorChar).Replace('\\', System.IO.Path.DirectorySeparatorChar) : filter;
        bool Matches(string path) => (byPath ? System.IO.Path.GetRelativePath(root, path) : System.IO.Path.GetFileName(path)).Contains(needle, StringComparison.OrdinalIgnoreCase);
        var all = project.Files.Where(f => !f.IsGenerated).Select(f => f.Path).Append(project.ProjectPath).ToArray();
        var files = all.Where(Matches).ToArray();
        ProjectDependency[] dependencies = byPath ? [] : (project.Dependencies ?? []).Where(d => d.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (files.Length == 0 && dependencies.Length == 0) return null;
        var links = LinksOf(project, nesting);
        var shown = WithNestingParents(files, all, nesting, links);
        var (name, framework) = ProjectNames.Shown(project);
        var matches = files.Length == 1 ? "1 match" : $"{files.Length} matches";
        return new(name, project.ProjectPath, ExplorerNodeKind.Project, () =>
        {
            var children = FromFiles(root, shown, project.ProjectPath, nesting, links);
            return dependencies.Length > 0 ? children.Prepend(ForDependencies(project, dependencies)) : children;
        }, project.ProjectPath, detail: framework is null ? matches : $"{framework} · {matches}");
    }

    /// <summary>
    /// A project in a filtered tree with no match among its own files. It is there for what extensions found below it.
    /// </summary>
    public static ExplorerNode ForProjectWithoutMatches(WorkspaceProject project)
    {
        var (name, framework) = ProjectNames.Shown(project);

        return new ExplorerNode(name, project.ProjectPath, ExplorerNodeKind.Project, projectPath: project.ProjectPath, detail: framework)
        {
            IsExpanded = true
        };
    }

    /// <summary>Expands every node that has children, loading them, so a filtered tree shows all its matches.</summary>
    public static void ExpandAll(IEnumerable<ExplorerNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.Children.Count == 0) continue;
            node.IsExpanded = true;
            ExpandAll(node.Children);
        }
    }

    /// <summary>Dependency kinds in the order Visual Studio lists them.</summary>
    private static readonly (string Kind, string Name)[] DependencyGroups = [("Assembly", "Assemblies"), ("Framework", "Frameworks"), ("Package", "Packages"), ("Project", "Projects")];
    /// <summary>SDK-style projects call their references Dependencies; legacy projects call them References, as Visual Studio does.</summary>
    private static ExplorerNode ForDependencies(WorkspaceProject project, IReadOnlyList<ProjectDependency> dependencies) =>
        new(project.IsSdkStyle ? "Dependencies" : "References", "", ExplorerNodeKind.Dependencies, () =>
            DependencyGroups.Select(group => (group.Kind, group.Name, Items: dependencies.Where(d => d.Kind == group.Kind).ToArray()))
                .Where(group => group.Items.Length > 0)
                .Select(group => new ExplorerNode(group.Name, "", ExplorerNodeKind.DependencyGroup, () => group.Items.Select(dependency =>
                    new ExplorerNode(dependency.Name, dependency.Path ?? "", ExplorerNodeKind.Dependency, projectPath: project.ProjectPath, detail: dependency.Version, dependency: dependency)),
                    project.ProjectPath, iconKind: group.Kind)),
            project.ProjectPath);

    /// <summary>Keys of the expanded nodes and of the selected node, in a tree whose children have been loaded.</summary>
    /// <remarks>Solution folders start open, so the closed ones are kept: one that was not in the earlier tree then opens as in a new tree.</remarks>
    public static (HashSet<string> Expanded, HashSet<string> ClosedFolders, string? Selected) CaptureState(IEnumerable<ExplorerNode> nodes)
    {
        var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var closedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? selected = null;
        void Visit(IEnumerable<ExplorerNode> level)
        {
            foreach (var node in level)
            {
                if (node.IsSelected) selected = node.Key;
                if (node.IsExpanded) expanded.Add(node.Key);
                else if (node.IsSolutionFolder) closedFolders.Add(node.Key);
                if (node.IsExpanded || node.HoldsProjects) Visit(node.Children);
            }
        }
        Visit(nodes);
        return (expanded, closedFolders, selected);
    }

    /// <summary>Expands and selects the nodes captured from an earlier tree; expanding loads their children.</summary>
    public static void RestoreState(IEnumerable<ExplorerNode> nodes, (HashSet<string> Expanded, HashSet<string> ClosedFolders, string? Selected) state)
    {
        foreach (var node in nodes)
        {
            node.IsExpanded = node.IsSolutionFolder ? !state.ClosedFolders.Contains(node.Key) : state.Expanded.Contains(node.Key);
            if (node.Key == state.Selected) node.IsSelected = true;
            if (node.IsExpanded || node.HoldsProjects)
            {
                RestoreState(node.Children, state);
                // A project that moved into a closed folder, such as one just unpinned: the folder opens so the selection stays in view.
                if (node.IsSolutionFolder && !node.IsExpanded && HoldsSelection(node)) node.IsExpanded = true;
            }
            // A file that now nests under one that was not expanded: the parent opens so the selection stays in view.
            else if (node.Kind == ExplorerNodeKind.File && state.Selected is { } selected && RevealNested(node, selected)) node.IsExpanded = true;
        }
    }
    public static IEnumerable<ExplorerNode> FromFiles(string root, IEnumerable<string> paths, string? projectPath = null, bool nestRelated = true) =>
        FromFiles(root, paths, projectPath, NestingFor(nestRelated));

    /// <summary>
    /// The folders and files below <paramref name="root"/>: folders first, each built when first expanded, then files with
    /// related files nested under the file they belong to. <paramref name="links"/> are the project file's DependentUpon links.
    /// </summary>
    public static IEnumerable<ExplorerNode> FromFiles(string root, IEnumerable<string> paths, string? projectPath, FileNestingMode nesting, FileNestingLinks? links = null) =>
        FromFiles(root, paths, _ => projectPath, nesting, links);

    private static IEnumerable<ExplorerNode> FromFiles(string root, IEnumerable<string> paths, Func<string, string?> projectOf, FileNestingMode nesting, FileNestingLinks? links = null)
    {
        var files = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var groups = files.GroupBy(path => { var relative = System.IO.Path.GetRelativePath(root, path); var split = relative.IndexOf(System.IO.Path.DirectorySeparatorChar); return split < 0 ? "" : relative[..split]; }).ToArray();
        foreach (var group in groups.Where(g => g.Key != "").OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var subRoot = System.IO.Path.Combine(root, group.Key); var subFiles = group.ToArray();
            yield return new ExplorerNode(group.Key, subRoot, true, () => FromFiles(subRoot, subFiles, projectOf, nesting, links), projectOf(subFiles[0]));
        }
        var level = groups.Where(g => g.Key == "").SelectMany(g => g).OrderBy(System.IO.Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(path => new ExplorerNode(System.IO.Path.GetFileName(path), path, false, projectPath: projectOf(path))).ToArray();
        foreach (var node in Nest(level, nesting, links?.InFolder(System.IO.Path.GetFullPath(root)))) yield return node;
    }

    /// <summary>
    /// The file in the same folder that <paramref name="fileName"/> belongs under: MainWindow.xaml.cs under MainWindow.xaml,
    /// Resources.Designer.cs under Resources.resx, and ShellViewModel.Tools.cs or appsettings.Development.json under
    /// ShellViewModel.cs or appsettings.json. Null when the file stands on its own.
    /// </summary>
    /// <param name="siblings">The file names in the folder, compared without regard to case.</param>
    public static string? NestingParent(string fileName, IReadOnlySet<string> siblings) =>
        FileNestingRules.ParentByRules(fileName, candidate => siblings.Contains(candidate) ? candidate : null, FileNestingMode.WithPartialFiles);
}
/// <summary>
/// A place a search, a reference query or a navigation found. <see cref="Text"/> is the line of code it is on when that is
/// known, with <see cref="MatchStart"/> and <see cref="MatchLength"/> saying which part of it was found.
/// </summary>
public sealed record NavigationResult(string Path, int Line, int Column, string Text, int Start = 0,
    string? ExpectedTextHash = null, string? ProjectPath = null, string? ProjectName = null)
{
    private const int LongLine = 240, LeadIn = 60;

    public string FileName => System.IO.Path.GetFileName(Path);
    public string Location => $"{FileName}:{Line}" + (ProjectName is { Length: > 0 } ? $" · {ProjectName}" : "");
    /// <summary>The file's folder relative to the workspace, shown beside its name above its results.</summary>
    public string Folder { get; init; } = "";
    /// <summary>Where in <see cref="Text"/> the found text begins; -1 when the row is not about a part of its line.</summary>
    public int MatchStart { get; init; } = -1;
    public int MatchLength { get; init; }

    /// <summary>
    /// The result showing a source line, without its indentation, and marking <paramref name="length"/> characters from
    /// column <paramref name="start"/> of it. A very long line is shown around what was found.
    /// </summary>
    public NavigationResult WithLine(string line, int start, int length)
    {
        var text = line.Trim();
        start -= line.Length - line.TrimStart().Length;
        if (length <= 0 || start < 0 || start + length > text.Length) return this with { Text = Shortened(text, 0, out _), MatchStart = -1, MatchLength = 0 };
        text = Shortened(text, start, out int cut);
        start -= cut;
        return this with { Text = text, MatchStart = start, MatchLength = Math.Min(length, text.Length - start) };
    }

    // The part of a long line around an offset, with an ellipsis where text was left out; cut is how far offsets moved left.
    private static string Shortened(string text, int around, out int cut)
    {
        cut = 0;
        if (text.Length <= LongLine) return text;
        int from = Math.Max(0, around - LeadIn), take = Math.Min(text.Length - from, LongLine);
        cut = from - (from > 0 ? 1 : 0);
        return string.Concat(from > 0 ? "…" : "", text.AsSpan(from, take), from + take < text.Length ? "…" : "");
    }
}
/// <summary>A quick-open file or command-palette entry.</summary>
public sealed record PaletteEntry(string Label, string Detail, Func<Task> Execute, string Category = "", string Shortcut = "", string Icon = "", string IconKind = "", string Preview = "")
{
    public bool HasShortcut => Shortcut.Length > 0;
    /// <summary>Lines of code shown under the entry, as Recent locations shows them.</summary>
    public bool HasPreview => Preview.Length > 0;
    public bool IsFile => IconKind.Length > 0;
}
/// <summary>A file related to the active document, such as its code-behind or view model.</summary>
public sealed record RelatedFile(string Role, string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string IconKind => WpfStudio.App.Controls.FileIconKindConverter.KindFor(Path);
}
