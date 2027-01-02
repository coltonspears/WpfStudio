using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using WpfStudio.Extensibility;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// Collects what an extension made for WpfStudio adds.
/// </summary>
/// <param name="id">The extension's id.</param>
/// <param name="name">Its name.</param>
/// <param name="folder">Its folder.</param>
/// <param name="parts">What it is connected to.</param>
internal sealed class StudioBuilder(string id, string name, string folder, StudioParts parts) : IStudioBuilder
{
    // One group for the panes of all extensions, so that the View menu has them together.
    private const string PanesGroup = "WpfStudio.Extension.Panes";

    private readonly Collection<Type> _parts = [];
    private readonly List<MenuPlacement> _menus = [];
    private readonly List<Func<IServiceProvider, ContributionSet>> _contributions = [];
    private int _order;

    /// <inheritdoc/>
    public string Id => id;

    /// <inheritdoc/>
    public string Name => name;

    /// <inheritdoc/>
    public string Folder => folder;

    /// <inheritdoc/>
    public IServiceCollection Services { get; } = new ServiceCollection();

    /// <summary>
    /// The parts to make at once.
    /// </summary>
    public IReadOnlyCollection<Type> Parts => _parts;

    /// <inheritdoc/>
    public string AddMenu(string title, string place = MenuPlaces.Extensions)
    {
        var menu = new ContributedMenu($"{id}:menu:{title}", title, name);
        _menus.Add(new PlacedMenu(SlotAt(place, id), menu));

        return menu.Id;
    }

    /// <inheritdoc/>
    public void AddCommand<TCommand>(CommandOptions options)
        where TCommand : class, ICommandHandler
    {
        Services.TryAddSingleton<TCommand>();
        var slots = options.Places.Select(place => SlotAt(place, $"{id}:{options.Group}")).ToList();
        _contributions.Add(services => SetOf(
            new ContributedCommand($"{id}:{typeof(TCommand).FullName}", name, new LateCommand(services.GetRequiredService<TCommand>))
            {
                Title = options.Title,
                Detail = options.Detail,
                Icon = IconOf(options.Icon),
                Shortcuts = ShortcutsOf(options.Shortcut),
                CanonicalName = typeof(TCommand).FullName ?? ""
            },
            slots));
    }

    /// <inheritdoc/>
    public void AddPane<TView, TViewModel>(PaneOptions options)
        where TView : class
        where TViewModel : class
    {
        Services.TryAddSingleton<TViewModel>();
        var pane = PaneIds.Of<TView>();
        var slot = SlotAt(MenuPlaces.View, PanesGroup);
        _contributions.Add(services => new ContributionSet
        {
            Panes = [new ContributedPane(pane, options.Title, name, options.Side, new StudioPane(() => MakeView<TView, TViewModel>(services)))]
        });
        _contributions.Add(services => SetOf(
            new ContributedCommand($"{pane}:show", name, new ShowPaneCommand(services, pane))
            {
                Title = options.Title,
                Icon = IconOf(options.Icon),
                Shortcuts = ShortcutsOf(options.Shortcut)
            },
            [slot]));
    }

    /// <inheritdoc/>
    public void AddSettings<TSettings>(string title)
        where TSettings : class, new()
    {
        var file = new StudioSettings<TSettings>(parts.Options.Value.Data, id);
        Services.TryAddSingleton<IOptions<TSettings>>(file);
        AddPage(title, services => new SettingsPage<TSettings>(file, services.GetRequiredService<IMessenger>()));
    }

    /// <inheritdoc/>
    public void AddOptionsPage<TPage>(string title)
        where TPage : class, IOptionsPageHandler
    {
        Services.TryAddSingleton<TPage>();
        AddPage(title, services => services.GetRequiredService<TPage>());
    }

    /// <inheritdoc/>
    public void AddPart<TPart>()
        where TPart : class
    {
        Services.TryAddSingleton<TPart>();
        if (!_parts.Contains(typeof(TPart)))
        {
            _parts.Add(typeof(TPart));
        }
    }

    /// <summary>
    /// What the window gets.
    /// </summary>
    /// <param name="services">Makes the extension's objects.</param>
    public ContributionSet Build(IServiceProvider services)
    {
        var sets = _contributions.Select(contribution => contribution(services)).ToList();

        return new ContributionSet
        {
            Commands = [.. sets.SelectMany(set => set.Commands)],
            Placements = [.. _menus, .. sets.SelectMany(set => set.Placements)],
            Panes = [.. sets.SelectMany(set => set.Panes)],
            OptionsPages = [.. sets.SelectMany(set => set.OptionsPages)]
        };
    }

    private void AddPage(string title, Func<IServiceProvider, IOptionsPageHandler> make) => _contributions.Add(services => new ContributionSet
    {
        OptionsPages = [new ContributedOptionsPage($"{id}:options:{title}", name, title, name, make(services))]
    });

    // What was added first comes first, and the same goes for the groups.
    private MenuSlot SlotAt(string place, string group)
    {
        var order = _order++;

        return new MenuSlot(place, group, order, order);
    }

    private static ContributionSet SetOf(ContributedCommand command, IEnumerable<MenuSlot> slots) => new()
    {
        Commands = [command],
        Placements = [.. slots.Select(slot => new PlacedCommand(slot, command))]
    };

    private static ContributedIcon? IconOf(string icon) => icon.Length == 0 ? null : new ContributedIcon { Glyph = icon };

    private static IReadOnlyList<string> ShortcutsOf(string shortcut) => shortcut.Length == 0 ? [] : [shortcut];

    private static object MakeView<TView, TViewModel>(IServiceProvider services)
        where TView : class
        where TViewModel : class
    {
        var view = ActivatorUtilities.GetServiceOrCreateInstance<TView>(services);
        if (view is FrameworkElement element)
        {
            element.DataContext = services.GetRequiredService<TViewModel>();
        }

        return view;
    }
}
