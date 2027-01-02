using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Folds what is between "begin" and "end".
/// </summary>
[Export(typeof(ITaggerProvider))]
[ContentType("text")]
[TagType(typeof(IOutliningRegionTag))]
internal sealed class BeginEndRegions : ITaggerProvider
{
    /// <inheritdoc/>
    public ITagger<T>? CreateTagger<T>(ITextBuffer buffer)
        where T : ITag => new Tagger(buffer) as ITagger<T>;

    private sealed class Tagger : ITagger<IOutliningRegionTag>
    {
        public Tagger(ITextBuffer buffer) =>
            buffer.Changed += (_, change) => TagsChanged?.Invoke(this, new SnapshotSpanEventArgs(new SnapshotSpan(change.After, 0, change.After.Length)));

        public event EventHandler<SnapshotSpanEventArgs>? TagsChanged;

        public IEnumerable<ITagSpan<IOutliningRegionTag>> GetTags(NormalizedSnapshotSpanCollection spans)
        {
            var snapshot = spans[0].Snapshot;
            var start = snapshot.GetText().IndexOf("begin", StringComparison.Ordinal);
            var end = snapshot.GetText().IndexOf("end", StringComparison.Ordinal);
            if (start >= 0 && end > start)
            {
                yield return new TagSpan<IOutliningRegionTag>(new SnapshotSpan(snapshot, Span.FromBounds(start, end + 3)), new OutliningRegionTag(isDefaultCollapsed: true, isImplementation: false, "begin to end", ""));
            }
        }
    }
}
