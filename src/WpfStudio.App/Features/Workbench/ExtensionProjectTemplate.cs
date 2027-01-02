using WpfStudio.Core.Projects;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// A project template of an extension, beside those of the .NET SDK.
/// </summary>
/// <param name="Template">The template.</param>
public sealed record ExtensionProjectTemplate(ExtensionTemplate Template) : ProjectTemplate(Template.Name, Template.Source)
{
    /// <inheritdoc/>
    public override string ToString() => Name;
}
