using System.IO;
using Microsoft.VisualStudio;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// The folders and files of a project, with numbers that outlive a refresh.
/// </summary>
internal sealed class ProjectTree
{
    private readonly Dictionary<string, uint> _ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, ProjectNode> _nodes = [];
    private readonly Dictionary<string, ProjectNode> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private uint _lastId;

    /// <summary>
    /// Builds the tree.
    /// </summary>
    /// <param name="project">The project.</param>
    public ProjectTree(IdeProject project)
    {
        Root = Fill(project);
    }

    /// <summary>
    /// The project itself.
    /// </summary>
    public ProjectNode Root { get; private set; }

    /// <summary>
    /// Every node but the project itself.
    /// </summary>
    public IEnumerable<ProjectNode> All => _nodes.Values;

    /// <summary>
    /// Takes over another state of the project.
    /// </summary>
    /// <param name="project">The project now.</param>
    public void Update(IdeProject project) => Root = Fill(project);

    /// <summary>
    /// The node with a number, or null.
    /// </summary>
    /// <param name="id">The number.</param>
    public ProjectNode? Find(uint id) => id == VSConstants.VSITEMID_ROOT ? Root : _nodes.GetValueOrDefault(id);

    /// <summary>
    /// The node of a file or folder, or null.
    /// </summary>
    /// <param name="path">The path.</param>
    public ProjectNode? Find(string path) => path.Equals(Root.Path, StringComparison.OrdinalIgnoreCase) ? Root : _byPath.GetValueOrDefault(path.TrimEnd('\\'));

    private static string[] PartsOf(IdeFile file) => file.LogicalPath.Split('\\', '/');

    private ProjectNode Fill(IdeProject project)
    {
        _nodes.Clear();
        _byPath.Clear();
        var root = new ProjectNode(VSConstants.VSITEMID_ROOT, project.Path, project.Name, ItemKind.Root, "");
        foreach (var file in project.Files.OrderBy(file => PartsOf(file).Length == 1).ThenBy(file => file.LogicalPath, StringComparer.CurrentCultureIgnoreCase))
        {
            var parts = PartsOf(file);
            var parent = root;
            for (var depth = 1; depth < parts.Length; depth++)
            {
                var folder = Path.Combine([project.Folder, .. parts[..depth]]);
                parent = _byPath.GetValueOrDefault(folder) ?? Add(parent, folder, parts[depth - 1], ItemKind.Folder, "");
            }

            if (!_byPath.ContainsKey(file.Path))
            {
                Add(parent, file.Path, parts.Last(), ItemKind.File, file.Kind);
            }
        }

        return root;
    }

    private ProjectNode Add(ProjectNode parent, string path, string name, ItemKind kind, string buildAction)
    {
        if (!_ids.TryGetValue(path, out var id))
        {
            id = ++_lastId;
            _ids[path] = id;
        }

        var node = new ProjectNode(id, path, name, kind, buildAction) { Parent = parent };
        parent.Children.Add(node);
        _nodes[id] = node;
        _byPath[path] = node;

        return node;
    }
}
