using System.ComponentModel.Composition;
using Microsoft.Internal.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Language.Intellisense;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;
using WpfStudio.Extensions.Host.Editing.Parts;

#pragma warning disable CS0618 // The older kind of hover information is what this is about.

namespace WpfStudio.Extensions.Host.Editing.Languages.Hover;

/// <summary>
/// Lets extensions take part that are written for the older kind of hover information.
/// </summary>
[Export(typeof(ILegacyQuickInfoSourcesSupport))]
internal sealed class OlderHoverSources : ILegacyQuickInfoSourcesSupport
{
    /// <summary>
    /// The extensions.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IQuickInfoSourceProvider, PartInfo>> Providers { get; init; }

    /// <summary>
    /// What a session takes.
    /// </summary>
    [Import]
    public required SessionServices Services { get; init; }

    /// <inheritdoc/>
    public IEnumerable<Lazy<IAsyncQuickInfoSourceProvider, LegacyQuickInfoMetadata>> LegacySources => Providers.Select(Wrap);

    private Lazy<IAsyncQuickInfoSourceProvider, LegacyQuickInfoMetadata> Wrap(Lazy<IQuickInfoSourceProvider, PartInfo> provider)
    {
        var info = provider.Metadata;

        return new(() => new OlderHoverProvider(provider.Value, Services), new LegacyQuickInfoMetadata(info.Name, info.Kinds, info.Before, info.After));
    }
}
