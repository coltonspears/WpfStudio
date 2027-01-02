using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Colors the word "sky".
/// </summary>
/// <param name="types">The kinds of text.</param>
[Export(typeof(ITaggerProvider))]
[ContentType("CSharp")]
[TagType(typeof(ClassificationTag))]
[method: ImportingConstructor]
internal sealed class BlueWords(IClassificationTypeRegistryService types) : ITaggerProvider
{
    /// <summary>
    /// The name of the kind of text.
    /// </summary>
    public const string Name = "sample.sky";

    /// <summary>
    /// The kind of text.
    /// </summary>
    [Export]
    [Name(Name)]
    public static ClassificationTypeDefinition? Definition { get; }

    /// <inheritdoc/>
    public ITagger<T>? CreateTagger<T>(ITextBuffer buffer)
        where T : ITag => new WordTagger<ClassificationTag>("sky", new ClassificationTag(types.GetClassificationType(Name))) as ITagger<T>;
}
