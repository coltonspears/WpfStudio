using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Says which word is under the pointer.
/// </summary>
[Export(typeof(IAsyncQuickInfoSourceProvider))]
[Name("Word hover")]
[ContentType("text")]
internal sealed class WordHover : IAsyncQuickInfoSourceProvider
{
    /// <inheritdoc/>
    public IAsyncQuickInfoSource TryCreateQuickInfoSource(ITextBuffer textBuffer) => new Source(textBuffer);

    private sealed class Source(ITextBuffer buffer) : IAsyncQuickInfoSource
    {
        public Task<QuickInfoItem?> GetQuickInfoItemAsync(IAsyncQuickInfoSession session, CancellationToken cancellationToken = default)
        {
            if (session.GetTriggerPoint(buffer.CurrentSnapshot) is not { } point)
            {
                return Task.FromResult<QuickInfoItem?>(null);
            }

            var line = point.GetContainingLine();
            var span = buffer.CurrentSnapshot.CreateTrackingSpan(line.Extent, SpanTrackingMode.EdgeInclusive);

            return Task.FromResult<QuickInfoItem?>(new QuickInfoItem(span, $"The line says {line.GetText()}"));
        }

        public void Dispose()
        {
            // It holds nothing.
        }
    }
}
