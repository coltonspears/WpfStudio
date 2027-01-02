namespace WpfStudio.Extensions.Templates;

/// <summary>
/// What a template makes.
/// </summary>
public enum TemplateKind
{
    /// <summary>
    /// Files in a project.
    /// </summary>
    Item,

    /// <summary>
    /// A project.
    /// </summary>
    Project,

    /// <summary>
    /// Several projects at once.
    /// </summary>
    ProjectGroup
}
