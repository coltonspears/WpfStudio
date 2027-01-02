using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Buffers;

namespace WpfStudio.Extensions.Host.Editing.Words;

/// <summary>
/// Gives extensions the kinds of words of each open file.
/// </summary>
/// <param name="texts">The open files.</param>
/// <param name="types">The kinds of words that there are.</param>
[Export(typeof(ITaggerProvider))]
[ContentType("text")]
[TagType(typeof(IClassificationTag))]
[method: ImportingConstructor]
internal sealed class CodeWordsProvider(OpenTexts texts, IClassificationTypeRegistryService types) : ITaggerProvider
{
    /// <inheritdoc/>
    public ITagger<T>? CreateTagger<T>(ITextBuffer buffer)
        where T : ITag => texts.Find(buffer) is { } text
            ? buffer.Properties.GetOrCreateSingletonProperty(() => new CodeWords(text, types)) as ITagger<T>
            : null;
}
