using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.IO;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Wpf;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.App.Features.Workbench;

/// <summary>Solution Explorer's project commands: project references, and projects added to or removed from the solution through the dotnet command line.</summary>
public sealed partial class SolutionExplorerViewModel
{
    // ------------------------------------------------------------------ Project references
    /// <summary>Shows the solution's other projects as a checklist, the referenced ones ticked and those that would close a circle turned off with the reason.</summary>
    [RelayCommand] private Task AddProjectReferenceAsync() => _host.GuardAsync(() =>
    {
        if (SelectedNode is not { CanReferenceProjects: true } node || ProjectOf(node) is not { } project) { _host.ReportStatus("Select a project to change its project references"); return Task.CompletedTask; }
        var graph = new ProjectReferenceGraph(_projects.Select(item => new KeyValuePair<string, IEnumerable<string>>(item.ProjectPath, ReferencedProjects(item))));
        var current = graph.ReferencesOf(project.ProjectPath);
        var choices = _projects.Where(other => other.ProjectPath != project.ProjectPath).OrderBy(other => other.Name, StringComparer.OrdinalIgnoreCase)
            .Select(other => new ProjectReferenceChoice(other.Name, other.ProjectPath, current.Contains(Path.GetFullPath(other.ProjectPath), StringComparer.OrdinalIgnoreCase), graph.CycleReason(project.ProjectPath, other.ProjectPath)))
            .ToArray();
        ProjectReferenceForm? form = null;
        form = new ProjectReferenceForm($"Project references of {project.Name}", choices.Length == 0 ? "The solution has no other projects to reference." : "Tick the projects it uses. A project that already depends on this one cannot be ticked.",
            choices, () => _host.GuardAsync(() => ApplyReferencesAsync(project, form!)), () => Form = null);
        Form = form;
        return Task.CompletedTask;
    });

    private static IEnumerable<string> ReferencedProjects(WorkspaceProject project) =>
        (project.Dependencies ?? []).Where(dependency => dependency.Kind == "Project" && !string.IsNullOrEmpty(dependency.Path)).Select(dependency => dependency.Path!);

    private async Task ApplyReferencesAsync(WorkspaceProject project, ProjectReferenceForm form)
    {
        var host = FileHost;
        var added = form.Choices.Where(choice => choice.IsChecked && !choice.WasReferenced).Select(choice => choice.Path).ToArray();
        var removed = form.Choices.Where(choice => !choice.IsChecked && choice.WasReferenced).Select(choice => choice.Path).ToArray();
        if (added.Length == 0 && removed.Length == 0) { Form = null; return; }
        var directory = Path.GetDirectoryName(project.ProjectPath)!;
        if (project.IsSdkStyle)
        {
            RequireSavedBeforeDotNet(project.ProjectPath);
            if (removed.Length > 0) await host.RunDotNetAsync("Remove project reference", DotNetCommands.RemoveReference(project.ProjectPath, removed), directory);
            if (added.Length > 0) await host.RunDotNetAsync("Add project reference", DotNetCommands.AddReference(project.ProjectPath, added), directory);
        }
        else
        {
            // A legacy project gets the reference the way Visual Studio writes it, with the other project's GUID, and through review.
            var editor = new ProjectFileEditor(project.ProjectPath, await host.ReadProjectFileAsync(project.ProjectPath));
            FileChange? change = removed.Length > 0 ? editor.RemoveItems(removed) : null;
            foreach (var reference in added)
            {
                string? guid = null;
                try { guid = new ProjectFileEditor(reference, await SharedFile.ReadAllTextAsync(reference)).DeclaredProjectGuid; }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Xml.XmlException) { }
                change = editor.AddProjectReference(reference, guid) ?? change;
            }
            if (change is not null && !await host.ReviewAndApplyAsync($"Project references of {project.Name}", [change], Notes(editor), save: true)) return;
        }
        Form = null;
        string Names(string[] paths) => string.Join(", ", paths.Select(Path.GetFileNameWithoutExtension));
        host.ProjectFilesChanged(added.Length > 0 && removed.Length > 0 ? $"{project.Name} now references {Names(added)} and no longer {Names(removed)}"
            : added.Length > 0 ? $"{project.Name} now references {Names(added)}" : $"{project.Name} no longer references {Names(removed)}");
    }

    // ------------------------------------------------------------------ Projects in the solution
    /// <summary>Add › New project: a template from <c>dotnet new</c>, created in a folder of the solution and added to it.</summary>
    [RelayCommand] private Task AddNewProjectAsync() => _host.GuardAsync(async () =>
    {
        var host = FileHost;
        var solution = RequireSolution();
        var solutionDirectory = Path.GetDirectoryName(solution)!;
        _host.ReportStatus("Reading the project templates…");
        var templates = await TemplatesAsync(solutionDirectory);
        var (sdks, runtimes) = await host.ReadInventoryAsync(solutionDirectory);
        var frameworks = DotNetTemplates.TargetFrameworks(sdks, runtimes);
        var boundary = new WorkspaceBoundary([solutionDirectory]);
        NewProjectForm? form = null;
        form = new NewProjectForm("New project", $"The project is created with dotnet new and added to {Path.GetFileName(solution)}.", OfferedTemplates.ProjectsWith(templates), frameworks, solutionDirectory,
            (name, location) => NewProjectProblem(name.Trim(), location, boundary),
            location => host.Files.OpenFolderAsync("Choose where the project goes", location),
            () => _host.GuardAsync(() => CreateProjectAsync(solution, form!)), () => Form = null);
        Form = form;
        _host.ReportStatus("Ready");
    });

    private static string? NewProjectProblem(string name, string location, WorkspaceBoundary boundary)
    {
        if (ItemNames.ProjectNameProblem(name) is { } problem) return problem;
        if (string.IsNullOrWhiteSpace(location) || !Directory.Exists(location)) return "Choose an existing folder for the project.";
        var folder = Path.Combine(location, name);
        if (boundary.Problem(folder) is not null) return "Choose a folder inside the solution's folder.";
        return Directory.Exists(folder) || File.Exists(folder) ? $"A folder named {name} already exists there. Choose another name or place." : null;
    }

    private async Task<IReadOnlyList<ProjectTemplate>> TemplatesAsync(string directory)
    {
        var host = FileHost;
        if (_templates is { } cached && cached.Sdk == host.SdkVersion) return cached.Templates;
        IReadOnlyList<ProjectTemplate> templates;
        try { templates = DotNetTemplates.ParseList(await host.RunDotNetAsync("List project templates", ["new", "list", "--type", "project", "--language", "C#"], directory, showOutput: false)); }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { templates = []; }
        // An SDK whose list cannot be read still has the templates every WPF developer reaches for.
        if (templates.Count == 0) templates = DotNetTemplates.BuiltIn;
        _templates = (host.SdkVersion, templates);
        return templates;
    }

    private async Task CreateProjectAsync(string solution, NewProjectForm form)
    {
        var host = FileHost;
        var name = form.Name.Trim();
        if (NewProjectProblem(name, form.Location, new WorkspaceBoundary([Path.GetDirectoryName(solution)])) is { } problem) throw new InvalidOperationException(problem);
        var template = form.SelectedTemplate ?? throw new InvalidOperationException("Choose a template.");
        var folder = Path.Combine(form.Location, name);
        var solutionDirectory = Path.GetDirectoryName(solution)!;
        RequireSavedBeforeDotNet(solution);
        if (template is ExtensionProjectTemplate { Template: var own })
        {
            await CreateProjectFromTemplateAsync(own, folder, name);

            return;
        }

        _host.ReportStatus($"Creating {name}…");
        await host.RunDotNetAsync($"New project {name}", DotNetTemplates.NewProjectArguments(template.ShortName, name, folder, form.Framework), solutionDirectory);
        var projectPath = Directory.EnumerateFiles(folder, "*.csproj").FirstOrDefault() ?? throw new InvalidOperationException($"dotnet new did not create a project in {folder}. See Output.");
        await host.RunDotNetAsync($"Add {name} to the solution", DotNetCommands.AddToSolution(solution, projectPath), solutionDirectory);
        Form = null;
        await host.ReloadWorkspaceAsync();
        SelectProject(projectPath);
        _host.ReportStatus($"Created {name} and added it to the solution");
    }

    private async Task CreateProjectFromTemplateAsync(ExtensionTemplate template, string folder, string name)
    {
        _host.ReportStatus($"Creating {name}…");
        var made = await OfferedTemplates.MakeProjectAsync(template, folder, name);
        Form = null;
        if (made.Count == 0)
        {
            _host.ReportStatus("Nothing was created");

            return;
        }

        SelectProject(made[0]);
        _host.ReportStatus($"Created {string.Join(", ", made.Select(Path.GetFileNameWithoutExtension))} and added it to the solution");
    }

    /// <summary>Add › Existing project: a project file anywhere, added to the solution as it is.</summary>
    [RelayCommand] private Task AddExistingProjectAsync() => _host.GuardAsync(async () =>
    {
        var host = FileHost;
        var solution = RequireSolution();
        RequireSavedBeforeDotNet(solution);
        var projectPath = await host.Files.OpenFileAsync("Add existing project", "C# projects|*.csproj", Path.GetDirectoryName(solution));
        if (projectPath is null) return;
        if (_projects.Any(project => project.ProjectPath.Equals(projectPath, StringComparison.OrdinalIgnoreCase))) { _host.ReportStatus($"{Path.GetFileName(projectPath)} is in the solution already"); return; }
        await host.RunDotNetAsync($"Add {Path.GetFileNameWithoutExtension(projectPath)} to the solution", DotNetCommands.AddToSolution(solution, projectPath), Path.GetDirectoryName(solution)!);
        await host.ReloadWorkspaceAsync();
        SelectProject(projectPath);
        _host.ReportStatus($"Added {Path.GetFileNameWithoutExtension(projectPath)} to the solution");
    });

    /// <summary>Takes the project out of the solution after asking. Its files stay where they are.</summary>
    [RelayCommand] private Task RemoveProjectFromSolutionAsync() => _host.GuardAsync(async () =>
    {
        var host = FileHost;
        var solution = RequireSolution();
        if (SelectedNode is not { IsProjectNode: true } node || ProjectOf(node) is not { } project) { _host.ReportStatus("Select a project to remove from the solution"); return; }
        RequireSavedBeforeDotNet(solution);
        if (!await _host.Dialogs.ConfirmAsync("Remove from solution", $"Remove {project.Name} from {Path.GetFileName(solution)}? Its folder and files stay on disk, and projects that reference it keep their references.")) return;
        await host.RunDotNetAsync($"Remove {project.Name} from the solution", DotNetCommands.RemoveFromSolution(solution, project.ProjectPath), Path.GetDirectoryName(solution)!);
        await host.ReloadWorkspaceAsync();
        _host.ReportStatus($"Removed {project.Name} from the solution. Its files are still on disk.");
    });

    /// <summary>
    /// dotnet rewrites the solution or project file on disk, so a tab holding unsaved edits of it would no longer match
    /// the disk and one version would be lost when the user chooses. The command waits until the file is saved or undone.
    /// </summary>
    private void RequireSavedBeforeDotNet(string path)
    {
        if (FileHost.IsDocumentModified(path)) throw new InvalidOperationException($"{Path.GetFileName(path)} has unsaved edits. Save or undo them first: dotnet changes the file on disk.");
    }

    private string RequireSolution() => _host.WorkspacePath is { } workspace && DotNetCommands.IsSolution(workspace)
        ? workspace : throw new InvalidOperationException("This workspace is a single project file, so there is no solution to change. Open a .sln or .slnx file.");

    private void SelectProject(string projectPath)
    {
        EnsureProjectShown(projectPath);
        SelectShownProject(projectPath);
    }

    /// <summary>Selects the node of a project, opening the solution and the solution folders it is in; null when the tree does not show it.</summary>
    internal ExplorerNode? SelectShownProject(string projectPath)
    {
        var node = Find(Nodes);
        node?.IsSelected = true;
        return node;

        ExplorerNode? Find(IEnumerable<ExplorerNode> level)
        {
            foreach (var candidate in level)
            {
                if (candidate.Kind == ExplorerNodeKind.Project && projectPath.Equals(candidate.ProjectPath, StringComparison.OrdinalIgnoreCase))
                    return candidate;
                if (candidate.HoldsProjects && Find(candidate.Children) is { } found)
                {
                    candidate.IsExpanded = true;
                    return found;
                }
            }
            return null;
        }
    }
}
