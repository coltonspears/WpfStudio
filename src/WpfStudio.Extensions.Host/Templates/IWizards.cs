using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// Creates the wizards of templates.
/// </summary>
internal interface IWizards
{
    /// <summary>
    /// Creates the wizards of a template. Those that only Visual Studio has are left out, and the user is told.
    /// </summary>
    /// <param name="template">The template.</param>
    WizardRun Create(ExtensionTemplate template);
}
