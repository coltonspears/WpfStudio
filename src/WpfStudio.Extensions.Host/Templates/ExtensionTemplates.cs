using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// Offers the templates of extensions and uses them.
/// </summary>
/// <param name="templates">The templates.</param>
/// <param name="items">Makes items.</param>
/// <param name="projects">Makes projects.</param>
/// <param name="workspace">The open solution.</param>
internal sealed class ExtensionTemplates(ITemplateTable templates, ItemMaker items, ProjectMaker projects, IIdeWorkspace workspace) : IExtensionTemplates
{
    /// <inheritdoc/>
    public IReadOnlyList<ExtensionTemplate> For(string language) =>
    [
        .. templates.All
            .Where(template => !template.IsHidden && (template.Language.Length == 0 || template.Language.Equals(language, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(template => template.Order)
            .ThenBy(template => template.Name, StringComparer.CurrentCultureIgnoreCase)
    ];

    /// <inheritdoc/>
    public ExtensionTemplate? At(string file) => templates.All.FirstOrDefault(template => template.File.Equals(file, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> MakeItemAsync(ExtensionTemplate template, string project, string folder, string name)
    {
        var owner = workspace.Solution?.ProjectOf(project) ?? throw new InvalidOperationException("The project isn't open.");
        try
        {
            return await items.MakeAsync(template, owner, folder, name);
        }
        catch (Exception error) when (WizardRun.IsCancel(error))
        {
            return [];
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> MakeProjectAsync(ExtensionTemplate template, string folder, string name)
    {
        try
        {
            return await projects.MakeAsync(template, folder, name);
        }
        catch (Exception error) when (WizardRun.IsCancel(error))
        {
            return [];
        }
    }
}
