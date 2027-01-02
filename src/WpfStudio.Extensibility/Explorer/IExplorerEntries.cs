namespace WpfStudio.Extensibility.Explorer;

/// <summary>
/// Adds rows to Solution Explorer. Made known with <see cref="IStudioBuilder.AddPart{TPart}"/>.
/// </summary>
public interface IExplorerEntries
{
    /// <summary>
    /// What to add below a row. Asked for each row when it comes into sight, on the UI thread, so it has to be quick. Give the same list
    /// for the same row each time.
    /// </summary>
    /// <param name="item">The row.</param>
    /// <returns>The lists, which can be empty and get entries later. None for a row that never has any.</returns>
    IReadOnlyList<IEntryList> EntriesBelow(ExplorerItem item);

    /// <summary>
    /// Looks for entries while the user types into the search box of Solution Explorer.
    /// </summary>
    /// <param name="text">What the user typed.</param>
    /// <param name="cancellationToken">Ends the search, because the user has typed on.</param>
    /// <returns>The entries whose text contains it.</returns>
    Task<IReadOnlyList<FoundEntry>> FindAsync(string text, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<FoundEntry>>([]);
}
