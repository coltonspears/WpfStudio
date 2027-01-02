using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Finds the lines with the word "star".
/// </summary>
[Export(typeof(ITaggerProvider))]
[ContentType("text")]
[TagType(typeof(StarTag))]
internal sealed class StarTagger : ITaggerProvider
{
    /// <inheritdoc/>
    public ITagger<T>? CreateTagger<T>(ITextBuffer buffer)
        where T : ITag => new WordTagger<StarTag>("star", new StarTag()) as ITagger<T>;
}
