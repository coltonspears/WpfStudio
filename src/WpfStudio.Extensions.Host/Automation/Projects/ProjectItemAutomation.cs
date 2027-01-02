using System.IO;
using EnvDTE;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Automation.Projects;

/// <summary>
/// A file or folder in the automation model. Its members are those of <see cref="ProjectItem"/> that work.
/// </summary>
internal sealed class ProjectItemAutomation : AutomationObject
{
    private static readonly string[] PropertyNames = ["FullPath", "LocalPath", "FileName", "Extension", "ItemType", "BuildAction", "DateModified", "URL", "CustomTool", "CustomToolNamespace", "CustomToolOutput"];

    private readonly ProjectAutomation _owner;
    private readonly ProjectObject _project;
    private readonly ProjectNode _node;

    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="owner">The project's automation object.</param>
    /// <param name="project">The project.</param>
    /// <param name="node">The file or folder.</param>
    public ProjectItemAutomation(IAutomation automation, ProjectAutomation owner, ProjectObject project, ProjectNode node)
        : base(automation)
    {
        _owner = owner;
        _project = project;
        _node = node;
        Interface = PartialObject.Of<ProjectItem>(this);
        ProjectItems = PartialObject.Of<EnvDTE.ProjectItems>(new ProjectItemsAutomation(automation, owner, project, () => project.Tree.Find(node.Path)));
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public ProjectItem Interface { get; }

    public string Name => _node.Name;

    public string Kind => _node.Kind == ItemKind.Folder ? EnvDTE.Constants.vsProjectItemKindPhysicalFolder : EnvDTE.Constants.vsProjectItemKindPhysicalFile;

    public short FileCount => 1;

    public bool IsDirty => Automation.Ide.Documents.Find(_node.Path)?.IsDirty == true;

    public bool Saved => !IsDirty;

    public EnvDTE.ProjectItems Collection => Now.Parent is { Kind: ItemKind.Folder } folder ? _owner.ItemOf(folder).ProjectItems : _owner.ProjectItems;

    public EnvDTE.ProjectItems ProjectItems { get; }

    public Project ContainingProject => _owner.Interface;

    public Project? SubProject => null;

    public object Object => _node.Kind == ItemKind.Folder ? Interface : new LanguageItemAutomation(Automation, Interface, _node.Path);

    public FileCodeModel? FileCodeModel => null;

    public Document? Document => Automation.Running.Find(_node.Path) is { } open ? Automation.Of(open) : null;

    public Properties Properties => PropertiesAutomation.Create(Automation, Interface, PropertyNames, Read, Write);

    private CustomTool Tool => Automation.Ide.CustomTools.Find(_project.Project.Path, _node.Path);

    private ProjectNode Now => _project.Tree.Find(_node.Path) ?? _node;

    // A folder's path ends with a separator, which extensions rely on when they put a name behind it.
    public string get_FileNames(short index) => _node.Kind == ItemKind.Folder ? _node.Path + Path.DirectorySeparatorChar : _node.Path;

    public bool get_IsOpen(string ViewKind = EnvDTE.Constants.vsViewKindAny) => Document is not null;

    public Window? Open(string ViewKind = EnvDTE.Constants.vsViewKindAny) => Automation.Running.Open(_node.Path) is { } open ? Automation.Of(open).ActiveWindow : null;

    public void Save(string FileName = "")
    {
        if (Automation.Ide.Documents.Find(_node.Path) is { } open)
        {
            UiWait.For(() => Automation.Ide.Documents.SaveAsync(open));
        }
    }

    public void Remove() => _project.Remove(_node);

    public void Delete()
    {
        // To the recycle bin, so that a mistake of an extension can be undone.
        _project.Remove(_node);
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(_node.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }

    public void ExpandView()
    {
        // The Solution Explorer opens what it selects.
    }

    private object? Read(string name) => name.ToUpperInvariant() switch
    {
        "FULLPATH" or "LOCALPATH" => get_FileNames(1),
        "URL"                     => new Uri(_node.Path).AbsoluteUri,
        "FILENAME"                => _node.Name,
        "EXTENSION"               => Path.GetExtension(_node.Path),
        "ITEMTYPE"                => Now.BuildAction,
        "BUILDACTION"             => NumberOf(Now.BuildAction),
        "DATEMODIFIED"            => File.Exists(_node.Path) ? File.GetLastWriteTime(_node.Path).ToString(System.Globalization.CultureInfo.CurrentCulture) : null,
        "CUSTOMTOOL"              => Tool.Name ?? "",
        "CUSTOMTOOLNAMESPACE"     => Tool.Namespace,
        "CUSTOMTOOLOUTPUT"        => Tool.LastOutput ?? "",
        _                         => null
    };

    private void Write(string name, object? value)
    {
        if (!name.Equals("CustomTool", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"{name} can't be changed from an extension.");
        }

        UiWait.For(() => Automation.Ide.CustomTools.SetAsync(_project.Project.Path, _node.Path, value as string is { Length: > 0 } tool ? tool : null));
        UiWait.For(() => Automation.CustomTools.RunAsync(_node.Path));
    }

    private static object NumberOf(string buildAction) => buildAction switch
    {
        "Compile"          => 1,
        "Content"          => 2,
        "EmbeddedResource" => 3,
        _                  => 0
    };
}
