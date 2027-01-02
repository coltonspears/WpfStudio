namespace WpfStudio.Extensibility.Languages.Lenses;

/// <summary>
/// What shows after a click on the text above a declaration.
/// </summary>
/// <param name="Columns">The columns of a table.</param>
/// <param name="Entries">Its rows.</param>
public sealed record LensDetails(IReadOnlyList<LensColumn> Columns, IReadOnlyList<LensEntry> Entries)
{
    /// <summary>
    /// Elements that the extension has drawn.
    /// </summary>
    public IReadOnlyList<object> Drawings { get; init; } = [];

    /// <summary>
    /// The commands below.
    /// </summary>
    public IReadOnlyList<LensCommand> Commands { get; init; } = [];
}
