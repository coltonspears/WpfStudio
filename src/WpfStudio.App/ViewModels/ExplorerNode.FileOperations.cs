using WpfStudio.Core.Projects;

namespace WpfStudio.App.ViewModels;

/// <summary>What Solution Explorer's file and project commands may do with a node, which decides the context menu it gets.</summary>
public sealed partial class ExplorerNode
{
    /// <summary>False while the node still shows "Loading…" in place of children it has not built yet.</summary>
    internal bool HasLoadedChildren => _load == null;
    /// <summary>A project or one of its folders: Add creates files and folders in it, and Paste and drop put things into it. A folder outside the project's own folder, shown on the way to a linked file, is not one.</summary>
    public bool IsContainer => Path.Length > 0 && (Kind == ExplorerNodeKind.Project || Kind == ExplorerNodeKind.Folder && ProjectPath is { } project && ProjectScope.HoldsFolder(project, Path));
    /// <summary>
    /// A file or folder inside its project's folder: it can be renamed, deleted, cut, copied and duplicated. The project
    /// file itself is not one, and neither is a linked file from outside the folder nor the folders shown on the way to it.
    /// </summary>
    public bool IsProjectItem => Kind is ExplorerNodeKind.File or ExplorerNodeKind.Folder && Path.Length > 0 && ProjectPath is { } project && !Path.Equals(project, StringComparison.OrdinalIgnoreCase) && ProjectScope.Contains(project, Path);
    /// <summary>A file the project lists from outside its own folder: it can only be removed from the project, which leaves the file alone.</summary>
    public bool IsLinkedItem => Kind == ExplorerNodeKind.File && Path.Length > 0 && ProjectPath is { } project && !Path.Equals(project, StringComparison.OrdinalIgnoreCase) && !ProjectScope.Contains(project, Path);
    /// <summary>Paste puts what was cut or copied into this folder or project, or into the folder of this file.</summary>
    public bool CanPasteInto => IsContainer || IsProjectItem;
    /// <summary>The projects one can reference other projects from: the project itself and its Dependencies node.</summary>
    public bool CanReferenceProjects => Kind is ExplorerNodeKind.Project or ExplorerNodeKind.Dependencies && ProjectPath is not null;
    public bool IsSolutionNode => Kind == ExplorerNodeKind.Solution;
    public bool IsProjectNode => Kind == ExplorerNodeKind.Project;
    /// <summary>Anything with a place on disk: a terminal opens there and its relative path can be copied.</summary>
    public bool HasLocation => Path.Length > 0 && Kind is not (ExplorerNodeKind.Dependency or ExplorerNodeKind.DependencyGroup or ExplorerNodeKind.Dependencies);

    /// <summary>The folder a new item, a paste or a terminal goes to for this node.</summary>
    public string? Directory => Kind switch
    {
        ExplorerNodeKind.Folder => Path,
        ExplorerNodeKind.Project or ExplorerNodeKind.Solution or ExplorerNodeKind.File when Path.Length > 0 => System.IO.Path.GetDirectoryName(Path),
        _ => ProjectPath is { } project ? System.IO.Path.GetDirectoryName(project) : null
    };
}
