using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Offers names of fruit for words that begin with "a".
/// </summary>
[Export(typeof(IAsyncCompletionSourceProvider))]
[Name("Fruit")]
[ContentType("text")]
internal sealed class FruitSource : IAsyncCompletionSourceProvider, IAsyncCompletionSource
{
    /// <inheritdoc/>
    public IAsyncCompletionSource GetOrCreate(ITextView textView) => this;

    /// <inheritdoc/>
    public CompletionStartData InitializeCompletion(CompletionTrigger trigger, SnapshotPoint triggerLocation, CancellationToken token = default)
    {
        var start = triggerLocation;
        while (start > 0 && char.IsLetter((start - 1).GetChar()))
        {
            start -= 1;
        }

        return start < triggerLocation && start.GetChar() == 'a'
            ? new CompletionStartData(CompletionParticipation.ProvidesItems, new SnapshotSpan(start, triggerLocation))
            : CompletionStartData.DoesNotParticipateInCompletion;
    }

    /// <inheritdoc/>
    public Task<CompletionContext> GetCompletionContextAsync(IAsyncCompletionSession session, CompletionTrigger trigger, SnapshotPoint triggerLocation, SnapshotSpan applicableToSpan, CancellationToken token = default) =>
        Task.FromResult(new CompletionContext([new CompletionItem("apricot", this), new CompletionItem("apple", this)]));

    /// <inheritdoc/>
    public Task<object> GetDescriptionAsync(IAsyncCompletionSession session, CompletionItem item, CancellationToken token = default) => Task.FromResult<object>($"{item.DisplayText} is a fruit");
}
