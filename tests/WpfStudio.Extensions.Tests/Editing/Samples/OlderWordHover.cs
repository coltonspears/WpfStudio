using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Utilities;

#pragma warning disable CS0618 // The older way is what this is about.

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Says something about every place, in the way of the time before asynchronous sources.
/// </summary>
[Export(typeof(IQuickInfoSourceProvider))]
[Name("Older word hover")]
[ContentType("text")]
internal sealed class OlderWordHover : IQuickInfoSourceProvider
{
    /// <inheritdoc/>
    public IQuickInfoSource TryCreateQuickInfoSource(ITextBuffer textBuffer) => new Source(textBuffer);

    private sealed class Source(ITextBuffer buffer) : IQuickInfoSource
    {
        public void AugmentQuickInfoSession(IQuickInfoSession session, IList<object> quickInfoContent, out ITrackingSpan applicableToSpan)
        {
            quickInfoContent.Add($"Place {session.GetTriggerPoint(buffer.CurrentSnapshot)?.Position}");
            applicableToSpan = buffer.CurrentSnapshot.CreateTrackingSpan(0, buffer.CurrentSnapshot.Length, SpanTrackingMode.EdgeInclusive);
        }

        public void Dispose()
        {
            // It holds nothing.
        }
    }
}
