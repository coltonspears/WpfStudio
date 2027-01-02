using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Offers names of trees, in the way of the time before asynchronous sources.
/// </summary>
[Export(typeof(ICompletionSourceProvider))]
[Name("Trees")]
[ContentType("text")]
internal sealed class TreeList : ICompletionSourceProvider
{
    /// <inheritdoc/>
    public ICompletionSource TryCreateCompletionSource(ITextBuffer textBuffer) => new Source(textBuffer);

    private sealed class Source(ITextBuffer buffer) : ICompletionSource
    {
        public void AugmentCompletionSession(ICompletionSession session, IList<CompletionSet> completionSets)
        {
            var span = buffer.CurrentSnapshot.CreateTrackingSpan(0, buffer.CurrentSnapshot.Length, SpanTrackingMode.EdgeInclusive);
            completionSets.Add(new CompletionSet("Trees", "Trees", span, [new("ash"), new("beech"), new("birch")], []));
        }

        public void Dispose()
        {
            // It holds nothing.
        }
    }
}
