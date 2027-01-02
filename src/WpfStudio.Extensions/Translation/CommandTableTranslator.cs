using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Menus;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Translation;

/// <summary>
/// Turns the command table of one package into commands and menus of WpfStudio.
/// </summary>
public sealed class CommandTableTranslator
{
    // Stands for a menu of Visual Studio that has no counterpart here.
    private const string Elsewhere = "";

    private readonly string _owner;
    private readonly PackageMenus _source;
    private readonly IExtensionHandlers _handlers;
    private readonly Dictionary<CommandKey, CommandMenu> _menus;
    private readonly ILookup<CommandKey, MenuParent> _parents;
    private readonly ILookup<CommandKey, CommandVisibility> _visibilities;
    private readonly ILookup<CommandKey, CommandKeyBinding> _keys;
    private readonly IconFinder _icons;

    /// <summary>
    /// Creates a translator.
    /// </summary>
    public CommandTableTranslator(string owner, PackageMenus source, IExtensionHandlers handlers)
    {
        _owner = owner;
        _source = source;
        _handlers = handlers;

        var table = source.Table;
        _menus = table.Menus.DistinctBy(menu => menu.Key).ToDictionary(menu => menu.Key);
        _visibilities = table.Visibilities.ToLookup(visibility => visibility.Key);
        _keys = table.KeyBindings.ToLookup(binding => binding.Key);
        _icons = new IconFinder(table.Icons);

        // An item has the parent in its own entry, and one more for each placement.
        _parents = table.Groups.Select(group => new MenuParent(group.Key, group.Parent, group.Priority))
            .Concat(table.Menus.Select(menu => new MenuParent(menu.Key, menu.Parent, menu.Priority)))
            .Concat(table.Buttons.Select(button => new MenuParent(button.Key, button.Parent, button.Priority)))
            .Concat(table.Placements.Select(placement => new MenuParent(placement.Key, placement.Parent, placement.Priority)))
            .Where(parent => parent.Parent is not null)
            .ToLookup(parent => parent.Item);
    }

    /// <summary>
    /// Translates the table.
    /// </summary>
    public ContributionSet Translate()
    {
        var commands = _source.Table.Buttons.DistinctBy(button => button.Key).ToDictionary(button => button.Key, Translate);
        var placements = new List<MenuPlacement>();

        foreach (var (key, command) in commands)
        {
            placements.AddRange(SlotsOf(key).Select(slot => new PlacedCommand(slot, command)));
        }

        foreach (var menu in _menus.Values.Where(menu => menu.Kind is CommandMenuKind.Menu or CommandMenuKind.MenuController or CommandMenuKind.MenuControllerLatched))
        {
            var contributed = new ContributedMenu(menu.Key.ToString(), MenuTitle.Of(menu.Texts), _owner);
            placements.AddRange(SlotsOf(menu.Key).Select(slot => new PlacedMenu(slot, contributed)));
        }

        return new ContributionSet
        {
            Commands = [.. commands.Values],
            Placements = placements
        };
    }

    private ContributedCommand Translate(CommandButton button)
    {
        var shownIn = _visibilities[button.Key].Select(visibility => visibility.Context).ToList();
        var handler = _handlers.ForCommand(new PackageCommand(_source.Package, button, shownIn));
        return new ContributedCommand(button.Key.ToString(), _owner, handler)
        {
            Title = MenuTitle.Of(button.Texts),
            Detail = MenuTitle.Plain(button.Texts.ToolTip),
            IsVisible = !button.Flags.HasFlag(CommandFlags.DefaultInvisible),
            IsEnabled = !button.Flags.HasFlag(CommandFlags.DefaultDisabled),
            Icon = _icons.Find(button.Icon),
            IsInPalette = !button.Flags.HasFlag(CommandFlags.DynamicItemStart) && CanRunAlone(button.Key),
            CanonicalName = button.Texts.CanonicalName.TrimStart('.'),
            Shortcuts = [.. _keys[button.Key].Select(ShortcutNames.Of).OfType<string>()]
        };
    }

    // An item stands in a group, and the group stands in one menu or in several.
    private IEnumerable<MenuSlot> SlotsOf(CommandKey item)
    {
        var slots = _parents[item].SelectMany(SlotsIn).ToList();
        var here = slots.Where(slot => slot.Place != Elsewhere).ToList();

        // What stands only in menus that WpfStudio doesn't have would be nowhere. In the Extensions menu it can be found.
        return here.Count > 0
            ? here
            : slots.Take(1).Select(slot => slot with { Place = MenuPlaces.Extensions });
    }

    private IEnumerable<MenuSlot> SlotsIn(MenuParent inGroup)
    {
        if (inGroup.Parent is not { } group)
        {
            yield break;
        }

        if (group.Set == CommandSets.ShellMenus)
        {
            yield return new MenuSlot(ShellMenus.PlaceOfGroup(group) ?? Elsewhere, group.ToString(), group.Id, inGroup.Priority);
            yield break;
        }

        foreach (var inMenu in _parents[group])
        {
            if (inMenu.Parent is { } menu)
            {
                yield return new MenuSlot(PlaceOf(menu), group.ToString(), inMenu.Priority, inGroup.Priority);
            }
        }
    }

    // A command that stands only in menus which the extension opens itself is about what was clicked there. Alone it can't work.
    private bool CanRunAlone(CommandKey command)
    {
        var above = AllAbove(command);

        return above.Any(IsOfWindow) || !above.Any(IsContextMenu);
    }

    private HashSet<CommandKey> AllAbove(CommandKey item)
    {
        var found = new HashSet<CommandKey>();
        var open = new Stack<CommandKey>([item]);
        while (open.TryPop(out var next))
        {
            foreach (var parent in _parents[next].Select(parent => parent.Parent).OfType<CommandKey>())
            {
                // A damaged table may put a menu into itself.
                if (found.Add(parent))
                {
                    open.Push(parent);
                }
            }
        }

        return found;
    }

    private bool IsOfWindow(CommandKey place) =>
        place.Set == CommandSets.ShellMenus
        || _menus.GetValueOrDefault(place) is { Kind: CommandMenuKind.Toolbar or CommandMenuKind.ToolWindowToolbar };

    private bool IsContextMenu(CommandKey place) => _menus.GetValueOrDefault(place) is { Kind: CommandMenuKind.Context };

    private string PlaceOf(CommandKey menu)
    {
        if (menu.Set == CommandSets.ShellMenus)
        {
            return ShellMenus.PlaceOfMenu(menu) ?? Elsewhere;
        }

        // Every toolbar of an extension shares WpfStudio's one row of added buttons.
        return _menus.TryGetValue(menu, out var own) && own.Kind == CommandMenuKind.Toolbar ? MenuPlaces.Toolbar : menu.ToString();
    }

    private sealed record MenuParent(CommandKey Item, CommandKey? Parent, int Priority);
}
