using Microsoft.VisualStudio.TemplateWizard;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// Creates wizards from the libraries of the extensions that bring the templates.
/// </summary>
/// <param name="templates">The templates.</param>
/// <param name="troubles">Told of wizards that aren't there.</param>
internal sealed class Wizards(ITemplateTable templates, ITroubles troubles) : IWizards
{
    /// <inheritdoc/>
    public WizardRun Create(ExtensionTemplate template)
    {
        List<IWizard> wizards = [];
        foreach (var wizard in template.Wizards)
        {
            if (templates.Load(template, wizard) is not { } type)
            {
                troubles.Tell(template.Source, new NotSupportedException($"The template {template.Name} uses {wizard.ClassName}, which is a part of Visual Studio. Its files are made without it."));
            }
            else if (Activator.CreateInstance(type) is IWizard created)
            {
                wizards.Add(created);
            }
        }

        return new WizardRun(wizards);
    }
}
