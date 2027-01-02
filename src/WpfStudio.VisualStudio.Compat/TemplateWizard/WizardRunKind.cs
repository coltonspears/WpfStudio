namespace Microsoft.VisualStudio.TemplateWizard;

/// <summary>
/// What a template is used for.
/// </summary>
public enum WizardRunKind
{
    /// <summary>
    /// A new item.
    /// </summary>
    AsNewItem = 1,

    /// <summary>
    /// A new project.
    /// </summary>
    AsNewProject = 2,

    /// <summary>
    /// Several new projects.
    /// </summary>
    AsMultiProject = 3
}
