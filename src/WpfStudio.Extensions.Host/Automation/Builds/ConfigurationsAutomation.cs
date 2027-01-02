using EnvDTE;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Automation.Builds;

/// <summary>
/// The configurations of a project.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="project">The project.</param>
internal sealed class ConfigurationsAutomation(IAutomation automation, ProjectObject project) : AutomationList<Configuration>(automation)
{
    public object Parent => Automation.Of(project);

    public Configuration ActiveConfiguration => Of(Automation.Ide.Workspace.Configuration);

    public object ConfigurationRowNames => Automation.Ide.Workspace.Configurations.ToArray<object>();

    public object PlatformNames => new object[] { "Any CPU" };

    /// <inheritdoc/>
    protected override IReadOnlyList<Configuration> Items => [.. Automation.Ide.Workspace.Configurations.Select(Of)];

    public Configuration Item(object index, string Platform = "") => Item(index);

    /// <inheritdoc/>
    protected override bool IsNamed(Configuration item, string name) => item.ConfigurationName.Equals(name, StringComparison.OrdinalIgnoreCase);

    private Configuration Of(string name) => PartialObject.Of<Configuration>(new ConfigurationAutomation(Automation, project, name));
}
