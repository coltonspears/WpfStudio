using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.IO;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Wpf;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.App.Features.Workbench;

/// <summary>A drag from Solution Explorer let go over a node: the dragged items go into its folder, copied when Ctrl was held.</summary>
public sealed record ExplorerDrop(IReadOnlyList<ExplorerNode> Items, ExplorerNode Target, bool Copy)
{
    /// <summary>Files and folders dragged in from Windows instead of from the tree. They are always copied.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];
}

/// <summary>
/// Solution Explorer's file and project commands: add, rename, delete, cut, copy, paste, duplicate and drag files and
/// folders, reference projects, and add projects to the solution or remove them. Every path is checked to lie inside the
/// workspace before anything is touched, a delete goes to the Recycle Bin, and nothing is ever written over without the
/// user saying so. The tree shows each result at once and the project model catches up in the background.
/// </summary>
public sealed partial class SolutionExplorerViewModel
{
    private ExplorerTreePatch? _patch;
    private (IReadOnlyList<(string Path, string? ProjectPath)> Items, bool Cut)? _fileClipboard;
    // What the Windows clipboard held right after that. Files copied elsewhere since are newer, and are what Paste means.
    private IReadOnlyList<string> _windowsClipboardThen = [];
    private readonly Dictionary<string, ScaffoldProjectContext?> _projectContexts = new(StringComparer.OrdinalIgnoreCase);
    private (string? Sdk, IReadOnlyList<ProjectTemplate> Templates)? _templates;

    /// <summary>The form shown over the window: the name of a new or renamed item, the reference checklist, or a new project.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsFormOpen))] public partial ExplorerForm? Form { get; set; }
    public bool IsFormOpen => Form is not null;
    /// <summary>Something was cut or copied and can be pasted.</summary>
    public bool HasFileClipboard => _fileClipboard is not null || _clipboard.TryGetFiles().Count > 0;
    /// <summary>Looks at the Windows clipboard again, which does not say when it changes.</summary>
    public void RefreshFileClipboard() => OnPropertyChanged(nameof(HasFileClipboard));
    /// <summary>The selected project can be removed from the solution: a workspace opened as a project file has none.</summary>
    public bool CanRemoveSelectedProject => SelectedNode is { IsProjectNode: true } && DotNetCommands.IsSolution(_host.WorkspacePath);

    /// <summary>Reads a project's evaluated settings (root namespace, language version, default globs) with MSBuild. Tests answer without it.</summary>
    internal Func<string, CancellationToken, Task<ScaffoldProjectContext?>> EvaluateProject { get; set; } = (path, token) => ScaffoldProjectContext.TryEvaluateAsync(path, token);

    private ISolutionExplorerFileHost FileHost => _host as ISolutionExplorerFileHost ?? throw new InvalidOperationException("File commands are not available here.");
    private ExplorerTreePatch Patch => _patch ??= new(Nodes, () => NestingMode);

    /// <summary>Called once by the shell: keeps the tree patched across rebuilds and the menu's project items in step with the selection.</summary>
    public void AttachFileOperations()
    {
        _ = Patch;
        PropertyChanged += OnFileOperationsPropertyChanged;
    }

    private void OnFileOperationsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SelectedNode)) OnPropertyChanged(nameof(CanRemoveSelectedProject));
        if (e.PropertyName is nameof(SelectedNode) or nameof(HasSeveral)) NotifyExclusion();
    }

    [RelayCommand] private void CancelForm() => Form = null;

    // ------------------------------------------------------------------ Add
    /// <summary>Asks for the name of a new class, interface, record, enum, struct, folder or file in the selected project or folder.</summary>
    [RelayCommand] private Task AddItemAsync(string? kindLabel) => _host.GuardAsync(() =>
    {
        var (project, directory) = TargetFolder();
        var kind = ExplorerItemKind.All.FirstOrDefault(kind => kind.Label == kindLabel) ?? ExplorerItemKind.All[0];
        ExplorerNameForm? form = null;
        form = new ExplorerNameForm($"Add to {Path.GetFileName(directory)}", $"The new item goes in {Relative(directory)}.", "Add", OfferedTemplates.ItemKinds, kind,
            kind.IsCode ? "Class1" : "", (kind, name) => NewItemProblem(kind, name, directory),
            () => _host.GuardAsync(() => CreateItemAsync(project, directory, form!.SelectedKind ?? ExplorerItemKind.All[0], form.Name.Trim())), () => Form = null)
        {
            SuggestName = template => OfferedTemplateChoices.SuggestedName(template, directory)
        };
        if (kind.IsCode) form.Name = UnusedTypeName(directory, kind.Label);
        Form = form;
        return Task.CompletedTask;
    });

    private static string? NewItemProblem(ExplorerItemKind? kind, string name, string directory)
    {
        if (kind is null) return "Choose what to add.";
        var trimmed = name.Trim();
        var problem = kind.IsCode ? ItemNames.TypeNameProblem(name) : kind.IsFolder ? ItemNames.FolderNameProblem(trimmed) : ItemNames.FileNameProblem(trimmed);
        if (problem is not null) return problem;
        var fileName = kind.IsCode ? trimmed + ".cs" : trimmed;
        var path = Path.Combine(directory, fileName);
        return File.Exists(path) || Directory.Exists(path) ? $"{fileName} already exists in this folder." : null;
    }

    private async Task CreateFromTemplateAsync(WorkspaceProject project, string directory, ExtensionTemplate template, string name)
    {
        var made = await OfferedTemplates.MakeItemAsync(template, project.ProjectPath, directory, name);
        Form = null;
        if (made.Count == 0)
        {
            _host.ReportStatus("Nothing was added");

            return;
        }

        foreach (var path in made)
        {
            Patch.Added(path, false, project.ProjectPath);
        }

        Patch.Select(made[0], project.ProjectPath);
        FileHost.ProjectFilesChanged($"Added {string.Join(", ", made.Select(Path.GetFileName))}");
    }

    private static string UnusedTypeName(string directory, string label)
    {
        for (var ordinal = 1; ; ordinal++)
            if (!File.Exists(Path.Combine(directory, $"{label}{ordinal}.cs"))) return label + ordinal;
    }

    private async Task CreateItemAsync(WorkspaceProject project, string directory, ExplorerItemKind kind, string name)
    {
        var host = FileHost;
        var boundary = Boundary();
        if (NewItemProblem(kind, name, directory) is { } problem) throw new InvalidOperationException(problem);
        if (kind.Template is { } template)
        {
            await CreateFromTemplateAsync(project, directory, template, name);

            return;
        }

        if (kind.IsFolder)
        {
            var folder = Path.Combine(directory, name);
            FileTransfers.CreateFolder(folder, boundary);
            Form = null;
            Patch.Added(folder, true, project.ProjectPath); Patch.Select(folder, project.ProjectPath);
            _host.ReportStatus($"Added the folder {name}");
            return;
        }
        var path = Path.Combine(directory, kind.IsCode ? name + ".cs" : name);
        var text = ""; var caret = 0;
        if (kind.Code is { } code)
        {
            var context = await ContextAsync(project);
            var root = context?.RootNamespace is { Length: > 0 } evaluated ? evaluated : await DeclaredRootNamespaceAsync(project) ?? ItemNames.DefaultRootNamespace(project.ProjectPath);
            var file = CodeFileTemplates.Create(code, ItemNames.NamespaceForFolder(root, Path.GetDirectoryName(project.ProjectPath)!, directory), name,
                CodeFileTemplates.SupportsFileScopedNamespaces(context?.LanguageVersion, context?.TargetFramework is { Length: > 0 } framework ? framework : project.TargetFramework));
            // Windows line ends, with the caret moved by the carriage returns put in before it.
            text = file.Text.Replace("\n", "\r\n", StringComparison.Ordinal);
            caret = file.CaretOffset + file.Text.AsSpan(0, file.CaretOffset).Count('\n');
        }
        FileTransfers.CreateFile(path, text, boundary);
        try
        {
            if (!await ListInProjectAsync(project, [path], $"Add {Path.GetFileName(path)}"))
            {
                File.Delete(path);
                _host.ReportStatus("Nothing was added: the project file change was declined.");
                return;
            }
        }
        // The filter deletes the new file and returns false, so the exception goes on unchanged with its stack.
        catch when (DeleteQuietly(path)) { throw; }
        Form = null;
        Patch.Added(path, false, project.ProjectPath); Patch.Select(path, project.ProjectPath);
        host.ProjectFilesChanged($"Added {Path.GetFileName(path)}");
        await host.OpenAtAsync(path, caret);
    }

    /// <summary>Copies a file from anywhere into the selected folder; a legacy project lists it too.</summary>
    [RelayCommand] private Task AddExistingFileAsync() => _host.GuardAsync(async () =>
    {
        var (project, directory) = TargetFolder();
        var sources = await FileHost.Files.OpenFilesAsync("Add existing files", "All files|*.*", directory);
        if (sources.Count == 0) return;
        await TransferAsync(sources, project, directory, copy: true, "Added");
    });

    // ------------------------------------------------------------------ Rename
    [RelayCommand] private Task RenameAsync() => _host.GuardAsync(async () =>
    {
        if (HasSeveral)
        {
            _host.ReportStatus("Select one file or folder to rename");
            return;
        }
        if (SelectedNode is { IsLinkedItem: true } linked) { RequireOwnItems([(linked.Path, linked.ProjectPath)], "renamed"); return; }
        if (SelectedNode is not { IsProjectItem: true } node) { _host.ReportStatus("Select a file or folder to rename"); return; }
        RequireOwnItems([(node.Path, node.ProjectPath)], "renamed");
        RequireMovable([node.Path]);
        var isFolder = node.Kind == ExplorerNodeKind.Folder;
        var project = ProjectOf(node);
        var oldName = node.Name;
        var typeFile = TypeFileOf(node.Path, isFolder);
        var typeName = typeFile is null ? null : Path.GetFileNameWithoutExtension(oldName);
        if (typeFile is not null && !(await DeclaresTypeAsync(typeFile, typeName!))) typeFile = null;
        ExplorerNameForm? form = null;
        form = new ExplorerNameForm($"Rename {oldName}", isFolder ? "Everything in the folder moves with it." : "Files that belong to it, such as its code-behind, are renamed with it.", "Rename", [], null, oldName,
            (_, name) => FileMoves.Rename(node.Path, name.Trim(), isFolder, FileProbe.Disk).Problem,
            () => _host.GuardAsync(() => RenameItemAsync(node, project, isFolder, form!.Name.Trim(), form.OfferTypeRename && form.RenameType ? (typeFile, typeName) : (null, null))), () => Form = null)
        {
            OfferTypeRename = typeFile is not null,
            TypeRenameLabel = Path.GetExtension(oldName).Equals(".xaml", StringComparison.OrdinalIgnoreCase)
                ? $"Also rename the class {typeName}, its x:Class and its uses" : $"Also rename the type {typeName} and its uses"
        };
        Form = form;
    });

    /// <summary>The C# file whose main type a rename of <paramref name="path"/> may rename too: the file itself, or a XAML file's code-behind.</summary>
    private static string? TypeFileOf(string path, bool isFolder)
    {
        if (isFolder) return null;
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".cs" && !Path.GetFileNameWithoutExtension(path).Contains('.')) return path;
        return extension == ".xaml" && File.Exists(path + ".cs") ? path + ".cs" : null;
    }

    private async Task<bool> DeclaresTypeAsync(string path, string typeName)
    {
        if (!ItemNames.IsIdentifier(typeName)) return false;
        var text = _host.OpenDocumentTexts().TryGetValue(path, out var open) ? open : await ReadSmallTextAsync(path);
        return text is not null && ItemNames.FindTypeDeclaration(text, typeName) >= 0;
    }

    private static async Task<string?> ReadSmallTextAsync(string path)
    {
        try { return new FileInfo(path).Length > 2_000_000 ? null : await SharedFile.ReadAllTextAsync(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return null; }
    }

    private async Task RenameItemAsync(ExplorerNode node, WorkspaceProject? project, bool isFolder, string newName, (string? File, string? Type) type)
    {
        var host = FileHost;
        var plan = FileMoves.Rename(node.Path, newName, isFolder, FileProbe.Disk);
        if (plan.Problem is { } problem) throw new InvalidOperationException(problem);
        var newType = Path.GetFileNameWithoutExtension(newName);
        var typeNote = "";
        // The project file is read and its change reviewed before the type is renamed or anything moves, so a project file
        // that cannot be changed, or a change the user declines, stops the rename with nothing changed.
        (FileChange? Change, string Notes)? projectChange = project is null ? null : await PrepareProjectRenameAsync(project, plan.Moves);
        Form = null;
        var started = false; var typeRenamed = false;
        IReadOnlyList<FileMove>? done = null;
        async Task<bool> RenameOnDisk()
        {
            started = true;
            if (type is { File: { } typeFile, Type: { } oldType } && newType != oldType)
            {
                if (!ItemNames.IsIdentifier(newType)) typeNote = $". {newType} is not a valid type name, so the type keeps its name";
                else if (typeRenamed = await host.RenameTypeAsync(typeFile, oldType, newType)) typeNote = $" and the type {oldType} to {newType}. Save All keeps the edits the type rename made in open files";
                else if (!await _host.Dialogs.ConfirmAsync("Rename", $"The type {oldType} was not renamed. Rename the file only?")) return false;
                else typeNote = $". The type {oldType} keeps its name";
            }
            done = FileTransfers.Apply(plan, copy: false, Boundary());
            // Tabs follow at once, before the file watcher can report their old paths as deleted.
            await host.FollowMovesAsync(done);
            return true;
        }
        try
        {
            var completed = projectChange is { Change: { } change }
                ? await host.ReviewAndApplyAsync($"Update {Path.GetFileName(project!.ProjectPath)}", [change], projectChange.Value.Notes, save: true, RenameOnDisk)
                : await RenameOnDisk();
            // Declined before anything changed: the project file review, or renaming the file without its type.
            if (!completed) { _host.ReportStatus(started ? "Nothing was renamed." : "Nothing was renamed: the project file change was declined."); return; }
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            throw new InvalidOperationException($"{failure.Message} {await PutBackRenameAsync(done, typeRenamed)}", failure);
        }
        if (done is null) return;
        ShowMoves(done, project?.ProjectPath ?? node.ProjectPath!);
        host.ProjectFilesChanged($"Renamed {node.Name} to {newName}{typeNote}");
    }

    // ------------------------------------------------------------------ Delete
    [RelayCommand] private Task DeleteAsync() => _host.GuardAsync(async () =>
    {
        var nodes = SelectedNodes;
        RequireOwnItems(nodes.Where(node => node.IsLinkedItem).Select(node => (node.Path, node.ProjectPath)), "deleted");
        if (nodes.Count == 0 || nodes.Any(node => !node.IsProjectItem)) { _host.ReportStatus("Select a file or folder to delete"); return; }
        var host = FileHost;
        var boundary = Boundary();
        var plan = FileMoves.Deletion(nodes.Select(node => node.Path), FileProbe.Disk);
        if (plan.Problem is { } problem) throw new InvalidOperationException(problem);
        // The files that go along with one, such as its code-behind, belong to the same project.
        RequireOwnItems(plan.Paths.Select(path => (path, (nodes.FirstOrDefault(node => node.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) ?? nodes.FirstOrDefault(node => ProjectScope.Contains(node.ProjectPath!, path)) ?? nodes[0]).ProjectPath)), "deleted");
        foreach (var path in plan.Paths)
        {
            boundary.Require(path);
            if (boundary.FixedProblem(path) is { } isFixed) throw new InvalidOperationException($"{isFixed} Remove the project from the solution instead.");
        }
        var modified = _host.OpenDocumentPaths.Where(open => plan.Paths.Any(path => open.Equals(path, StringComparison.OrdinalIgnoreCase) || FileMoves.IsUnder(open, path)) && host.IsDocumentModified(open)).ToArray();
        var warning = modified.Length == 0 ? "" : modified.Length == 1 ? $"\n\n{Path.GetFileName(modified[0])} has unsaved changes, which will be lost." : $"\n\n{modified.Length} open files have unsaved changes, which will be lost.";
        if (!await _host.Dialogs.ConfirmAsync("Delete", plan.Question + " They go to the Recycle Bin." + warning)) return;
        var projects = nodes.Select(ProjectOf).OfType<WorkspaceProject>().DistinctBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase).ToArray();
        // The project files are read first, changed only once the items are in the Recycle Bin, and the tabs are closed last:
        // when Windows refuses or the user cancels its warning, the project files and the unsaved edits are as they were.
        var changes = new List<(FileChange Change, string Notes)>();
        foreach (var project in projects)
            if (RemoveFromProject(project, await FileHost.ReadProjectFileAsync(project.ProjectPath), plan.Paths) is { } change) changes.Add(change);
        var changed = string.Join(" and ", changes.Select(change => Path.GetFileName(change.Change.Path)));
        bool attempted = false, recycled = false; string? error = null;
        bool Recycle() { attempted = true; return recycled = host.RecycleBin.TryRecycle(plan.Paths, out error); }
        var projectNote = "";
        if (changes.Count > 0)
        {
            try
            {
                var notes = string.Join(Environment.NewLine, changes.Select(change => change.Notes).Where(note => note.Length > 0));
                await host.ReviewAndApplyAsync(changes.Count == 1 ? $"Update {changed}" : $"Update {changes.Count} project files", [.. changes.Select(change => change.Change)], notes, save: true, () => Task.FromResult(Recycle()));
                if (!attempted) { _host.ReportStatus("Nothing was deleted: the project file change was declined."); return; }
            }
            catch (Exception failure) when (recycled && failure is not OperationCanceledException)
            {
                // What is in the Recycle Bin stays there; the project file was put back, so it still lists it.
                projectNote = $". {failure.Message} {changed} still {(changes.Count == 1 ? "lists" : "list")} what was deleted: remove it there";
            }
        }
        else Recycle();
        if (!recycled)
        {
            var failure = error ?? "The items could not be moved to the Recycle Bin.";
            // Windows can stop part way: what already went to the Recycle Bin is gone from the tree and its tabs close, and the rest stays.
            var gone = plan.Paths.Where(path => !File.Exists(path) && !Directory.Exists(path)).ToArray();
            if (gone.Length == 0) throw new IOException(failure);
            await host.CloseDocumentsAsync(gone);
            foreach (var path in gone) Patch.Removed(path);
            var stayed = plan.Paths.Except(gone).Select(Path.GetFileName);
            host.ProjectFilesChanged($"{failure} Moved {string.Join(", ", gone.Select(Path.GetFileName))} to the Recycle Bin; {string.Join(", ", stayed)} stayed."
                + (changes.Count == 0 ? "" : $" {changed} still {(changes.Count == 1 ? "lists" : "list")} what was moved: remove it there."));
            return;
        }
        await host.CloseDocumentsAsync(plan.Paths);
        ForgetSeveral();
        foreach (var path in plan.Paths) Patch.Removed(path);
        host.ProjectFilesChanged((plan.Paths.Count == 1 ? $"Moved {Path.GetFileName(plan.Paths[0])} to the Recycle Bin" : $"Moved {plan.Paths.Count} items ({plan.FileCount} files) to the Recycle Bin")
            + projectNote);
    });

    /// <summary>Takes a linked file out of the project, after review. The file itself stays where it is, for the projects that share it.</summary>
    [RelayCommand] private Task RemoveLinkFromProjectAsync() => _host.GuardAsync(async () =>
    {
        if (SelectedNode is not { IsLinkedItem: true } node || ProjectOf(node) is not { } project) { _host.ReportStatus("Select a linked file to remove from its project"); return; }
        var host = FileHost;
        var editor = new ProjectFileEditor(project.ProjectPath, await host.ReadProjectFileAsync(project.ProjectPath));
        if (editor.RemoveItems([node.Path]) is not { } change)
        {
            _host.ReportStatus($"{Path.GetFileName(project.ProjectPath)} does not name {node.Name} directly. Edit the project file to remove it.");
            return;
        }
        if (!await host.ReviewAndApplyAsync($"Update {Path.GetFileName(project.ProjectPath)}", [change], Notes(editor), save: true)) { _host.ReportStatus("Nothing was removed: the project file change was declined."); return; }
        host.ProjectFilesChanged($"Removed {node.Name} from {project.Name}. The file itself was not changed.");
    });

    // ------------------------------------------------------------------ Cut, copy, paste, duplicate, drag
    [RelayCommand] private void CutItem() => Remember(cut: true);
    [RelayCommand] private void CopyItem() => Remember(cut: false);

    private void Remember(bool cut)
    {
        var nodes = SelectedNodes;
        if (nodes.Count == 0 || nodes.Any(node => !node.IsProjectItem)) { _host.ReportStatus($"Select a file or folder to {(cut ? "cut" : "copy")}"); return; }
        _fileClipboard = ([.. nodes.Select(node => (node.Path, node.ProjectPath))], cut);
        // What is cut moves only within the tree: File Explorer would move it without the project knowing.
        if (!cut) _clipboard.TrySetFiles([.. nodes.Select(node => node.Path)]);
        _windowsClipboardThen = _clipboard.TryGetFiles();
        OnPropertyChanged(nameof(HasFileClipboard));
        _host.ReportStatus($"{(cut ? "Cut" : "Copied")} {(nodes.Count == 1 ? nodes[0].Name : $"{nodes.Count} items")}. Select a folder and paste (Ctrl+V).");
    }

    [RelayCommand] private Task PasteAsync() => _host.GuardAsync(async () =>
    {
        var copied = _clipboard.TryGetFiles();
        if (copied.Count > 0 && (_fileClipboard is null || !copied.SequenceEqual(_windowsClipboardThen, StringComparer.OrdinalIgnoreCase)))
        {
            var target = TargetFolder();
            await TransferAsync(copied, target.Project, target.Directory, copy: true, "Added");
            return;
        }
        if (_fileClipboard is not { } clipboard) { _host.ReportStatus("Cut or copy a file or folder first"); return; }
        var (project, directory) = TargetFolder();
        if (clipboard.Cut) RequireOwnItems(clipboard.Items, "moved");
        if (await TransferAsync([.. clipboard.Items.Select(item => item.Path)], project, directory, copy: !clipboard.Cut, clipboard.Cut ? "Moved" : "Pasted") && clipboard.Cut)
        {
            // What was cut is now somewhere else; pasting it again would find nothing.
            _fileClipboard = null; OnPropertyChanged(nameof(HasFileClipboard));
        }
    });

    [RelayCommand] private Task DuplicateAsync() => _host.GuardAsync(async () =>
    {
        if (SelectedNode is not { IsProjectItem: true } node || ProjectOf(node) is not { } project) { _host.ReportStatus("Select a file or folder to duplicate"); return; }
        var plan = FileMoves.Duplicate(node.Path, FileProbe.Disk);
        await ApplyTransferAsync(plan, project, copy: true, "Duplicated");
    });

    /// <summary>Drag and drop: the items move into the target's folder, or are copied with Ctrl.</summary>
    [RelayCommand] private Task DropAsync(ExplorerDrop? drop) => _host.GuardAsync(async () =>
    {
        if (drop is { Files.Count: > 0 })
        {
            if (ProjectOf(drop.Target) is not { } receiver || drop.Target.Directory is not { } folder) return;
            if (ProjectScope.FolderProblem(receiver.ProjectPath, folder) is { } outsideProject) throw new InvalidOperationException(outsideProject);
            await TransferAsync(drop.Files, receiver, folder, copy: true, "Added");
            return;
        }
        if (drop is null || drop.Items.Count == 0) return;
        RequireOwnItems(drop.Items.Select(item => (item.Path, item.ProjectPath)), drop.Copy ? "copied" : "moved");
        if (drop.Items.Any(item => !item.IsProjectItem)) return;
        if (ProjectOf(drop.Target) is not { } project || drop.Target.Directory is not { } directory) return;
        if (ProjectScope.FolderProblem(project.ProjectPath, directory) is { } outside) throw new InvalidOperationException(outside);
        // A move that lets go where it started is no move at all.
        if (!drop.Copy && drop.Items.All(item => string.Equals(Path.GetDirectoryName(item.Path), directory, StringComparison.OrdinalIgnoreCase))) return;
        await TransferAsync(drop.Items.Select(item => item.Path).ToArray(), project, directory, drop.Copy, drop.Copy ? "Copied" : "Moved");
    });

    /// <summary>Plans a move or copy into a folder, asks about names that are taken there, and carries it out. False when nothing was done.</summary>
    private async Task<bool> TransferAsync(IReadOnlyList<string> sources, WorkspaceProject project, string directory, bool copy, string verb)
    {
        if (!copy) RequireMovable(sources);
        var plan = FileMoves.Transfer(sources, directory, copy, FileProbe.Disk);
        if (plan.Problem is { } problem) throw new InvalidOperationException(problem);
        if (plan.Clashes.Count > 0)
        {
            var names = string.Join(", ", plan.Clashes.Select(clash => Path.GetFileName(clash.Destination)));
            var question = $"{names} already {(plan.Clashes.Count == 1 ? "exists" : "exist")} in {Path.GetFileName(directory)}. Keep both? What arrives gets a name like {FileMoves.CopyName(Path.GetFileName(plan.Clashes[0].Destination), 1)}. Nothing is replaced; choose No to stop.";
            if (!await _host.Dialogs.ConfirmAsync(copy ? "Copy" : "Move", question)) return false;
            plan = FileMoves.Transfer(sources, directory, copy, FileProbe.Disk, keepBoth: true);
            if (plan.Problem is { } again) throw new InvalidOperationException(again);
        }
        return await ApplyTransferAsync(plan, project, copy, verb);
    }

    private async Task<bool> ApplyTransferAsync(FileMovePlan plan, WorkspaceProject project, bool copy, string verb)
    {
        var host = FileHost;
        var sourceProjects = plan.Moves.Select(move => OwnerOf(move.Source)).OfType<WorkspaceProject>().DistinctBy(owner => owner.ProjectPath).ToArray();
        // Every project file is read and its change prepared and reviewed before the first file moves, so a project file
        // that cannot be changed now stops the command with nothing done.
        var (changes, notes) = await PrepareTransferChangesAsync(plan, project, sourceProjects, copy);
        IReadOnlyList<FileMove>? done = null;
        async Task<bool> Transfer()
        {
            done = FileTransfers.Apply(plan, copy, Boundary());
            if (!copy) await host.FollowMovesAsync(done);
            return true;
        }
        if (changes.Count == 0) await Transfer();
        else
        {
            var title = changes.Count == 1 ? $"Update {Path.GetFileName(changes[0].Path)}" : $"Update {changes.Count} project files";
            try
            {
                if (!await host.ReviewAndApplyAsync(title, changes, notes, save: true, Transfer))
                {
                    _host.ReportStatus($"Nothing was {(copy ? "copied" : "moved")}: the project file change was declined.");
                    return false;
                }
            }
            catch (Exception failure) when (done is not null && failure is not OperationCanceledException)
            {
                throw new InvalidOperationException($"{failure.Message} {await PutBackTransferAsync(done, copy)}", failure);
            }
        }
        if (done is null) return false;
        ShowMoves(done, project.ProjectPath, keepSources: copy);
        var first = done[0];
        var summary = done.Count == 1 || (done.Count > 1 && done.Skip(1).All(move => !move.IsDirectory && Path.GetDirectoryName(move.Source) == Path.GetDirectoryName(first.Source)))
            ? $"{verb} {Path.GetFileName(first.Source)}" + (copy && Path.GetDirectoryName(first.Source) == Path.GetDirectoryName(first.Destination) ? $" as {Path.GetFileName(first.Destination)}" : "")
            : $"{verb} {done.Count} items";
        host.ProjectFilesChanged(summary);
        if (!copy) await OfferNamespaceAdjustmentAsync(done, project);
        return true;
    }

    /// <summary>
    /// The project file changes a transfer needs, read and prepared before anything moves: a copy is listed in the target
    /// project; a move is renamed in the project it stays in, taken out of a project it leaves and listed in the one it joins.
    /// </summary>
    private async Task<(IReadOnlyList<FileChange> Changes, string Notes)> PrepareTransferChangesAsync(FileMovePlan plan, WorkspaceProject project, IReadOnlyList<WorkspaceProject> sourceProjects, bool copy)
    {
        var editors = new Dictionary<string, ProjectFileEditor>(StringComparer.OrdinalIgnoreCase);
        var latest = new Dictionary<string, FileChange>(StringComparer.OrdinalIgnoreCase);
        async Task<ProjectFileEditor> EditorFor(WorkspaceProject owner) => editors.TryGetValue(owner.ProjectPath, out var known) ? known
            : editors[owner.ProjectPath] = new ProjectFileEditor(owner.ProjectPath, await FileHost.ReadProjectFileAsync(owner.ProjectPath));
        // Each edit of one project file builds on the ones before it, so its last change holds them all.
        void Keep(FileChange? change) { if (change is not null) latest[change.Path] = change; }
        var joins = copy || sourceProjects.Any(source => source.ProjectPath != project.ProjectPath);
        if (!copy)
        {
            foreach (var source in sourceProjects.Where(source => source.ProjectPath != project.ProjectPath))
                Keep((await EditorFor(source)).RemoveItems(plan.Moves.Select(move => move.Source).ToArray()));
            if (sourceProjects.Any(source => source.ProjectPath == project.ProjectPath))
            {
                var editor = await EditorFor(project);
                foreach (var move in plan.Moves) Keep(editor.RenameItems(move.Source, move.Destination));
            }
        }
        if (joins) Keep(await AddItemsAsync(await EditorFor(project), project, FileTransfers.Arriving(plan)));
        return (latest.Values.ToArray(), string.Join(Environment.NewLine, editors.Values.SelectMany(editor => editor.Notes)));
    }

    /// <summary>Puts a transfer back after a later step failed, and says where things are.</summary>
    private async Task<string> PutBackTransferAsync(IReadOnlyList<FileMove> done, bool copy)
    {
        if (copy)
        {
            var left = FileTransfers.Revert(done, copy: true);
            return left.Count == 0 ? "The copies were removed." : $"These copies could not be removed: {string.Join(", ", left.Select(move => Relative(move.Destination)))}.";
        }
        try { await MoveBackAsync(done); return "The files were moved back."; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return $"Moving them back failed too ({exception.Message}): they are in {Relative(Path.GetDirectoryName(done[0].Destination)!)}.";
        }
    }

    /// <summary>
    /// A C# file that moved to another folder keeps its namespace unless the user asks: then the one namespace line of each
    /// moved file is changed to match its new folder, shown for review first. Uses of its types in other files are not
    /// rewritten, so the offer says so.
    /// </summary>
    private async Task OfferNamespaceAdjustmentAsync(IReadOnlyList<FileMove> done, WorkspaceProject project)
    {
        var moved = new List<(string Path, string Text)>();
        foreach (var file in done.SelectMany(move => move.IsDirectory ? Directory.EnumerateFiles(move.Destination, "*.cs", SearchOption.AllDirectories).Take(200)
            : move.Destination.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? [move.Destination] : []))
        {
            var text = _host.OpenDocumentTexts().TryGetValue(file, out var open) ? open : await ReadSmallTextAsync(file);
            if (text is not null && ItemNames.DeclaredNamespace(text) is not null) moved.Add((file, text));
        }
        if (moved.Count == 0) return;
        var root = (await ContextAsync(project))?.RootNamespace is { Length: > 0 } evaluated ? evaluated : await DeclaredRootNamespaceAsync(project) ?? ItemNames.DefaultRootNamespace(project.ProjectPath);
        var projectDirectory = Path.GetDirectoryName(project.ProjectPath)!;
        var changes = new List<FileChange>();
        foreach (var (path, text) in moved)
        {
            var wanted = ItemNames.NamespaceForFolder(root, projectDirectory, Path.GetDirectoryName(path)!);
            if (ItemNames.WithNamespace(text, wanted) is { } adjusted) changes.Add(new FileChange(path, text, adjusted, $"Change the namespace to {wanted}"));
        }
        if (changes.Count == 0) return;
        var question = changes.Count == 1 ? $"Change the namespace of {Path.GetFileName(changes[0].Path)} to match its new folder?" : $"Change the namespace of {changes.Count} moved files to match their new folder?";
        if (!await _host.Dialogs.ConfirmAsync("Adjust namespace to match folder", question + " You review the change first. Code that uses these types elsewhere is not updated; fix it with the editor's quick actions.")) return;
        await FileHost.ReviewAndApplyAsync("Adjust namespace to match folder", changes, "", save: false);
    }

    // ------------------------------------------------------------------ Terminal and paths
    [RelayCommand] private Task OpenInTerminalAsync() => _host.GuardAsync(async () =>
    {
        if (SelectedNode?.Directory is not { } directory || !Directory.Exists(directory)) { _host.ReportStatus("Select a file, folder or project to open a terminal in its folder"); return; }
        await FileHost.OpenTerminalAsync(directory);
    });

    [RelayCommand] private void CopyRelativePath()
    {
        var paths = SelectedPaths().Select(RelativePath).ToArray();
        CopyLines(paths, paths.Length == 1 ? paths[0] : $"{paths.Length} paths");
    }

    // ------------------------------------------------------------------ Shared
    /// <summary>The project and folder a new or pasted item goes into: the selected folder or project, or the folder of the selected file.</summary>
    private (WorkspaceProject Project, string Directory) TargetFolder()
    {
        if (SelectedNode is not { } node || ProjectOf(node) is not { } project || node.Directory is not { } directory)
            throw new InvalidOperationException("Select a project or a folder in Solution Explorer first.");
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException($"The folder {directory} no longer exists. Reload the workspace.");
        if (ProjectScope.FolderProblem(project.ProjectPath, directory) is { } outside) throw new InvalidOperationException(outside);
        Boundary().Require(Path.Combine(directory, "x"));
        return (project, directory);
    }

    /// <summary>Throws unless each path lies inside the folder of the project whose tree it was chosen in: a linked file is never changed on disk.</summary>
    private static void RequireOwnItems(IEnumerable<(string Path, string? ProjectPath)> items, string action)
    {
        foreach (var (path, projectPath) in items)
        {
            if (projectPath is null) throw new InvalidOperationException($"{Path.GetFileName(path)} does not belong to a project, so it is not {action} here.");
            if (ProjectScope.ItemProblem(projectPath, path, action) is { } problem) throw new InvalidOperationException(problem);
        }
    }

    /// <summary>Throws when a path is a project's folder or holds one, before anything is asked about the change.</summary>
    private void RequireMovable(IEnumerable<string> paths)
    {
        var boundary = Boundary();
        if (paths.Select(boundary.FixedProblem).OfType<string>().FirstOrDefault() is { } problem) throw new InvalidOperationException($"{problem} Rename or move it outside WpfStudio.");
    }

    private WorkspaceProject? ProjectOf(ExplorerNode node) => _projects.FirstOrDefault(project => project.ProjectPath == node.ProjectPath);

    /// <summary>The project whose folder holds <paramref name="path"/>, the innermost where projects nest.</summary>
    private WorkspaceProject? OwnerOf(string path) => _projects.Where(project => FileMoves.IsUnder(path, Path.GetDirectoryName(project.ProjectPath)!))
        .OrderByDescending(project => project.ProjectPath.Length).FirstOrDefault();

    /// <summary>The folders file commands may change: the solution's and each project's, loaded or not.</summary>
    private WorkspaceBoundary Boundary() => new([.. _projects.Select(project => project.ProjectPath).Concat(SolutionProjects).Select(Path.GetDirectoryName),
        _host.WorkspacePath is { } workspace && DotNetCommands.IsSolution(workspace) ? Path.GetDirectoryName(workspace) : null]);

    private string Relative(string path) => _host.WorkspacePath is { } workspace ? Path.GetRelativePath(Path.GetDirectoryName(workspace)!, path) : path;

    private void ShowMoves(IReadOnlyList<FileMove> done, string projectPath, bool keepSources = false)
    {
        foreach (var move in done)
        {
            if (!keepSources) Patch.Removed(move.Source);
            Patch.Added(move.Destination, move.IsDirectory, OwnerOf(move.Destination)?.ProjectPath ?? projectPath);
        }
        if (done.Count > 0) Patch.Select(done[0].Destination, OwnerOf(done[0].Destination)?.ProjectPath ?? projectPath);
    }

    private static bool DeleteQuietly(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return false;
    }

    private async Task<ScaffoldProjectContext?> ContextAsync(WorkspaceProject project)
    {
        if (_projectContexts.TryGetValue(project.ProjectPath, out var known)) return known;
        _host.ReportStatus($"Reading {project.Name}'s settings…");
        return _projectContexts[project.ProjectPath] = await EvaluateProject(project.ProjectPath, _host.Lifetime);
    }

    private async Task<string?> DeclaredRootNamespaceAsync(WorkspaceProject project)
    {
        try { return new ProjectFileEditor(project.ProjectPath, await FileHost.ReadProjectFileAsync(project.ProjectPath)).DeclaredRootNamespace is { Length: > 0 } declared ? declared : null; }
        catch (Exception exception) when (exception is IOException or System.Xml.XmlException or InvalidOperationException) { return null; }
    }

    /// <summary>Lists new files in the project file where it needs them listed, after review. True when nothing was needed or the change was accepted.</summary>
    private async Task<bool> ListInProjectAsync(WorkspaceProject project, IReadOnlyList<string> files, string title)
    {
        var editor = new ProjectFileEditor(project.ProjectPath, await FileHost.ReadProjectFileAsync(project.ProjectPath));
        return await AddItemsAsync(editor, project, files) is not { } change || await FileHost.ReviewAndApplyAsync(title, [change], Notes(editor), save: true);
    }

    /// <summary>The edit that lists new files where the project needs them listed; null when it needs none.</summary>
    private async Task<FileChange?> AddItemsAsync(ProjectFileEditor editor, WorkspaceProject project, IReadOnlyList<string> files)
    {
        var sourceFiles = files.Where(file => !Path.GetFileName(file).Equals(Path.GetFileName(project.ProjectPath), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (sourceFiles.Length == 0) return null;
        var context = project.IsSdkStyle && sourceFiles.Any(file => Path.GetExtension(file).ToLowerInvariant() is ".cs" or ".xaml") ? await ContextAsync(project) : null;
        return editor.AddItems(sourceFiles, everyFile: !project.IsSdkStyle, context);
    }

    /// <summary>The project file change that points its items at the planned new paths; no change when it names none of them.</summary>
    private async Task<(FileChange? Change, string Notes)> PrepareProjectRenameAsync(WorkspaceProject project, IReadOnlyList<FileMove> moves)
    {
        var editor = new ProjectFileEditor(project.ProjectPath, await FileHost.ReadProjectFileAsync(project.ProjectPath));
        FileChange? change = null;
        foreach (var move in moves) change = editor.RenameItems(move.Source, move.Destination) ?? change;
        return (change, Notes(editor));
    }

    /// <summary>Puts back what a rename did before a later step failed, and says where things are.</summary>
    private async Task<string> PutBackRenameAsync(IReadOnlyList<FileMove>? done, bool typeRenamed)
    {
        var parts = new List<string>();
        if (done is not null)
        {
            // The project file still names the old paths, so the files go back to them.
            try { await MoveBackAsync(done); parts.Add("The files keep their old names."); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            { parts.Add($"Moving the files back failed too ({exception.Message}): they have their new names, and the project file still names the old ones."); }
        }
        if (typeRenamed)
            parts.Add(await FileHost.UndoTypeRenameAsync() is { } problem
                ? $"The type rename could not be undone ({problem}): open files still use the new type name. Close them without saving to drop it."
                : "The type rename was undone.");
        return parts.Count == 0 ? "Nothing was renamed." : string.Join(" ", parts);
    }

    /// <summary>Undoes a rename on disk and takes the tabs back with it.</summary>
    private async Task MoveBackAsync(IReadOnlyList<FileMove> done)
    {
        var back = FileTransfers.Apply(new FileMovePlan(done.Reverse().Select(move => new FileMove(move.Destination, move.Source, move.IsDirectory)).ToArray(), []), copy: false, Boundary());
        await FileHost.FollowMovesAsync(back);
    }

    /// <summary>The change that takes removed files out of a project file's text; null when it names none of them.</summary>
    private static (FileChange Change, string Notes)? RemoveFromProject(WorkspaceProject project, string text, IReadOnlyList<string> paths)
    {
        var editor = new ProjectFileEditor(project.ProjectPath, text);
        return editor.RemoveItems(paths) is { } change ? (change, Notes(editor)) : null;
    }

    private static string Notes(ProjectFileEditor editor) => string.Join(Environment.NewLine, editor.Notes);
}
