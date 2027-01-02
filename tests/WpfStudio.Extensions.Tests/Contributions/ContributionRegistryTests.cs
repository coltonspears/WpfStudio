using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Tests.Contributions;

public sealed class ContributionRegistryTests
{
    private readonly WeakReferenceMessenger _messenger = new();
    private readonly RecordingHandlers _handlers = new();
    private readonly ContributionRegistry _registry;

    public ContributionRegistryTests()
    {
        _registry = new ContributionRegistry(_messenger);
    }

    [Fact]
    public void GroupsAndItemsStandInOrderWithLinesBetweenGroups()
    {
        _registry.Add(new ContributionSet
        {
            Placements =
            [
                Place("late", "second", 2, 1),
                Place("b", "first", 1, 20),
                Place("a", "first", 1, 10)
            ]
        });

        Assert.Equal("a, b, |, late", MenuText.Of(_registry.MenuAt(MenuPlaces.Tools)));
    }

    [Fact]
    public void HiddenCommandsAndTheMenusTheyEmptyAreLeftOut()
    {
        var menu = new ContributedMenu("own", "Own menu", "Test");
        _registry.Add(new ContributionSet
        {
            Placements =
            [
                new PlacedMenu(new MenuSlot(MenuPlaces.Tools, "g", 1, 1), menu),
                new PlacedCommand(new MenuSlot("own", "inner", 1, 1), Command("inside"))
            ]
        });

        Assert.Equal("Own menu [inside]", MenuText.Of(_registry.MenuAt(MenuPlaces.Tools)));
        _handlers.OnRefresh = command => command.IsVisible = false;
        Assert.Empty(_registry.MenuAt(MenuPlaces.Tools));
    }

    [Fact]
    public void AMenuInsideItselfEnds()
    {
        var menu = new ContributedMenu("loop", "Loop", "Test");
        _registry.Add(new ContributionSet
        {
            Placements =
            [
                new PlacedMenu(new MenuSlot("loop", "g", 1, 2), menu),
                new PlacedCommand(new MenuSlot("loop", "g", 1, 1), Command("once"))
            ]
        });

        Assert.Equal("once", MenuText.Of(_registry.MenuAt("loop")));
    }

    [Fact]
    public void RemovingASetTakesOutOnlyThatSet()
    {
        var changes = 0;
        _messenger.Register<ContributionsChangedMessage>(this, (_, _) => changes++);
        var first = Command("first");
        var impostor = new ContributedCommand(first.Id, "Other", _handlers.ForCommand(null!));
        _registry.Add(new ContributionSet { Commands = [first] });

        var second = _registry.Add(new ContributionSet { Commands = [impostor, Command("second")] });
        Assert.Same(first, _registry.FindCommand(first.Id));
        Assert.Equal(2, _registry.Commands.Count);

        second.Dispose();
        second.Dispose();
        Assert.Same(first, Assert.Single(_registry.Commands));
        Assert.Equal(3, changes);
    }

    private PlacedCommand Place(string title, string group, int groupOrder, int order) =>
        new(new MenuSlot(MenuPlaces.Tools, group, groupOrder, order), Command(title));

    private ContributedCommand Command(string title) => new($"test:{title}", "Test", _handlers.ForCommand(null!)) { Title = title };
}
