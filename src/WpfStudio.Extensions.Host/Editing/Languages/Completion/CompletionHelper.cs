using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensions.Host.Editing.Sessions;

namespace WpfStudio.Extensions.Host.Editing.Languages.Completion;

/// <summary>
/// Gives the entries of extensions to WpfStudio's list.
/// </summary>
/// <param name="sessions">The editors that extensions have something to do with.</param>
internal sealed class CompletionHelper(IOpenSessions sessions) : ICompletionHelper
{
    /// <inheritdoc/>
    public bool Begins(CodePlace place, char typed)
    {
        if (sessions.Find(place.Path) is not { } session || session.Languages.Completions.Of(session.View) is not { } completion)
        {
            return false;
        }

        return completion.Begin(completion.TriggerOf(typed), session.View.PointAt(place.Offset), CancellationToken.None) is not null;
    }

    /// <inheritdoc/>
    public Task<CompletionOffer?> CompleteAsync(CodePlace place, char? typed, CancellationToken cancellationToken = default) =>
        sessions.Find(place.Path) is { } session && session.Languages.Completions.Of(session.View) is { } completion
            ? completion.OfferAsync(place.Offset, typed, cancellationToken)
            : Task.FromResult<CompletionOffer?>(null);
}
