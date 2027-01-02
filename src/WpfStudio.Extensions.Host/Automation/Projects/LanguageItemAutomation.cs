using EnvDTE;
using VSLangProj;

namespace WpfStudio.Extensions.Host.Automation.Projects;

/// <summary>
/// A file as the C# and Visual Basic projects know it.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="item">The file in the general model.</param>
/// <param name="path">The file.</param>
internal sealed class LanguageItemAutomation(IAutomation automation, ProjectItem item, string path) : VSProjectItem
{
    /// <inheritdoc/>
    public Project ContainingProject => item.ContainingProject;

    /// <inheritdoc/>
    public DTE DTE => automation.Dte;

    /// <inheritdoc/>
    public ProjectItem ProjectItem => item;

    /// <inheritdoc/>
    public void RunCustomTool() => UiWait.For(() => automation.CustomTools.RunAsync(path));
}
