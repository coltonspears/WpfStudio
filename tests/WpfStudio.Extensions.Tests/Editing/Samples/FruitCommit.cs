using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Takes names of fruit at a full stop, and writes apricots in capitals.
/// </summary>
[Export(typeof(IAsyncCompletionCommitManagerProvider))]
[Name("Fruit commit")]
[ContentType("text")]
internal sealed class FruitCommit : IAsyncCompletionCommitManagerProvider, IAsyncCompletionCommitManager
{
    /// <inheritdoc/>
    public IEnumerable<char> PotentialCommitCharacters => ['.'];

    /// <inheritdoc/>
    public IAsyncCompletionCommitManager GetOrCreate(ITextView textView) => this;

    /// <inheritdoc/>
    public bool ShouldCommitCompletion(IAsyncCompletionSession session, SnapshotPoint location, char typedChar, CancellationToken token = default) => typedChar == '.';

    /// <inheritdoc/>
    public CommitResult TryCommit(IAsyncCompletionSession session, ITextBuffer buffer, CompletionItem item, char typedChar, CancellationToken token = default)
    {
        if (item.InsertText != "apricot")
        {
            return CommitResult.Unhandled;
        }

        buffer.Replace(session.ApplicableToSpan.GetSpan(buffer.CurrentSnapshot), "APRICOT");

        return new CommitResult(isHandled: true, CommitBehavior.SuppressFurtherTypeCharCommandHandlers);
    }
}
