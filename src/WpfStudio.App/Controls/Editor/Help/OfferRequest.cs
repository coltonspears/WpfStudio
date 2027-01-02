using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// The question to extensions about what could be typed. It runs beside WpfStudio's own search and doesn't hold that up for long.
/// </summary>
internal sealed class OfferRequest : IDisposable
{
    private static readonly TimeSpan s_patience = TimeSpan.FromMilliseconds(300);

    private readonly CancellationTokenSource _limit;
    private readonly Task<IReadOnlyList<CompletionOffer>> _answers;

    private OfferRequest(CancellationTokenSource limit, Task<IReadOnlyList<CompletionOffer>> answers)
    {
        _limit = limit;
        _answers = answers;
    }

    /// <summary>
    /// Asks.
    /// </summary>
    /// <param name="help">Who to ask. Null for nobody.</param>
    /// <param name="place">The place.</param>
    /// <param name="typed">The character that opens the list. Null when the user asks for it.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public static OfferRequest Begin(ICodeHelp? help, CodePlace place, char? typed, CancellationToken cancellationToken = default)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        return new OfferRequest(limit, help?.CompleteAsync(place, typed, limit.Token) ?? Task.FromResult<IReadOnlyList<CompletionOffer>>([]));
    }

    /// <summary>
    /// Waits for the answers.
    /// </summary>
    /// <param name="start">Where WpfStudio's own entries begin, which wait only a moment for others. Null when there are none.</param>
    public async Task<OfferedEntries> FinishAsync(int? start)
    {
        if (start is not null && !_answers.IsCompleted)
        {
            _limit.CancelAfter(s_patience);
        }

        return OfferedEntries.Join(await _answers, start);
    }

    /// <inheritdoc/>
    public void Dispose() => _limit.Dispose();
}
