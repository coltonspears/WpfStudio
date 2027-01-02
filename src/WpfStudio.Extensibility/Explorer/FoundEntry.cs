namespace WpfStudio.Extensibility.Explorer;

/// <summary>
/// An entry that a search found, with the way to it.
/// </summary>
/// <param name="Place">The row of Solution Explorer that it is below.</param>
/// <param name="Steps">The entries from that row down to the one that was found, which is the last.</param>
public sealed record FoundEntry(ExplorerItem Place, IReadOnlyList<ExplorerEntry> Steps);
