using CommunityToolkit.Mvvm.Messaging;

namespace WpfStudio.Extensibility.Contributions;

/// <inheritdoc cref="IContributionRegistry"/>
public sealed class ContributionRegistry : IContributionRegistry
{
    private readonly Dictionary<string, ContributedCommand> _commands = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ContributedPane> _panes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ContributedOptionsPage> _optionsPages = [];
    private readonly List<MenuPlacement> _placements = [];
    private readonly IMessenger _messenger;

    /// <summary>
    /// Creates an empty registry.
    /// </summary>
    public ContributionRegistry(IMessenger messenger)
    {
        _messenger = messenger;
    }

    /// <inheritdoc/>
    public IReadOnlyCollection<ContributedCommand> Commands => _commands.Values;

    /// <inheritdoc/>
    public IReadOnlyCollection<ContributedPane> Panes => _panes.Values;

    /// <inheritdoc/>
    public IReadOnlyCollection<ContributedOptionsPage> OptionsPages => _optionsPages;

    /// <inheritdoc/>
    public IDisposable Add(ContributionSet set)
    {
        // The first one to take an id keeps it, so a second extension cannot replace the commands of another.
        var commands = set.Commands.Where(command => _commands.TryAdd(command.Id, command)).ToList();
        var panes = set.Panes.Where(pane => _panes.TryAdd(pane.Id, pane)).ToList();
        _optionsPages.AddRange(set.OptionsPages);
        _placements.AddRange(set.Placements);
        _messenger.Send(new ContributionsChangedMessage());
        return new Added(this, set, commands, panes);
    }

    /// <inheritdoc/>
    public ContributedCommand? FindCommand(string id) => _commands.GetValueOrDefault(id);

    /// <inheritdoc/>
    public ContributedPane? FindPane(string id) => _panes.GetValueOrDefault(id);

    /// <inheritdoc/>
    public IReadOnlyList<MenuNode> MenuAt(string place) => MenuAt(place, []);

    private List<MenuNode> MenuAt(string place, HashSet<string> opened)
    {
        var nodes = new List<MenuNode>();

        // A menu that holds itself would never end.
        if (!opened.Add(place))
        {
            return nodes;
        }

        var groups = _placements
            .Where(placement => string.Equals(placement.Slot.Place, place, StringComparison.OrdinalIgnoreCase))
            .GroupBy(placement => placement.Slot.Group)
            .OrderBy(group => group.Min(placement => placement.Slot.GroupOrder));

        foreach (var group in groups)
        {
            var items = group
                .OrderBy(placement => placement.Slot.Order)
                .SelectMany(placement => NodesOf(placement, opened))
                .ToList();

            if (items.Count > 0 && nodes.Count > 0)
            {
                nodes.Add(new SeparatorNode());
            }

            nodes.AddRange(items);
        }

        opened.Remove(place);
        return nodes;
    }

    private IEnumerable<MenuNode> NodesOf(MenuPlacement placement, HashSet<string> opened)
    {
        switch (placement)
        {
            case PlacedMenu placed when MenuAt(placed.Menu.Id, opened) is { Count: > 0 } items:
                yield return new SubmenuNode(placed.Menu, items);
                break;

            case PlacedCommand placed:
                foreach (var command in placed.Command.Expand())
                {
                    command.Refresh();
                    if (command.IsVisible)
                    {
                        yield return new CommandNode(command);
                    }
                }

                break;
        }
    }

    private void Remove(Added added)
    {
        foreach (var command in added.Commands)
        {
            _commands.Remove(command.Id);
        }

        foreach (var pane in added.Panes)
        {
            _panes.Remove(pane.Id);
        }

        _optionsPages.RemoveAll(added.Set.OptionsPages.Contains);
        _placements.RemoveAll(added.Set.Placements.Contains);
        _messenger.Send(new ContributionsChangedMessage());
    }

    private sealed class Added : IDisposable
    {
        private readonly ContributionRegistry _registry;
        private bool _isRemoved;

        public Added(ContributionRegistry registry, ContributionSet set, IReadOnlyList<ContributedCommand> commands, IReadOnlyList<ContributedPane> panes)
        {
            _registry = registry;
            Set = set;
            Commands = commands;
            Panes = panes;
        }

        public ContributionSet Set { get; }

        public IReadOnlyList<ContributedCommand> Commands { get; }

        public IReadOnlyList<ContributedPane> Panes { get; }

        public void Dispose()
        {
            if (_isRemoved)
            {
                return;
            }

            _isRemoved = true;
            _registry.Remove(this);
        }
    }
}
