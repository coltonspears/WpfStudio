namespace WpfStudio.Extensibility.Explorer;

/// <summary>
/// An <see cref="IExplorerEntries"/> came or went, or has other lists than before. Solution Explorer asks all of them again.
/// </summary>
public sealed record ExplorerEntriesChangedMessage;
