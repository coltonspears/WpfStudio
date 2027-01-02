namespace WpfStudio.Extensibility.Languages;

/// <summary>
/// Knows what to say about the code under the pointer.
/// </summary>
public interface IHoverHelper
{
    /// <summary>
    /// Finds what to say.
    /// </summary>
    /// <param name="place">The place under the pointer.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>Texts, <see cref="MarkdownText"/>s and elements of the window, one below the other.</returns>
    Task<IReadOnlyList<object>> DescribeAsync(CodePlace place, CancellationToken cancellationToken = default);
}
