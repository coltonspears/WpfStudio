using System.IO;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Packages;
using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// Finds the templates of extensions. They are read when somebody first asks for templates, and not at the start.
/// </summary>
/// <param name="troubles">Told of templates that can't be read.</param>
internal sealed class TemplateTable(ITroubles troubles) : ITemplateTable, IExtensionListener
{
    private readonly List<Source> _unread = [];
    private readonly List<KnownTemplate> _known = [];

    /// <inheritdoc/>
    public IReadOnlyList<ExtensionTemplate> All
    {
        get
        {
            _unread.ForEach(Read);
            _unread.Clear();

            return [.. _known.Select(item => item.Template)];
        }
    }

    /// <inheritdoc/>
    public void Add(ExtensionIndex extension, ExtensionLoadContext context)
    {
        if (extension.Manifest.Assets.Any(asset => asset.IsOfType(VsixAsset.ItemTemplateType) || asset.IsOfType(VsixAsset.ProjectTemplateType)))
        {
            _unread.Add(new Source(extension.Manifest, context));
        }
    }

    /// <inheritdoc/>
    public Type? Load(ExtensionTemplate template, TemplateWizard wizard)
    {
        var library = wizard.Assembly.Split(',')[0].Trim();
        var context = _known.FirstOrDefault(item => item.Template.File == template.File)?.Context;

        return context?.Has(library) == true ? context.LoadOwn(library).GetType(wizard.ClassName, throwOnError: true) : null;
    }

    private void Read(Source source)
    {
        try
        {
            foreach (var file in TemplateFolders.Find(source.Context.Folders[0], source.Manifest))
            {
                Read(source, file);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidVsixException)
        {
            troubles.Tell(source.Manifest.DisplayName, error);
        }
    }

    private void Read(Source source, string file)
    {
        try
        {
            _known.Add(new KnownTemplate(TemplateReader.Read(file, source.Manifest.DisplayName), source.Context));
        }
        catch (InvalidVsixException error)
        {
            // The other templates of the extension can still be used.
            troubles.Tell(source.Manifest.DisplayName, error);
        }
    }

    private sealed record Source(VsixManifest Manifest, ExtensionLoadContext Context);

    private sealed record KnownTemplate(ExtensionTemplate Template, ExtensionLoadContext Context);
}
