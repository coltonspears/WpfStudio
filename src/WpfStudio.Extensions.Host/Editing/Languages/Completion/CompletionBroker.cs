using System.Collections.Immutable;
using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Editing.Languages.Completion;

/// <summary>
/// Opens WpfStudio's list for extensions, and tells them about it.
/// </summary>
[Export(typeof(IAsyncCompletionBroker))]
internal sealed class CompletionBroker : IAsyncCompletionBroker
{
    /// <inheritdoc/>
    public event EventHandler<CompletionTriggeredEventArgs>? CompletionTriggered;

    /// <summary>
    /// The lists in each editor.
    /// </summary>
    [Import]
    public required GuestCompletions Completions { get; init; }

    /// <summary>
    /// Runs WpfStudio's own commands.
    /// </summary>
    [Import]
    public required CommandRouter Router { get; init; }

    /// <inheritdoc/>
    public bool IsCompletionActive(ITextView textView) => GetSession(textView) is not null;

    /// <inheritdoc/>
    public bool IsCompletionSupported(IContentType contentType) => Completions.Languages.Completions.Any(part => part.Metadata.Kinds.Any(contentType.IsOfType));

    /// <inheritdoc/>
    public bool IsCompletionSupported(IContentType contentType, ITextViewRoleSet roles) =>
        Completions.Languages.Completions.Any(part => part.Metadata.Kinds.Any(contentType.IsOfType) && (part.Metadata.Roles.Count == 0 || roles.ContainsAny(part.Metadata.Roles)));

    /// <inheritdoc/>
    public IAsyncCompletionSession? GetSession(ITextView textView) => Completions.Of(textView)?.Session;

    /// <inheritdoc/>
    public IAsyncCompletionSession? TriggerCompletion(ITextView textView, CompletionTrigger trigger, SnapshotPoint triggerLocation, CancellationToken token = default)
    {
        if (Completions.Of(textView)?.Begin(trigger, triggerLocation, token) is not { } session)
        {
            return null;
        }

        // WpfStudio's list asks for the entries and finds this session waiting for it.
        Router.RunByName("Edit.CompleteWord", argument: null);
        Completions.Guests.Guard.RaiseEvent(this, CompletionTriggered, new CompletionTriggeredEventArgs(session, textView));

        return session;
    }

    /// <inheritdoc/>
    public async Task<AggregatedCompletionContext> GetAggregatedCompletionContextAsync(
        ITextView textView,
        CompletionTrigger trigger,
        SnapshotPoint triggerLocation,
        CancellationToken token = default)
    {
        if (Completions.Of(textView)?.Ask(trigger, triggerLocation, token) is not { } session)
        {
            return AggregatedCompletionContext.Empty;
        }

        var items = await session.FindAsync(token);

        return new AggregatedCompletionContext(new CompletionContext(items.Select(item => item.Item).ToImmutableArray()), session);
    }
}
