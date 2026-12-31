using System.Windows;
using System.Windows.Controls;
using AvalonDock.Layout;
using WpfStudio.App.Behaviors;
using WpfStudio.App.Features.Workbench;

namespace WpfStudio.App.Tests;

public sealed class PaneRoomTests
{
    [Fact]
    public Task APaneTakesMostOfTheWindowAndGivesItBack() => WpfTest.RunAsync(() =>
    {
        var (root, side, bottom) = Layout();
        var heights = new LentHeights(() => 800);
        var room = new PaneRoom(() => new Size(1200, 800), heights);
        Assert.True(room.Toggle(bottom.Children[0]));
        Assert.Equal(670, bottom.DockHeight.Value);
        Assert.True(PaneRoom.GetIsEnlarged(bottom));

        // What is written down meanwhile is the size it goes back to.
        room.AtOwnSize(() => Assert.Equal(230, bottom.DockHeight.Value));
        Assert.Equal(670, bottom.DockHeight.Value);

        // Another one, at the side: they do not fit both.
        Assert.True(room.Toggle(side.Children[0]));
        Assert.Equal(744, side.DockWidth.Value, 3);
        Assert.Equal(230, bottom.DockHeight.Value);
        Assert.False(PaneRoom.GetIsEnlarged(bottom));

        Assert.True(room.Toggle(side.Children[0]));
        Assert.Equal(264, side.DockWidth.Value);
        Assert.Same(root, bottom.Root);
    });

    [Fact]
    public Task AHeightThatWasOnlyLentIsLentAgain() => WpfTest.RunAsync(() =>
    {
        var (_, _, bottom) = Layout();
        var heights = new LentHeights(() => 1000);
        var room = new PaneRoom(() => new Size(1200, 1000), heights);
        bottom.SelectedContentIndex = 1;
        heights.Give(bottom, Workbenches.Tests);
        room.Toggle(bottom.Children[1]);
        room.Toggle(bottom.Children[1]);
        Assert.Equal(340, bottom.DockHeight.Value);
        bottom.SelectedContentIndex = 0;
        Assert.Equal(230, bottom.DockHeight.Value);
    });

    [Fact]
    public Task WhatIsLentIsNotWrittenDown() => WpfTest.RunAsync(() =>
    {
        var (_, _, bottom) = Layout();
        var heights = new LentHeights(() => 1000);
        heights.Give(bottom, Workbenches.Tests);
        heights.AtOwnHeight(() => Assert.Equal(230, bottom.DockHeight.Value));
        Assert.Equal(340, bottom.DockHeight.Value);

        // A layout that is not shown any more is left alone.
        heights.ForgetAll();
        bottom.SelectedContentIndex = 1;
        Assert.Equal(340, bottom.DockHeight.Value);
        heights.AtOwnHeight(() => Assert.Equal(340, bottom.DockHeight.Value));
    });

    [Fact]
    public Task TwoGroupsInOneColumnHaveTheRoomTogether() => WpfTest.RunAsync(() =>
    {
        var column = new LayoutAnchorablePaneGroup { Orientation = Orientation.Vertical, DockWidth = new GridLength(264) };
        LayoutAnchorable[] panes = [new() { ContentId = "Explorer" }, new() { ContentId = "Properties" }];
        foreach (var pane in panes) column.Children.Add(new LayoutAnchorablePane(pane));
        var panel = new LayoutPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(column);
        panel.Children.Add(new LayoutDocumentPane());
        _ = new LayoutRoot { RootPanel = panel };
        var room = new PaneRoom(() => new Size(1000, 800), new LentHeights(() => 800));
        Assert.True(room.Toggle(panes[0]));
        Assert.Equal(620, column.DockWidth.Value);
        Assert.All(panes, pane => Assert.True(PaneRoom.GetIsEnlarged((LayoutAnchorablePane)pane.Parent)));

        // Either one gives it back.
        Assert.True(room.Toggle(panes[1]));
        Assert.Equal(264, column.DockWidth.Value);
        Assert.All(panes, pane => Assert.False(PaneRoom.GetIsEnlarged((LayoutAnchorablePane)pane.Parent)));
    });

    [Fact]
    public Task ASizeTheUserDragsItToStays() => WpfTest.RunAsync(() =>
    {
        var (_, _, bottom) = Layout();
        var room = new PaneRoom(() => new Size(1200, 800), new LentHeights(() => 800));
        room.Toggle(bottom.Children[0]);
        bottom.DockHeight = new GridLength(400);
        Assert.False(PaneRoom.GetIsEnlarged(bottom));
        room.Toggle(bottom.Children[0]);
        room.Toggle(bottom.Children[0]);
        Assert.Equal(400, bottom.DockHeight.Value);
    });

    private static (LayoutRoot Root, LayoutAnchorablePane Side, LayoutAnchorablePane Bottom) Layout()
    {
        var side = new LayoutAnchorablePane { DockWidth = new GridLength(264) };
        side.Children.Add(new LayoutAnchorable { ContentId = "Explorer", Title = "Solution Explorer" });
        var bottom = new LayoutAnchorablePane { DockHeight = new GridLength(230) };
        foreach (var id in new[] { Workbenches.Output, Workbenches.Tests }) bottom.Children.Add(new LayoutAnchorable { ContentId = id, Title = id });
        bottom.SelectedContentIndex = 0;
        var top = new LayoutPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(side);
        top.Children.Add(new LayoutDocumentPane());
        var panel = new LayoutPanel { Orientation = Orientation.Vertical };
        panel.Children.Add(top);
        panel.Children.Add(bottom);
        return (new LayoutRoot { RootPanel = panel }, side, bottom);
    }
}
