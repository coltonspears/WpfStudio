using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Projects;

/// <summary>
/// The projects of the solution.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class ProjectsAutomation(IAutomation automation) : AutomationList<Project>(automation)
{
    public DTE Parent => DTE;

    /// <inheritdoc/>
    protected override IReadOnlyList<Project> Items => [.. Automation.Projects.All.Select(Automation.Of)];

    /// <inheritdoc/>
    protected override bool IsNamed(Project item, string name) => item.UniqueName.Equals(name, StringComparison.OrdinalIgnoreCase) || item.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
}
