using EnvDTE;
using WpfStudio.Extensions.Host.Automation.Builds;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Automation.Projects;

/// <summary>
/// A project in the automation model. Its members are those of <see cref="Project"/> that work.
/// </summary>
internal sealed class ProjectAutomation : AutomationObject
{
    private static readonly string[] PropertyNames =
    [
        "FullPath", "LocalPath", "FileName", "FullProjectFileName", "AssemblyName", "RootNamespace", "DefaultNamespace", "OutputFileName", "OutputType", "TargetFramework", "TargetFrameworkMoniker"
    ];

    private readonly ProjectObject _project;
    private readonly Dictionary<uint, ProjectItem> _items = [];

    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="project">The project.</param>
    public ProjectAutomation(IAutomation automation, ProjectObject project)
        : base(automation)
    {
        _project = project;
        Interface = PartialObject.Of<Project>(this);
        ProjectItems = PartialObject.Of<EnvDTE.ProjectItems>(new ProjectItemsAutomation(automation, this, project, () => project.Tree.Root));
        Globals = PartialObject.Of<Globals>(new GlobalsAutomation(automation));
        ConfigurationManager = PartialObject.Of<ConfigurationManager>(new ConfigurationsAutomation(automation, project));
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public Project Interface { get; }

    public string Name => _project.Project.Name;

    public string FileName => _project.Project.Path;

    public string FullName => _project.Project.Path;

    public string UniqueName => _project.UniqueName;

    public string Kind => ProjectKinds.Of(_project.Project.Path, _project.Project.IsSdkStyle).ToString("B").ToUpperInvariant();

    public bool IsDirty => false;

    public bool Saved => true;

    public EnvDTE.Projects Collection => DTE.Solution.Projects;

    public EnvDTE.ProjectItems ProjectItems { get; }

    public ProjectItem? ParentProjectItem => null;

    public Globals Globals { get; }

    public ConfigurationManager ConfigurationManager { get; }

    public Properties Properties => PropertiesAutomation.Create(Automation, Interface, PropertyNames, Read);

    public object? Object => null;

    public CodeModel? CodeModel => null;

    public void Save(string FileName = "")
    {
        // WpfStudio writes a project file as soon as it changes, so there is nothing left to save.
    }

    /// <summary>
    /// The automation object of a file or folder.
    /// </summary>
    /// <param name="node">The file or folder.</param>
    /// <returns>Its object.</returns>
    public ProjectItem ItemOf(ProjectNode node)
    {
        if (!_items.TryGetValue(node.Id, out var item))
        {
            item = new ProjectItemAutomation(Automation, this, _project, node).Interface;
            _items[node.Id] = item;
        }

        return item;
    }

    private object? Read(string name) => name.ToUpperInvariant() switch
    {
        "FULLPATH" or "LOCALPATH" => _project.Project.Folder + System.IO.Path.DirectorySeparatorChar,
        "FILENAME"                => System.IO.Path.GetFileName(_project.Project.Path),
        "FULLPROJECTFILENAME"     => _project.Project.Path,
        "DEFAULTNAMESPACE"        => _project.Read("RootNamespace"),
        "OUTPUTFILENAME"          => _project.Read("TargetFileName"),
        "OUTPUTTYPE"              => OutputTypeOf(_project.Read("OutputType")),
        _                         => _project.Read(name)
    };

    // The model gives this one as a number: a windowed program, a console program, a library.
    private static object? OutputTypeOf(string? type) => type?.ToUpperInvariant() switch
    {
        "WINEXE"  => 0,
        "EXE"     => 1,
        "LIBRARY" => 2,
        _         => null
    };
}
