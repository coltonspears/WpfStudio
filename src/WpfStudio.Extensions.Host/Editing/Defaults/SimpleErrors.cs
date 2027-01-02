using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// Underlines the places that an extension puts into a list, without a tagger of its own.
/// </summary>
[Export(typeof(IErrorProviderFactory))]
[Export(typeof(ITaggerProvider))]
[ContentType("any")]
[TagType(typeof(ErrorTag))]
internal sealed class SimpleErrors : IErrorProviderFactory, ITaggerProvider
{
    /// <inheritdoc/>
    public SimpleTagger<ErrorTag> GetErrorTagger(ITextBuffer textBuffer) =>
        textBuffer.Properties.GetOrCreateSingletonProperty(() => new SimpleTagger<ErrorTag>(textBuffer));

    /// <inheritdoc/>
    public ITagger<T>? CreateTagger<T>(ITextBuffer buffer)
        where T : ITag => GetErrorTagger(buffer) as ITagger<T>;
}
