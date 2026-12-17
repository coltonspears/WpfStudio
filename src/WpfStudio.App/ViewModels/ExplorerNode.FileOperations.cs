namespace WpfStudio.App.ViewModels;

/// <summary>What Solution Explorer's file and project commands may do with a node, which decides the context menu it gets.</summary>
public sealed partial class ExplorerNode
{
    /// <summary>False while the node still shows "Loading…" in place of children it has not built yet.</summary>
    internal bool HasLoadedChildren => _load == null;
    /// <summary>A project or a folder: Add creates files and folders in it, and Paste and drop put things into it.</summary>
    public bool IsContainer => Kind is ExplorerNodeKind.Project or ExplorerNodeKind.Folder && Path.Length > 0;
    /// <summary>A file or folder of a project: it can be renamed, deleted, cut, copied and duplicated. The project file itself is not one.</summary>
    public bool IsProjectItem => Kind is ExplorerNodeKind.File or ExplorerNodeKind.Folder && Path.Length > 0 && ProjectPath is not null && !Path.Equals(ProjectPath, StringComparison.OrdinalIgnoreCase);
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
