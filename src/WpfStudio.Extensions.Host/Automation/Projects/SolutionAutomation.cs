using System.IO;
using EnvDTE;
using WpfStudio.Extensions.Host.Automation.Builds;

namespace WpfStudio.Extensions.Host.Automation.Projects;

/// <summary>
/// The solution in the automation model. Its members are those of <see cref="ISolutionObjects"/> that work.
/// </summary>
internal sealed class SolutionAutomation : AutomationList<Project>
{
    private static readonly string[] PropertyNames = ["Path", "Name", "ActiveConfig", "StartupProject"];

    private readonly Globals _globals;

    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="builds">Builds the solution.</param>
    public SolutionAutomation(IAutomation automation, BuildAutomation builds)
        : base(automation)
    {
        SolutionBuild = builds.Interface;
        Projects = PartialObject.Of<EnvDTE.Projects>(new ProjectsAutomation(automation));
        _globals = PartialObject.Of<Globals>(new GlobalsAutomation(automation));
    }

    public DTE Parent => DTE;

    public bool IsOpen => Automation.Ide.Workspace.Solution is not null;

    public string FullName => Automation.Ide.Workspace.Solution?.Path ?? "";

    public string FileName => FullName;

    public bool IsDirty => false;

    public bool Saved => true;

    public Globals Globals => _globals;

    public SolutionBuild SolutionBuild { get; }

    public EnvDTE.Projects Projects { get; }

    public Properties Properties => PropertiesAutomation.Create(Automation, DTE.Solution, PropertyNames, Read);

    /// <summary>
    /// The project that the user works in, as the list that extensions expect.
    /// </summary>
    public object[] Active
    {
        get
        {
            var workspace = Automation.Ide.Workspace;
            var project = new[] { workspace.SelectedPath, Automation.Ide.Documents.Active?.Path, workspace.StartupProject }
                .OfType<string>()
                .Select(Automation.Projects.OwnerOf)
                .FirstOrDefault(owner => owner is not null);

            return project is null ? [] : [Automation.Of(project)];
        }
    }

    /// <inheritdoc/>
    protected override IReadOnlyList<Project> Items => [.. Automation.Projects.All.Select(Automation.Of)];

    public Project? AddFromFile(string FileName, bool Exclusive = false)
    {
        UiWait.For(() => Automation.Ide.Workspace.AddProjectsAsync([FileName]));

        return Automation.Projects.OwnerOf(FileName) is { } project ? Automation.Of(project) : null;
    }

    public Project? AddFromTemplate(string FileName, string Destination, string ProjectName, bool Exclusive = false)
    {
        var made = Automation.Templates.At(FileName) is { } template
            ? UiWait.For(() => Automation.Templates.MakeProjectAsync(template, Destination, ProjectName))
            : throw new FileNotFoundException("No extension has this template.", FileName);

        return made is [var first, ..] && Automation.Projects.OwnerOf(first) is { } project ? Automation.Of(project) : null;
    }

    public string GetProjectTemplate(string TemplateName, string Language) => TemplateNamed(TemplateName, Language);

    public string GetProjectItemTemplate(string TemplateName, string Language) => TemplateNamed(TemplateName, Language);

    public void Open(string FileName) => UiWait.For(() => Automation.Ide.Workspace.OpenAsync(FileName));

    public void Close(bool SaveFirst = false) => UiWait.For(Automation.Ide.Workspace.CloseAsync);

    public ProjectItem? FindProjectItem(string FileName)
    {
        // Extensions ask with a path, or with no more than a name.
        var path = Path.IsPathRooted(FileName)
            ? FileName
            : Automation.Projects.All.SelectMany(project => project.Tree.All).FirstOrDefault(node => node.Name.Equals(Path.GetFileName(FileName), StringComparison.OrdinalIgnoreCase))?.Path;

        return path is null ? null : Automation.ItemAt(path);
    }

    /// <inheritdoc/>
    protected override bool IsNamed(Project item, string name) => item.UniqueName.Equals(name, StringComparison.OrdinalIgnoreCase) || item.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    // Extensions name the file, the ZIP that it comes in, or what people see.
    private string TemplateNamed(string name, string language) => Automation.Templates
        .For(language)
        .FirstOrDefault(template => template.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            || template.File.Split(Path.DirectorySeparatorChar).Any(part => part.Equals(name, StringComparison.OrdinalIgnoreCase) || part.Equals(name + ".files", StringComparison.OrdinalIgnoreCase)))?
        .File ?? throw new FileNotFoundException($"No extension has the template {name}.");

    private object? Read(string name) => name.ToUpperInvariant() switch
    {
        "PATH"           => FullName,
        "NAME"           => Path.GetFileNameWithoutExtension(FullName),
        "ACTIVECONFIG"   => $"{Automation.Ide.Workspace.Configuration}|Any CPU",
        "STARTUPPROJECT" => Path.GetFileNameWithoutExtension(Automation.Ide.Workspace.StartupProject),
        _                => null
    };
}
