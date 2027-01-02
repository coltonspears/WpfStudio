using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Finds fault with the word "bad".
/// </summary>
[Export(typeof(ITaggerProvider))]
[ContentType("code")]
[TagType(typeof(IErrorTag))]
internal sealed class BadWords : ITaggerProvider
{
    /// <inheritdoc/>
    public ITagger<T>? CreateTagger<T>(ITextBuffer buffer)
        where T : ITag => new WordTagger<IErrorTag>("bad", new ErrorTag(PredefinedErrorTypeNames.Warning, "Not that word")) as ITagger<T>;
}
