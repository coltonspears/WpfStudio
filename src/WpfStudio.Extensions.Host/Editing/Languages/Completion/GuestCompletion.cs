using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Completion;

/// <summary>
/// What extensions would put into the list of one editor.
/// </summary>
/// <param name="view">The editor.</param>
/// <param name="parts">What it takes.</param>
internal sealed class GuestCompletion(EditorView view, GuestCompletions parts)
{
    private readonly Lazy<IReadOnlyList<IAsyncCompletionSource>> _sources =
        new(() => parts.Guests.Make(parts.Languages.Completions, view, provider => provider.GetOrCreate(view)));

    private readonly Lazy<IReadOnlyList<IAsyncCompletionCommitManager>> _commits =
        new(() => parts.Guests.Make(parts.Languages.Commits, view, provider => provider.GetOrCreate(view)));

    private CompletionSession? _session;

    /// <summary>
    /// The list that is open or about to open. Null when there is none.
    /// </summary>
    public CompletionSession? Session => _session is { IsDismissed: false } open ? open : null;

    /// <summary>
    /// Asks the extensions whether a list should open.
    /// </summary>
    /// <param name="trigger">Why it would.</param>
    /// <param name="location">The place of the caret.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The list, without any entries yet. Null when no extension has any.</returns>
    public CompletionSession? Begin(CompletionTrigger trigger, SnapshotPoint location, CancellationToken cancellationToken = default)
    {
        _session?.Dismiss();
        _session = Ask(trigger, location, cancellationToken);

        return _session;
    }

    /// <summary>
    /// Asks the extensions whether they have entries, without opening a list.
    /// </summary>
    /// <param name="trigger">Why they are asked.</param>
    /// <param name="location">The place.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public CompletionSession? Ask(CompletionTrigger trigger, SnapshotPoint location, CancellationToken cancellationToken = default)
    {
        List<IAsyncCompletionSource> sources = [];
        SnapshotSpan? span = null;
        foreach (var source in _sources.Value)
        {
            var start = parts.Guests.Guard.CallExtensionPoint(
                source,
                () => source.InitializeCompletion(trigger, location, cancellationToken),
                CompletionStartData.DoesNotParticipateInCompletion);
            if (start.ApplicableToSpan != default)
            {
                span ??= start.ApplicableToSpan;
            }

            if (start.Participation == CompletionParticipation.ExclusivelyProvidesItems)
            {
                sources = [source];
                break;
            }

            if (start.Participation == CompletionParticipation.ProvidesItems)
            {
                sources.Add(source);
            }
        }

        return span is { } place && sources.Count > 0 ? new CompletionSession(view, parts, new SessionStart(trigger, location, place, sources, _commits.Value)) : null;
    }

    /// <summary>
    /// The entries for a list.
    /// </summary>
    /// <param name="offset">The place.</param>
    /// <param name="typed">The character that opens it. Null when the user asks for it.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public async Task<CompletionOffer?> OfferAsync(int offset, char? typed, CancellationToken cancellationToken = default)
    {
        // A list that the character or an extension has just begun is this very one.
        var session = Session is { IsShown: false } begun && begun.Start.Location.Position == offset && begun.Start.Location.Snapshot == view.TextSnapshot
            ? begun
            : Begin(TriggerOf(typed), view.PointAt(offset), cancellationToken);
        if (session is null)
        {
            return null;
        }

        var items = await session.FindAsync(cancellationToken);
        if (items.Count == 0 || session.IsDismissed)
        {
            session.Dismiss();

            return null;
        }

        var span = session.ApplicableToSpan.GetSpan(view.TextSnapshot);

        return new CompletionOffer(span.Start, span.Length, items)
        {
            Listener = session
        };
    }

    /// <summary>
    /// Why a list opens.
    /// </summary>
    /// <param name="typed">The character that opens it. Null when the user asks for it.</param>
    public CompletionTrigger TriggerOf(char? typed) =>
        typed is { } character
            ? new CompletionTrigger(CompletionTriggerReason.Insertion, view.TextSnapshot, character)
            : new CompletionTrigger(CompletionTriggerReason.Invoke, view.TextSnapshot);
}
