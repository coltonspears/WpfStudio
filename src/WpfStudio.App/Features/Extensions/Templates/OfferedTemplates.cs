using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.App.Features.Extensions.Templates;

/// <summary>
/// Gives Solution Explorer the templates of extensions.
/// </summary>
/// <param name="shell">The window.</param>
/// <param name="templates">The templates. They need the window, which is made first.</param>
public sealed class OfferedTemplates(ShellViewModel shell, Lazy<IExtensionTemplates> templates) : ISessionPart
{
    /// <inheritdoc/>
    public void Begin() => shell.Explorer.OfferedTemplates.Source = templates.Value;
}
