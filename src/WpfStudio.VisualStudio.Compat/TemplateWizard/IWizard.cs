using EnvDTE;

namespace Microsoft.VisualStudio.TemplateWizard;

/// <summary>
/// Takes part when a template is used.
/// </summary>
public interface IWizard
{
    /// <summary>
    /// Called before a file is opened.
    /// </summary>
    /// <param name="projectItem">The file.</param>
    void BeforeOpeningFile(ProjectItem projectItem);

    /// <summary>
    /// Called once a project is complete.
    /// </summary>
    /// <param name="project">The project.</param>
    void ProjectFinishedGenerating(Project project);

    /// <summary>
    /// Called once an item is complete.
    /// </summary>
    /// <param name="projectItem">The item.</param>
    void ProjectItemFinishedGenerating(ProjectItem projectItem);

    /// <summary>
    /// Called at the very end.
    /// </summary>
    void RunFinished();

    /// <summary>
    /// Called before anything is made.
    /// </summary>
    /// <param name="automationObject">The automation model.</param>
    /// <param name="replacementsDictionary">What stands for each parameter. It may be changed.</param>
    /// <param name="runKind">What is made.</param>
    /// <param name="customParams">The template's file.</param>
    void RunStarted(object automationObject, Dictionary<string, string> replacementsDictionary, WizardRunKind runKind, object[] customParams);

    /// <summary>
    /// Whether a file of the template is made.
    /// </summary>
    /// <param name="filePath">The file.</param>
    bool ShouldAddProjectItem(string filePath);
}
