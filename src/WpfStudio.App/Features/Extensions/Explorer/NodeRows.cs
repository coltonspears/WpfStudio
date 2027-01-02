using System.Windows.Data;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Explorer;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// What is below a node of the tree, with the rows of extensions around the node's own children.
/// </summary>
internal sealed class NodeRows
{
    private readonly IReadOnlyList<EntryRows> _lists;

    /// <summary>
    /// Creates the rows.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="lists">What extensions add to it.</param>
    /// <param name="workshop">Makes the rows.</param>
    public NodeRows(ExplorerNode node, IReadOnlyList<IEntryList> lists, RowWorkshop workshop)
    {
        _lists = [.. lists.Select(list => new EntryRows(list, workshop))];
        Add(EntryPlace.First);
        Rows.Add(new CollectionContainer { Collection = node.Children });
        Add(EntryPlace.Last);
    }

    /// <summary>
    /// Everything below the node.
    /// </summary>
    public CompositeCollection Rows { get; } = [];

    /// <summary>
    /// Whether these are the rows for some lists.
    /// </summary>
    /// <param name="lists">The lists.</param>
    public bool IsOf(IReadOnlyList<IEntryList> lists) => lists.SequenceEqual(_lists.Select(rows => rows.List), ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Makes the rows, because the node is open.
    /// </summary>
    public void Open()
    {
        foreach (var rows in _lists)
        {
            rows.Open();
        }
    }

    private void Add(EntryPlace place)
    {
        foreach (var rows in _lists.Where(rows => rows.List.Place == place))
        {
            Rows.Add(new CollectionContainer { Collection = rows.Rows });
        }
    }
}
