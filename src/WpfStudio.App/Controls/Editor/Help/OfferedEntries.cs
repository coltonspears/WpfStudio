using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// The entries that extensions add to one list.
/// </summary>
/// <param name="start">Where the text begins that an entry replaces.</param>
/// <param name="length">How long it is so far.</param>
/// <param name="offers">What each of them offers.</param>
internal sealed class OfferedEntries(int start, int length, IReadOnlyList<CompletionOffer> offers)
{
    /// <summary>
    /// No entries.
    /// </summary>
    public static OfferedEntries None { get; } = new(0, 0, []);

    /// <summary>
    /// Where the text begins that an entry replaces.
    /// </summary>
    public int Start => start;

    /// <summary>
    /// Where that text ends.
    /// </summary>
    public int End => start + length;

    /// <summary>
    /// The entries, the best of each extension first.
    /// </summary>
    public IReadOnlyList<ICompletionItem> Items { get; } = [.. offers.SelectMany(offer => offer.Items)];

    /// <summary>
    /// Whether there are more, so that it takes another question once more is typed.
    /// </summary>
    public bool IsCut => offers.Any(offer => offer.IsCut);

    /// <summary>
    /// Puts offers together that replace the same text. Whoever offers something else is told that it isn't shown.
    /// </summary>
    /// <param name="offers">The offers.</param>
    /// <param name="start">Where the text has to begin. Null to take the first offer's place.</param>
    public static OfferedEntries Join(IReadOnlyList<CompletionOffer> offers, int? start)
    {
        var first = offers.FirstOrDefault(offer => start is null || offer.Start == start);
        foreach (var other in offers.Where(offer => offer.Start != first?.Start))
        {
            other.Listener?.OnGone();
        }

        return first is null ? None : new OfferedEntries(first.Start, first.Length, [.. offers.Where(offer => offer.Start == first.Start)]);
    }

    /// <summary>
    /// The list is on the screen.
    /// </summary>
    /// <param name="list">The list.</param>
    public void Show(IShownCompletion list)
    {
        foreach (var offer in offers)
        {
            offer.Listener?.OnShown(list);
        }
    }

    /// <summary>
    /// The list is gone, or never came.
    /// </summary>
    public void Drop()
    {
        foreach (var offer in offers)
        {
            offer.Listener?.OnGone();
        }
    }
}
