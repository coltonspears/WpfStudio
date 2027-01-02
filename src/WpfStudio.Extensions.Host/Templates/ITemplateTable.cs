using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// The templates of the running extensions.
/// </summary>
internal interface ITemplateTable
{
    /// <summary>
    /// All templates.
    /// </summary>
    IReadOnlyList<ExtensionTemplate> All { get; }

    /// <summary>
    /// A class of the extension that brings a template.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="wizard">The class.</param>
    /// <returns>The class, or null when the extension doesn't bring its library.</returns>
    Type? Load(ExtensionTemplate template, TemplateWizard wizard);
}
