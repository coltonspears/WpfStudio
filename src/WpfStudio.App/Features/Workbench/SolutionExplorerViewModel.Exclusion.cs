using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.Features.Workbench;

/// <summary>Takes files and folders out of their project without deleting them, and into it again from the folder view.</summary>
public sealed partial class SolutionExplorerViewModel
{
    public bool CanExclude => SelectedNodes is { Count: > 0 } nodes && nodes.All(node => node is { IsProjectItem: true, IsLeftOut: false, IsMadeByTools: false });

    public bool CanInclude => SelectedNodes is { Count: > 0 } nodes && nodes.All(node => node is { IsProjectItem: true, IsLeftOut: true, IsMadeByTools: false });

    private void NotifyExclusion()
    {
        OnPropertyChanged(nameof(CanExclude));
        OnPropertyChanged(nameof(CanInclude));
    }

    /// <summary>The files stay on disk. The folder view shows them greyed, where they can be included again.</summary>
    [RelayCommand]
    private Task ExcludeFromProjectAsync() => _host.GuardAsync(async () =>
    {
        if (!CanExclude)
        {
            _host.ReportStatus("Select files or folders of a project to exclude");
            return;
        }
        await ChangeMembershipAsync(leaveOut: true, (editor, project, files, folders, context) => editor.ExcludeItems(files, folders, !project.IsSdkStyle, context));
    });

    [RelayCommand]
    private Task IncludeInProjectAsync() => _host.GuardAsync(async () =>
    {
        if (!CanInclude)
        {
            _host.ReportStatus("Select greyed files or folders in the folder view to include");
            return;
        }
        await ChangeMembershipAsync(leaveOut: false, (editor, project, files, folders, context) => editor.IncludeItems(files, folders, !project.IsSdkStyle, context));
    });

    /// <summary>The files in a folder that can belong to its project: not those of tools, nor of another project in it.</summary>
    private IEnumerable<string> FilesBelow(string folder)
    {
        var options = new EnumerationOptions
        {
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            IgnoreInaccessible = true
        };
        var boundary = Boundary();
        return Below(folder);

        IEnumerable<string> Below(string current) => Directory.EnumerateFiles(current, "*", options)
            .Concat(Directory.EnumerateDirectories(current, "*", options)
                .Where(inner => !ExplorerNode.IsForTools(Path.GetFileName(inner)) && !boundary.IsRoot(inner))
                .SelectMany(Below));
    }

    private async Task ChangeMembershipAsync(bool leaveOut,
        Func<ProjectFileEditor, WorkspaceProject, IReadOnlyList<string>, IReadOnlyList<string>, ScaffoldProjectContext?, FileChange?> edit)
    {
        var host = FileHost;
        var nodes = SelectedNodes;
        var changes = new List<FileChange>();
        var notes = new List<string>();
        foreach (var group in nodes.GroupBy(ProjectOf))
        {
            if (group.Key is not { } project) continue;
            var folders = group.Where(node => node.Kind == ExplorerNodeKind.Folder).Select(node => node.Path).ToArray();
            // A window's code-behind goes with it.
            var files = group.Where(node => node.Kind == ExplorerNodeKind.File)
                .SelectMany(node => FileMoves.Companions(node.Path, FileProbe.Disk).Prepend(node.Path))
                // A project that lists its files gets those of a folder one by one.
                .Concat(leaveOut ? [] : await Task.Run(() => folders.SelectMany(FilesBelow).ToArray()))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var editor = new ProjectFileEditor(project.ProjectPath, await host.ReadProjectFileAsync(project.ProjectPath));
            var context = project.IsSdkStyle ? await ContextAsync(project) : null;
            if (edit(editor, project, files, folders, context) is { } change) changes.Add(change);
            if (Notes(editor) is { Length: > 0 } note) notes.Add(note);
        }
        var what = nodes.Count == 1 ? nodes[0].Name : $"{nodes.Count} items";
        if (changes.Count == 0)
        {
            _host.ReportStatus($"Nothing in the project file decides about {what}. A property or an imported file may.");
            return;
        }
        var title = changes.Count == 1 ? $"Update {Path.GetFileName(changes[0].Path)}" : $"Update {changes.Count} project files";
        if (!await host.ReviewAndApplyAsync(title, changes, string.Join(Environment.NewLine, notes), save: true))
        {
            _host.ReportStatus("The project file change was declined.");
            return;
        }
        ForgetSeveral();
        foreach (var node in nodes)
        {
            if (leaveOut) Patch.Forget(node.Path);
            if (ShowsFolder) Mark(node);
            else TakeAway(Nodes, node);
        }
        NotifyExclusion();
        host.ProjectFilesChanged(leaveOut ? $"Excluded {what} from the project. Nothing was deleted." : $"Included {what} in the project");

        // At once; the project is read again meanwhile.
        static bool TakeAway(ICollection<ExplorerNode> level, ExplorerNode node) => level.Remove(node) || level.Any(other => TakeAway(other.Children, node));

        void Mark(ExplorerNode node)
        {
            node.IsLeftOut = leaveOut;
            if (!node.HasLoadedChildren) return;
            foreach (var child in node.Children) Mark(child);
        }
    }
}
