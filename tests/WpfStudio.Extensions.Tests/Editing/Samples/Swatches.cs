using System.ComponentModel.Composition;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Shows a square of the color before each "red".
/// </summary>
[Export(typeof(IViewTaggerProvider))]
[ContentType("text")]
[TagType(typeof(IntraTextAdornmentTag))]
internal sealed class Swatches : IViewTaggerProvider
{
    /// <summary>
    /// The side of a square.
    /// </summary>
    public const double Side = 11;

    /// <inheritdoc/>
    public ITagger<T>? CreateTagger<T>(ITextView textView, ITextBuffer buffer)
        where T : ITag => new SwatchTagger() as ITagger<T>;

    private sealed class SwatchTagger : ITagger<IntraTextAdornmentTag>
    {
        /// <inheritdoc/>
        public event EventHandler<SnapshotSpanEventArgs>? TagsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc/>
        public IEnumerable<ITagSpan<IntraTextAdornmentTag>> GetTags(NormalizedSnapshotSpanCollection spans) =>
            from span in spans
            let index = span.GetText().IndexOf("red", StringComparison.Ordinal)
            where index >= 0
            let square = new Rectangle { Width = Side, Height = Side, Fill = Brushes.Red }
            select new TagSpan<IntraTextAdornmentTag>(new SnapshotSpan(span.Start + index, 0), new IntraTextAdornmentTag(square, null, PositionAffinity.Successor));
    }
}
