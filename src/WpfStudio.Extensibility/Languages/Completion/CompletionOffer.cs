namespace WpfStudio.Extensibility.Languages.Completion;

/// <summary>
/// What could be typed at a place.
/// </summary>
/// <param name="Start">Where the text begins that an entry replaces.</param>
/// <param name="Length">How long it is so far.</param>
/// <param name="Items">The entries, the best first.</param>
public sealed record CompletionOffer(int Start, int Length, IReadOnlyList<ICompletionItem> Items)
{
    /// <summary>
    /// Whether there are more entries than these, so that it takes another question once more is typed.
    /// </summary>
    public bool IsCut { get; init; }

    /// <summary>
    /// Follows what becomes of the entries. Null when nobody cares.
    /// </summary>
    public ICompletionListener? Listener { get; init; }
}
