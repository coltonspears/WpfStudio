using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Keymap;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Keymap;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// The commands that extensions add: runs them, and supplies the menus, the toolbar, the palette and the keymap with them.
/// </summary>
public sealed partial class ContributedCommandsViewModel : ObservableRecipient, IRecipient<ContributionsChangedMessage>
{
    private const string RunPath = "Features.Extensions.Added.Commands.RunCommand";

    private readonly IContributionRegistry _registry;
    private readonly KeymapService _keymap;

    /// <summary>
    /// Creates the view model.
    /// </summary>
    public ContributedCommandsViewModel(IContributionRegistry registry, KeymapService keymap, IMessenger messenger)
        : base(messenger)
    {
        _registry = registry;
        _keymap = keymap;
        Toolbar = ToolbarAt(MenuPlaces.Toolbar);
        IsActive = true;
    }

    /// <summary>
    /// The row of added buttons in the window.
    /// </summary>
    public ContributedToolbarViewModel Toolbar { get; }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task RunAsync(string? id) => id is not null && _registry.FindCommand(id) is { } command ? RunItemAsync(command) : Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RunItemAsync(ContributedCommand? command)
    {
        if (command is null)
        {
            return;
        }

        try
        {
            await command.RunAsync();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Messenger.Send(new ExtensionTroubleMessage(command.Owner, error));
        }

        Toolbar.RefreshCommand.Execute(null);
    }

    /// <summary>
    /// What to show at a place in the menus now.
    /// </summary>
    public IReadOnlyList<MenuNode> MenuAt(string place) => _registry.MenuAt(place);

    /// <summary>
    /// Makes a row of the buttons that extensions have for a place.
    /// </summary>
    public ContributedToolbarViewModel ToolbarAt(string place) => new(place, _registry, RunItemCommand);

    /// <summary>
    /// The keys that run a command now, as menus show them.
    /// </summary>
    public string ShortcutOf(ContributedCommand command) =>
        string.Join(" · ", _keymap.Map.Current(ShortcutCatalog.CommandId(RunPath, command.Id)));

    /// <summary>
    /// The commands for the command palette.
    /// </summary>
    public IEnumerable<PaletteEntry> PaletteEntries()
    {
        foreach (var command in _registry.Commands.Where(command => command.IsInPalette))
        {
            command.Refresh();
            if (command.IsVisible && command.IsEnabled)
            {
                yield return new PaletteEntry(
                    command.Title,
                    command.Owner,
                    () => RunItemCommand.ExecuteAsync(command),
                    Category: "Extensions",
                    Shortcut: ShortcutOf(command),
                    Icon: command.Icon is { Glyph.Length: > 0 } icon ? icon.Glyph : "Plug");
            }
        }
    }

    /// <inheritdoc/>
    public void Receive(ContributionsChangedMessage message)
    {
        _keymap.SetAdded([.. _registry.Commands.Select(ToAdded)]);
        Toolbar.RefreshCommand.Execute(null);
    }

    private static AddedShortcuts ToAdded(ContributedCommand command) =>
        new(ShortcutCatalog.CommandId(RunPath, command.Id), command.Title, command.Owner, [.. command.Shortcuts.Select(Shortcut.Parse).OfType<Shortcut>()]);
}
