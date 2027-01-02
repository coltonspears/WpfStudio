using Microsoft.VisualStudio.Extensibility.Commands;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Menus;
using WpfStudio.Extensions.Translation;
using CommandPlacement = Microsoft.VisualStudio.Extensibility.Commands.CommandPlacement;

namespace WpfStudio.Extensions.Host.NewModel.Commands;

/// <summary>
/// Puts the commands and menus of an extension where it wants them.
/// </summary>
internal sealed class ModelMenus
{
    private readonly string _extension;
    private readonly string _owner;
    private readonly ModelTexts _texts;
    private readonly Dictionary<Type, ContributedCommand> _commands;
    private readonly Dictionary<string, ContributedMenu> _menus = [];
    private readonly List<MenuPlacement> _placements = [];

    /// <summary>
    /// Places the commands that say themselves where they go.
    /// </summary>
    /// <param name="extension">The extension's id.</param>
    /// <param name="owner">Its name.</param>
    /// <param name="texts">Its texts.</param>
    /// <param name="commands">Its commands.</param>
    public ModelMenus(string extension, string owner, ModelTexts texts, IReadOnlyList<ModelCommand> commands)
    {
        _extension = extension;
        _owner = owner;
        _texts = texts;
        _commands = commands.ToDictionary(command => command.Command.GetType(), command => command.Contributed);
        foreach (var command in commands)
        {
            _placements.AddRange(SlotsOf(command.Command.CommandConfiguration.Placements).Select(slot => new PlacedCommand(slot, command.Contributed)));
        }
    }

    /// <summary>
    /// What goes where.
    /// </summary>
    public IReadOnlyList<MenuPlacement> Placements => _placements;

    /// <summary>
    /// The place that the buttons of a toolbar in a window have.
    /// </summary>
    /// <param name="extension">The extension's id.</param>
    /// <param name="toolbar">The toolbar.</param>
    public static string PlaceOf(string extension, ControlContainerConfiguration toolbar) => $"{extension}:{toolbar.DisplayName}";

    /// <summary>
    /// Adds the menus, groups and toolbars of the extension.
    /// </summary>
    /// <param name="described">What it describes, among other things.</param>
    /// <param name="inWindows">The toolbars that belong to its tool windows.</param>
    public void Add(IReadOnlyList<object> described, IReadOnlyList<ToolbarConfiguration> inWindows)
    {
        foreach (var menu in described.OfType<MenuConfiguration>())
        {
            var contributed = MenuOf(menu);
            _placements.AddRange(SlotsOf(menu.Placements).Select(slot => new PlacedMenu(slot, contributed)));
        }

        foreach (var toolbar in inWindows)
        {
            AddItems(PlaceOf(_extension, toolbar), toolbar.Items);
        }

        foreach (var toolbar in described.OfType<ToolbarConfiguration>().Where(toolbar => inWindows.All(inner => inner.DisplayName != toolbar.DisplayName)))
        {
            AddItems(MenuPlaces.Toolbar, toolbar.Items);
        }

        foreach (var group in described.OfType<CommandGroupConfiguration>())
        {
            AddPlaced(group);
        }
    }

    private void AddPlaced(CommandGroupConfiguration group)
    {
        foreach (var placement in group.Placements)
        {
            var place = placement switch
            {
                { Place.Length: > 0 }  => placement.Place,
                { Parent.Length: > 0 } => $"{_extension}:{placement.Parent}",
                _                      => ShellMenus.PlaceOfMenu(new CommandKey(placement.Set, (int)placement.Id)) ?? MenuPlaces.Extensions
            };
            AddGroup(place, $"{_extension}:{_placements.Count}", (int)placement.Priority, group);
        }
    }

    private void AddItems(string place, IReadOnlyList<ContainerChild> items)
    {
        // What stands between two lines or groups is a group of its own.
        var group = 0;
        for (var at = 0; at < items.Count; at++)
        {
            switch (items[at])
            {
                case { IsSeparator: true }:
                    group++;
                    break;
                case { CommandGroup: { } inner }:
                    group++;
                    AddGroup(place, $"{_extension}:{group}", group, inner);
                    group++;
                    break;
                default:
                    AddItem(new MenuSlot(place, $"{_extension}:{group}", group, at), items[at]);
                    break;
            }
        }
    }

    private void AddGroup(string place, string name, int order, CommandGroupConfiguration group)
    {
        var children = group.Children ?? [];
        for (var at = 0; at < children.Length; at++)
        {
            AddItem(new MenuSlot(place, name, order, at), children[at]);
        }
    }

    private void AddItem(MenuSlot slot, ContainerChild item)
    {
        if (item.Submenu is { } menu)
        {
            _placements.Add(new PlacedMenu(slot, MenuOf(menu)));
        }
        else if (item.CommandType is { } type && _commands.TryGetValue(type, out var command))
        {
            _placements.Add(new PlacedCommand(slot, command));
        }
    }

    // The property that describes a menu makes a new object each time it is read, so menus are told apart by their names.
    private ContributedMenu MenuOf(MenuConfiguration menu)
    {
        if (!_menus.TryGetValue(menu.DisplayName, out var contributed))
        {
            contributed = new ContributedMenu(PlaceOf(_extension, menu), MenuTitle.Plain(_texts.Of(menu.DisplayName)), _owner);
            _menus.Add(menu.DisplayName, contributed);
            AddItems(contributed.Id, menu.Items);
        }

        return contributed;
    }

    private IEnumerable<MenuSlot> SlotsOf(CommandPlacement[]? placements)
    {
        foreach (var placement in placements ?? [])
        {
            if (placement.Place.Length > 0)
            {
                yield return new MenuSlot(placement.Place, _extension, 0, placement.Priority);
            }
            else
            {
                var group = new CommandKey(placement.Set, (int)placement.Id);
                yield return new MenuSlot(ShellMenus.PlaceOfGroup(group) ?? MenuPlaces.Extensions, group.ToString(), group.Id, placement.Priority);
            }
        }
    }
}
