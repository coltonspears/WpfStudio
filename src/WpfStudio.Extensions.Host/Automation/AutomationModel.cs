using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensions.Host.Automation.Projects;
using WpfStudio.Extensions.Host.Automation.Texts;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Generators;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Host.Solutions;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host.Automation;

/// <summary>
/// Makes the objects of the automation model as they are asked for.
/// </summary>
internal sealed class AutomationModel : IAutomation
{
    private readonly Dictionary<ProjectObject, ProjectAutomation> _projects = [];
    private readonly Dictionary<RunningDocument, DocumentAutomation> _documents = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Creates the model.
    /// </summary>
    /// <param name="ide">The parts of the window.</param>
    /// <param name="projects">The open projects.</param>
    /// <param name="running">The open files.</param>
    /// <param name="commands">Runs commands.</param>
    /// <param name="output">The Output pane.</param>
    /// <param name="customTools">Runs custom tools.</param>
    /// <param name="templates">The templates of extensions.</param>
    /// <param name="events">Tells of what happens.</param>
    public AutomationModel(
        IdeServices ide,
        IOpenProjects projects,
        IRunningDocuments running,
        CommandRouter commands,
        OutputWindowService output,
        ICustomTools customTools,
        IExtensionTemplates templates,
        IMessenger events)
    {
        Ide = ide;
        Projects = projects;
        Running = running;
        Commands = commands;
        Output = output;
        CustomTools = customTools;
        Templates = templates;
        Dte = PartialObject.Of<IDteObject>(new DteAutomation(this, events));
    }

    /// <inheritdoc/>
    public EnvDTE.DTE Dte { get; }

    /// <inheritdoc/>
    public IdeServices Ide { get; }

    /// <inheritdoc/>
    public IOpenProjects Projects { get; }

    /// <inheritdoc/>
    public IRunningDocuments Running { get; }

    /// <inheritdoc/>
    public ICustomTools CustomTools { get; }

    /// <inheritdoc/>
    public IExtensionTemplates Templates { get; }

    /// <inheritdoc/>
    public CommandRouter Commands { get; }

    /// <inheritdoc/>
    public OutputWindowService Output { get; }

    /// <inheritdoc/>
    public EnvDTE.Project Of(ProjectObject project) => For(project).Interface;

    /// <inheritdoc/>
    public EnvDTE.ProjectItem Of(ProjectObject project, ProjectNode node) => For(project).ItemOf(node);

    /// <inheritdoc/>
    public EnvDTE.Document Of(RunningDocument document)
    {
        if (!_documents.TryGetValue(document, out var made))
        {
            // Those of closed files are of no more use to anyone.
            foreach (var closed in _documents.Keys.Except(Running.All).ToList())
            {
                _documents.Remove(closed);
            }

            made = new DocumentAutomation(this, document);
            _documents[document] = made;
        }

        return made.Interface;
    }

    /// <inheritdoc/>
    public EnvDTE.ProjectItem? ItemAt(string path) => Projects.OwnerOf(path) is { } project && project.Tree.Find(path) is { Kind: not ItemKind.Root } node ? Of(project, node) : null;

    private ProjectAutomation For(ProjectObject project)
    {
        if (!_projects.TryGetValue(project, out var made))
        {
            made = new ProjectAutomation(this, project);
            _projects[project] = made;
        }

        return made;
    }
}
