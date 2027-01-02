using Microsoft.VisualStudio.OLE.Interop;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Host.Packages;
using WpfStudio.Extensions.Menus;
using WpfStudio.Extensions.Tests.Contributions;

namespace WpfStudio.Extensions.Tests.Menus;

/// <summary>
/// Entries of a menu that the window which opened it answers for.
/// </summary>
public sealed class MenuTargetTests
{
    private const int Known = 7;
    private static readonly Guid Set = new("11111111-2222-3333-4444-555555555555");

    [Theory]
    [InlineData(OLECMDF.OLECMDF_ENABLED, true, true, false)]
    [InlineData(OLECMDF.OLECMDF_ENABLED | OLECMDF.OLECMDF_LATCHED, true, true, true)]
    [InlineData((OLECMDF)0, true, false, false)]
    [InlineData(OLECMDF.OLECMDF_ENABLED | OLECMDF.OLECMDF_INVISIBLE, false, true, false)]
    [InlineData(OLECMDF.OLECMDF_ENABLED | OLECMDF.OLECMDF_DEFHIDEONCTXTMENU, false, true, false)]
    public void RefreshShowsTheStateThatTheOwnerGives(OLECMDF state, bool isVisible, bool isEnabled, bool isChecked)
    {
        var owner = NewOwner(state);

        var entry = Shown(owner);

        Assert.Equal((isVisible, isEnabled, isChecked), (entry.IsVisible, entry.IsEnabled, entry.IsChecked));
    }

    [Theory]
    [InlineData(CommandFlags.TextChanges, "Copy 3 lines")]
    [InlineData((CommandFlags)0, "Copy")]
    public void RefreshAsksForATextOnlyWhereItCanChange(CommandFlags flags, string title)
    {
        var owner = NewOwner(OLECMDF.OLECMDF_ENABLED, "&Copy 3 lines");

        Assert.Equal(title, Shown(owner, flags).Title);
    }

    [Fact]
    public async Task RunGoesToTheOwner()
    {
        var owner = NewOwner(OLECMDF.OLECMDF_ENABLED);
        var handler = Find(owner, Known) ?? throw new InvalidOperationException("The owner doesn't know the command.");

        await handler.RunAsync(NewEntry(), argument: null);

        Assert.Equal([Known], owner.Ran);
    }

    [Theory]
    [InlineData(Known, true)]
    [InlineData(Known + 1, false)]
    public void FindLeavesToThePackageWhatTheOwnerDoesNotKnow(int id, bool isFound) =>
        Assert.Equal(isFound, Find(NewOwner(OLECMDF.OLECMDF_ENABLED), id) is not null);

    [Fact]
    public void DuringEndsWithTheMenu()
    {
        var menu = new MenuTarget();
        var owner = NewOwner(OLECMDF.OLECMDF_ENABLED);

        Assert.Throws<InvalidOperationException>(() => menu.During<bool>(owner, () => throw new InvalidOperationException("The menu didn't open.")));

        Assert.Null(menu.Find(NewButton(Known)));
    }

    [Fact]
    public void DuringAMenuWithinAnotherGivesTheFirstOneBack()
    {
        var menu = new MenuTarget();

        var isBack = menu.During(NewOwner(OLECMDF.OLECMDF_ENABLED), () =>
        {
            menu.During(target: null, () => true);

            return menu.Find(NewButton(Known)) is not null;
        });

        Assert.True(isBack);
    }

    private static MenuOwner NewOwner(OLECMDF state, string text = "") => new()
    {
        Text = text,
        Commands =
        {
            [Known] = OLECMDF.OLECMDF_SUPPORTED | state
        }
    };

    private static CommandButton NewButton(int id, CommandFlags flags = default) =>
        new(new CommandKey(Set, id), null, 0, default, flags, null, new CommandTexts("Copy"));

    private static ContributedCommand NewEntry() => new("copy", "Sample", new RecordingHandlers().ForCommand(new(Set, NewButton(Known), [])))
    {
        Title = "Copy"
    };

    private static ICommandHandler? Find(MenuOwner owner, int id)
    {
        var menu = new MenuTarget();

        return menu.During(owner, () => menu.Find(NewButton(id)));
    }

    private static ContributedCommand Shown(MenuOwner owner, CommandFlags flags = default)
    {
        var menu = new MenuTarget();
        var entry = NewEntry();
        menu.During(owner, () => menu.Find(NewButton(Known, flags)))?.Refresh(entry);

        return entry;
    }
}
