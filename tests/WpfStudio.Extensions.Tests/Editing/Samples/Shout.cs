using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Offers to write a line in capitals.
/// </summary>
[Export(typeof(ISuggestedActionsSourceProvider))]
[Name("Shout")]
[ContentType("text")]
internal sealed class Shout : ISuggestedActionsSourceProvider
{
    /// <inheritdoc/>
    public ISuggestedActionsSource CreateSuggestedActionsSource(ITextView textView, ITextBuffer textBuffer) => new Source(textBuffer);

    private sealed class Source(ITextBuffer buffer) : ISuggestedActionsSource
    {
        public event EventHandler<EventArgs>? SuggestedActionsChanged
        {
            add
            {
                // It always offers the same.
            }

            remove
            {
            }
        }

        public Task<bool> HasSuggestedActionsAsync(ISuggestedActionCategorySet requestedActionCategories, SnapshotSpan range, CancellationToken cancellationToken = default) =>
            Task.FromResult(range.Start.GetContainingLine().Length > 0);

        public IEnumerable<SuggestedActionSet> GetSuggestedActions(ISuggestedActionCategorySet requestedActionCategories, SnapshotSpan range, CancellationToken cancellationToken = default)
        {
            var line = range.Start.GetContainingLine();

            return line.Length > 0 ? [new SuggestedActionSet(PredefinedSuggestedActionCategoryNames.Refactoring, [new Action(buffer, line.Extent)])] : [];
        }

        public bool TryGetTelemetryId(out Guid telemetryId)
        {
            telemetryId = Guid.Empty;

            return false;
        }

        public void Dispose()
        {
            // It holds nothing.
        }
    }

    private sealed class Action(ITextBuffer buffer, SnapshotSpan line) : ISuggestedAction
    {
        public bool HasActionSets => false;

        public string DisplayText => "Shout this line";

        public ImageMoniker IconMoniker => default;

        public string? IconAutomationText => null;

        public string? InputGestureText => null;

        public bool HasPreview => false;

        public Task<IEnumerable<SuggestedActionSet>?> GetActionSetsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IEnumerable<SuggestedActionSet>?>(null);

        public Task<object?> GetPreviewAsync(CancellationToken cancellationToken = default) => Task.FromResult<object?>(null);

        public void Invoke(CancellationToken cancellationToken = default) => buffer.Replace(line, line.GetText().ToUpperInvariant());

        public bool TryGetTelemetryId(out Guid telemetryId)
        {
            telemetryId = Guid.Empty;

            return false;
        }

        public void Dispose()
        {
            // It holds nothing.
        }
    }
}
