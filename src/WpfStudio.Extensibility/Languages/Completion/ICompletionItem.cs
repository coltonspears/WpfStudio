using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensibility.Languages.Completion;

/// <summary>
/// Something that could be typed.
/// </summary>
public interface ICompletionItem
{
    /// <summary>
    /// What the list shows.
    /// </summary>
    string Text { get; }

    /// <summary>
    /// What is compared with the typed text.
    /// </summary>
    string FilterText { get; }

    /// <summary>
    /// What stands beside it, such as where it comes from. Null for nothing.
    /// </summary>
    string? Note { get; }

    /// <summary>
    /// What kind of symbol it is, such as "method". Null when that isn't known.
    /// </summary>
    string? Kind { get; }

    /// <summary>
    /// Its picture. Null for that of its kind.
    /// </summary>
    ContributedIcon? Icon { get; }

    /// <summary>
    /// Whether it is what the user most likely wants.
    /// </summary>
    bool IsPreferred { get; }

    /// <summary>
    /// Whether the entry is taken when this character is typed, in addition to those that take any entry.
    /// </summary>
    /// <param name="typed">The character.</param>
    bool IsTakenBy(char typed);

    /// <summary>
    /// Says more about it.
    /// </summary>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>A text, a <see cref="MarkdownText"/> or an element of the window. Null for nothing.</returns>
    Task<object?> DescribeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts it into the text.
    /// </summary>
    /// <param name="start">Where the text begins that it replaces.</param>
    /// <param name="length">How long it is by now.</param>
    /// <param name="typed">The character that took it. Null for Tab, Enter and a click.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>What to change.</returns>
    Task<CompletionChange> AcceptAsync(int start, int length, char? typed, CancellationToken cancellationToken = default);
}
