using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// A row of buttons that extensions add: the one of the window, or the one of a pane.
/// </summary>
/// <param name="place">The place that the buttons have.</param>
/// <param name="registry">What extensions add.</param>
/// <param name="runItem">Runs the command of a button.</param>
public sealed partial class ContributedToolbarViewModel(string place, IContributionRegistry registry, IAsyncRelayCommand<ContributedCommand> runItem) : ObservableObject
{
    /// <summary>
    /// The buttons, menus and lines.
    /// </summary>
    public ObservableCollection<MenuNode> Nodes { get; } = [];

    /// <summary>
    /// Whether there is anything in the row.
    /// </summary>
    [ObservableProperty]
    public partial bool HasNodes { get; private set; }

    /// <summary>
    /// Runs the command of a button.
    /// </summary>
    public IAsyncRelayCommand<ContributedCommand> RunItemCommand => runItem;

    /// <summary>
    /// Brings the buttons up to date. The row is filled again only when it holds something else, so a button under the pointer stays.
    /// </summary>
    [RelayCommand]
    private void Refresh()
    {
        var nodes = registry.MenuAt(place);
        if (!nodes.SequenceEqual(Nodes, NodeComparer.Instance))
        {
            Nodes.Clear();
            foreach (var node in nodes)
            {
                Nodes.Add(node);
            }
        }

        HasNodes = Nodes.Count > 0;
    }

    private sealed class NodeComparer : IEqualityComparer<MenuNode>
    {
        public static NodeComparer Instance { get; } = new();

        public bool Equals(MenuNode? x, MenuNode? y) => (x, y) switch
        {
            (SubmenuNode first, SubmenuNode second) => first.Menu == second.Menu,
            _                                       => object.Equals(x, y)
        };

        public int GetHashCode(MenuNode node) => node is SubmenuNode submenu ? submenu.Menu.GetHashCode() : node.GetHashCode();
    }
}
