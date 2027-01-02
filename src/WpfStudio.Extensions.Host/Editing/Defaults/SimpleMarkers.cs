using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// Marks the places that an extension puts into a list, without a tagger of its own.
/// </summary>
[Export(typeof(ITextMarkerProviderFactory))]
[Export(typeof(ITaggerProvider))]
[ContentType("any")]
[TagType(typeof(TextMarkerTag))]
internal sealed class SimpleMarkers : ITextMarkerProviderFactory, ITaggerProvider
{
    /// <inheritdoc/>
    public SimpleTagger<TextMarkerTag> GetTextMarkerTagger(ITextBuffer textBuffer) =>
        textBuffer.Properties.GetOrCreateSingletonProperty(() => new SimpleTagger<TextMarkerTag>(textBuffer));

    /// <inheritdoc/>
    public ITagger<T>? CreateTagger<T>(ITextBuffer buffer)
        where T : ITag => GetTextMarkerTagger(buffer) as ITagger<T>;
}
