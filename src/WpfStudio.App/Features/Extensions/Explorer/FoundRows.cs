using System.Windows.Data;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Explorer;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// The rows for what a search found, each below the rows that lead to it.
/// </summary>
/// <param name="found">What was found.</param>
/// <param name="workshop">Is told what goes wrong in the rows.</param>
internal sealed class FoundRows(IReadOnlyList<FoundEntry> found, RowWorkshop workshop)
{
    // A tree that is scrolled asks again for the same node, and then must get the same rows.
    private readonly Dictionary<ExplorerNode, CompositeCollection> _rows = [];

    /// <summary>
    /// Whether there are any.
    /// </summary>
    public bool HasAny => found.Count > 0;

    /// <summary>
    /// Whether there are some below a project.
    /// </summary>
    /// <param name="projectPath">The project file. Null for the solution itself.</param>
    public bool HasAnyIn(string? projectPath) => In(projectPath).Any();

    /// <summary>
    /// What is below a node, and after it what was found there. Null when nothing was. What is in a folder or a file of a project hangs
    /// below the project, because the search may not show the folder.
    /// </summary>
    /// <param name="node">The node.</param>
    public CompositeCollection? Below(ExplorerNode node)
    {
        if (!node.IsSolution && !node.IsLoadedProject)
        {
            return null;
        }

        if (!_rows.TryGetValue(node, out var rows) && In(node.IsSolution ? null : node.Path).ToList() is { Count: > 0 } own)
        {
            rows =
            [
                new CollectionContainer { Collection = node.Children },
                new CollectionContainer { Collection = MakeRows(own, depth: 0) }
            ];
            _rows[node] = rows;
        }

        return rows;
    }

    private IEnumerable<FoundEntry> In(string? projectPath) => found.Where(entry => projectPath is null
        ? entry.Place.Kind == ExplorerItemKind.Solution
        : projectPath.Equals(entry.Place.ProjectPath ?? entry.Place.Path, StringComparison.OrdinalIgnoreCase) && entry.Place.Kind != ExplorerItemKind.Solution);

    private List<EntryRow> MakeRows(IEnumerable<FoundEntry> entries, int depth) =>
    [
        .. entries
            .Where(entry => entry.Steps.Count > depth)
            .GroupBy(entry => entry.Steps[depth], ReferenceEqualityComparer.Instance)
            .Select(group => MakeRow([.. group], depth))
    ];

    // What was found itself has everything below it, so that a folder can be looked into.
    private EntryRow MakeRow(List<FoundEntry> group, int depth)
    {
        var entry = group.First().Steps[depth];

        return group.Any(found => found.Steps.Count == depth + 1) ? new EntryRow(entry, workshop) : new EntryRow(entry, workshop, MakeRows(group, depth + 1));
    }
}
