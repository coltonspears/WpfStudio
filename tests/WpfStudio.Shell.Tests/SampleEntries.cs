using WpfStudio.Extensibility.Explorer;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// An extension with entries below the solution and below one project.
/// </summary>
internal sealed class SampleEntries : IExplorerEntries
{
    public EntryList Solution { get; } = new(EntryPlace.First);

    public EntryList Project { get; } = new();

    /// <summary>
    /// The project that has entries.
    /// </summary>
    public string ProjectPath { get; set; } = "";

    public IReadOnlyList<FoundEntry> Found { get; set; } = [];

    public Exception? Error { get; set; }

    public IReadOnlyList<IEntryList> EntriesBelow(ExplorerItem item) => item switch
    {
        _ when Error is not null                                         => throw Error,
        { Kind: ExplorerItemKind.Solution }                              => [Solution],
        { Kind: ExplorerItemKind.Project } when item.Path == ProjectPath => [Project],
        _                                                                => []
    };

    public Task<IReadOnlyList<FoundEntry>> FindAsync(string text, CancellationToken cancellationToken = default) => Error is null ? Task.FromResult(Found) : throw Error;
}
