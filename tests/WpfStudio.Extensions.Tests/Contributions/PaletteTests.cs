using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Menus;
using WpfStudio.Extensions.Packages;
using WpfStudio.Extensions.Translation;

namespace WpfStudio.Extensions.Tests.Contributions;

/// <summary>
/// Which commands of extensions can be run by name, away from their menu.
/// </summary>
public sealed class PaletteTests
{
    private static readonly Guid Package = new("11111111-2222-3333-4444-555555555555");
    private static readonly CommandKey Menu = new(Package, 1);
    private static readonly CommandKey Group = new(Package, 2);

    [Theory]
    [InlineData(CommandMenuKind.Context, false)]
    [InlineData(CommandMenuKind.Toolbar, true)]
    [InlineData(CommandMenuKind.ToolWindowToolbar, true)]
    public void CommandOfAnOwnMenuOnly(CommandMenuKind kind, bool isInPalette) =>
        Assert.Equal(isInPalette, IsInPalette(new CommandMenu(Menu, null, 0, kind, default, new CommandTexts("Mine"))));

    [Fact]
    public void CommandThatIsAlsoInAMenuOfTheWindow()
    {
        var context = new CommandMenu(Menu, null, 0, CommandMenuKind.Context, default, new CommandTexts("Mine"));

        Assert.True(IsInPalette(context, new CommandPlacement(Group, new CommandKey(CommandSets.ShellMenus, 0x7ABC), 0)));
    }

    [Fact]
    public void CommandWithoutAnyMenu() => Assert.True(IsInPalette(menu: null));

    [Fact]
    public void MenuThatContainsItself()
    {
        var loop = new CommandMenu(Menu, Group, 0, CommandMenuKind.Context, default, new CommandTexts("Mine"));

        Assert.False(IsInPalette(loop));
    }

    private static bool IsInPalette(CommandMenu? menu, params CommandPlacement[] placements)
    {
        var table = new CommandTable
        {
            Menus = menu is null ? [] : [menu],
            Groups = menu is null ? [] : [new CommandGroup(Group, Menu, 0)],
            Buttons = [new CommandButton(new CommandKey(Package, 3), menu is null ? null : Group, 0, default, default, null, new CommandTexts("Do it"))],
            Placements = placements
        };
        var registry = new ContributionRegistry(new WeakReferenceMessenger());
        registry.Add(new CommandTableTranslator("Sample", new PackageMenus(Package, table), new RecordingHandlers()).Translate());

        return registry.Commands.Single().IsInPalette;
    }
}
