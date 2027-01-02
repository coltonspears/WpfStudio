namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Gives the automation objects (EnvDTE) of projects and their files.
/// </summary>
internal interface IProjectAutomation
{
    /// <summary>
    /// The automation object of a project.
    /// </summary>
    /// <param name="project">The project.</param>
    EnvDTE.Project Of(ProjectObject project);

    /// <summary>
    /// The automation object of a file or folder.
    /// </summary>
    /// <param name="project">The project it is in.</param>
    /// <param name="node">The file or folder.</param>
    EnvDTE.ProjectItem Of(ProjectObject project, ProjectNode node);
}
