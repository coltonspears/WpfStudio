using System.Windows;
using AvalonDock.Layout;
using WpfStudio.App.Behaviors;
using WpfStudio.App.Features.Workbench;

namespace WpfStudio.App.Tests;

public sealed class LentHeightsTests
{
    [Fact]
    public Task APaneThatNeedsMoreRoomGivesItBack() => WpfTest.RunAsync(() =>
    {
        var group = Group();
        var heights = new LentHeights(() => 2000);
        heights.Give(group, Workbenches.Designer);
        group.SelectedContentIndex = 2;
        Assert.Equal(500, group.DockHeight.Value);

        group.SelectedContentIndex = 1;
        Assert.Equal(340, group.DockHeight.Value);

        group.SelectedContentIndex = 0;
        Assert.Equal(230, group.DockHeight.Value);

        // Only asking for a pane makes room; its tab alone does not once the height was given back.
        group.SelectedContentIndex = 2;
        Assert.Equal(230, group.DockHeight.Value);
    });

    [Fact]
    public Task AHeightTheUserChoseStays() => WpfTest.RunAsync(() =>
    {
        var group = Group();
        var heights = new LentHeights(() => 2000);
        heights.Give(group, Workbenches.Designer);
        group.SelectedContentIndex = 2;
        group.DockHeight = new GridLength(430);
        group.SelectedContentIndex = 0;
        Assert.Equal(430, group.DockHeight.Value);

        heights.Give(group, Workbenches.Tests);
        Assert.Equal(430, group.DockHeight.Value);
    });

    [Fact]
    public Task ASmallWindowKeepsRoomForTheDocuments() => WpfTest.RunAsync(() =>
    {
        var group = Group();
        new LentHeights(() => 600).Give(group, Workbenches.Designer);
        Assert.Equal(330, group.DockHeight.Value, 3);
    });

    private static LayoutAnchorablePane Group()
    {
        var group = new LayoutAnchorablePane { DockHeight = new GridLength(230) };
        foreach (var id in new[] { Workbenches.Output, Workbenches.Tests, Workbenches.Designer }) group.Children.Add(new LayoutAnchorable { ContentId = id, Title = id });
        group.SelectedContentIndex = 0;
        return group;
    }
}
