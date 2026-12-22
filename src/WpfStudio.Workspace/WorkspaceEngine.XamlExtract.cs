using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Wpf;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace;

/// <summary>
/// Extract to UserControl. The worker reads what the markup alone cannot tell: the project's root namespace and folders, the
/// view's code-behind, the types a name would clash with, and whether the project file lists its files.
/// </summary>
public sealed partial class WorkspaceEngine
{
    /// <summary>Folders scanned for XAML stop here; a project tree larger than this is unusual and the view's own folder still comes first.</summary>
    private const int XamlExtractFileBudget = 20_000;

    public async Task<XamlExtractPlan> PlanXamlExtractAsync(XamlExtractRequest request, CancellationToken cancellationToken)
    {
        var (input, error) = await XamlExtractInputAsync(request, cancellationToken).ConfigureAwait(false);
        return input is null ? new XamlExtractPlan(error) : XamlExtractPlanner.Plan(input, cancellationToken);
    }

    public async Task<XamlRefactoringResult> ExtractXamlAsync(XamlExtractRequest request, CancellationToken cancellationToken)
    {
        var (input, error) = await XamlExtractInputAsync(request, cancellationToken).ConfigureAwait(false);
        return input is null ? new XamlRefactoringResult(null, error) : XamlExtractPlanner.Extract(input, request.Name, request.Folder, request.CopyResources, cancellationToken);
    }

    private async Task<(XamlExtractInput? Input, string? Error)> XamlExtractInputAsync(XamlExtractRequest request, CancellationToken token)
    {
        var document = request.Document;
        await EnsurePageProjectionAsync(token).ConfigureAwait(false);
        ValidatePosition(document.Position, document.Text.Length);
        var path = Path.GetFullPath(document.Path);
        var (project, _) = GetXamlProject(document.Path, document.ProjectPath);
        var compilation = project is null ? null : await project.GetCompilationAsync(token).ConfigureAwait(false);
        var projectPath = project?.FilePath ?? (document.ProjectPath is { } given && File.Exists(given) ? given : NearestProjectFile(path));
        if (projectPath is null) return (null, "This view is in no project. Open the project that holds it, then extract.");
        string projectText;
        try
        {
            projectText = await File.ReadAllTextAsync(projectPath, token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, $"{Path.GetFileName(projectPath)} could not be read: {exception.Message}");
        }
        string? declared;
        try
        {
            declared = new ProjectFileEditor(projectPath, projectText).DeclaredRootNamespace;
        }
        catch (System.Xml.XmlException exception)
        {
            return (null, $"{Path.GetFileName(projectPath)} could not be read: {exception.Message}");
        }
        // The rule "New WPF item" uses: the evaluated root namespace, the declared one, or the project's file name.
        var rootNamespace = project?.DefaultNamespace is { Length: > 0 } evaluated ? evaluated
            : declared is { Length: > 0 } ? declared.Trim() : XamlExtractNames.DefaultRootNamespace(projectPath);
        var assembly = project?.AssemblyName ?? Path.GetFileNameWithoutExtension(projectPath);
        var codeBehindPath = path + ".cs";
        string? codeBehind = null;
        if (project?.Documents.FirstOrDefault(candidate => string.Equals(candidate.FilePath, codeBehindPath, StringComparison.OrdinalIgnoreCase)) is { } code)
            codeBehind = (await code.GetTextAsync(token).ConfigureAwait(false)).ToString();
        else if (File.Exists(codeBehindPath))
        {
            try
            {
                codeBehind = await File.ReadAllTextAsync(codeBehindPath, token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return (null, $"{Path.GetFileName(codeBehindPath)} could not be read: {exception.Message}");
            }
        }
        var folders = XamlExtractFolders(projectPath, path, rootNamespace, compilation, token);
        var input = new XamlExtractInput(path, document.Text, document.Version, document.Position, folders, request.SelectionStart, request.SelectionLength,
            codeBehind is null ? null : codeBehindPath, codeBehind, XamlExtractProjectFile(projectPath, projectText), assembly, compilation);
        if (project is not null) lock (_gate) if (!IsCurrentXamlProject(project)) return (null, "Project types changed while the extraction was prepared. Try again.");
        return (input, null);
    }

    /// <summary>The project file in the view's folder or the nearest folder above it, when that folder holds exactly one.</summary>
    private static string? NearestProjectFile(string path)
    {
        for (var directory = Path.GetDirectoryName(path); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            string[] projects;
            try
            {
                projects = Directory.GetFiles(directory, "*.csproj");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
            if (projects.Length == 1) return projects[0];
            if (projects.Length > 1) return null;
        }
        return null;
    }

    /// <summary>The project file when it has to list the new files: a legacy project, or one that turned its default items off.</summary>
    private static XamlExtractProjectFile? XamlExtractProjectFile(string projectPath, string projectText)
    {
        if (!ProjectDiscovery.IsSdkStyle(projectPath)) return new(projectPath, projectText, EveryFile: true);
        static bool Off(string text, string property) => Regex.IsMatch(text, $@"<{property}(\s[^>]*)?>\s*false\s*</{property}>", RegexOptions.IgnoreCase);
        bool defaults = !Off(projectText, "EnableDefaultItems");
        bool compile = defaults && !Off(projectText, "EnableDefaultCompileItems"), pages = defaults && !Off(projectText, "EnableDefaultPageItems");
        return compile && pages ? null : new(projectPath, projectText, EveryFile: false, compile, pages);
    }

    /// <summary>
    /// The project's folders that hold XAML, the view's own first, each with the namespace it gives, the types that namespace
    /// declares and the names of the files it holds. Build output and hidden folders are skipped.
    /// </summary>
    private static IReadOnlyList<XamlExtractFolder> XamlExtractFolders(string projectPath, string viewPath, string rootNamespace, Compilation? compilation, CancellationToken token)
    {
        var projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var viewDirectory = Path.GetDirectoryName(viewPath)!;
        var directories = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int files = 0;
        var pending = new Stack<string>([projectDirectory]);
        while (pending.TryPop(out var directory) && files < XamlExtractFileBudget)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    if (++files > XamlExtractFileBudget) break;
                    if (file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) directories.Add(directory);
                }
                foreach (var child in Directory.EnumerateDirectories(directory))
                {
                    var name = Path.GetFileName(child);
                    if (!name.StartsWith('.') && !ItemNames.IsProtectedFolder(name) && !name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) pending.Push(child);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
        directories.Remove(viewDirectory);
        return [.. new[] { viewDirectory }.Concat(directories).Select(directory => XamlExtractFolder(projectDirectory, directory, rootNamespace, compilation))];
    }

    private static XamlExtractFolder XamlExtractFolder(string projectDirectory, string directory, string rootNamespace, Compilation? compilation)
    {
        var ns = XamlExtractNames.NamespaceFor(rootNamespace, projectDirectory, directory);
        var relative = Path.GetRelativePath(projectDirectory, directory);
        var label = relative == "." ? Path.GetFileName(projectDirectory) + " (project folder)" : relative.Replace('\\', '/');
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                var name = Path.GetFileName(file);
                foreach (var extension in new[] { ".xaml.cs", ".xaml", ".cs" })
                    if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    {
                        taken.Add(name[..^extension.Length]);
                        break;
                    }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        INamespaceSymbol? symbol = compilation?.GlobalNamespace;
        foreach (var part in ns.Split('.', StringSplitOptions.RemoveEmptyEntries))
            symbol = symbol?.GetNamespaceMembers().FirstOrDefault(member => member.Name == part);
        var types = symbol?.GetTypeMembers().Select(type => type.Name).Distinct().ToArray() ?? [];
        return new(directory, label, ns, types, [.. taken]);
    }
}
