using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Explorer;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// What happens when something is dragged over the rows of extensions in Solution Explorer.
/// </summary>
public sealed class EntryDraggingTests
{
    [Fact]
    public Task RowHearsOfWhatIsDraggedOverItAndDropped() => ShellTestContext.OnUiThreadAsync(_ =>
    {
        var docs = new SampleEntry("docs");
        var images = new SampleEntry("images");
        var tree = TreeOf(docs, images);

        Raise(tree, row: 0, DragDrop.PreviewDragOverEvent);
        Raise(tree, row: 0, DragDrop.PreviewDragOverEvent);
        Raise(tree, row: 1, DragDrop.PreviewDragOverEvent);
        var drop = Raise(tree, row: 1, DragDrop.PreviewDropEvent);

        Assert.Equal(["Enter", "Over", "Over", "Leave"], docs.Calls);
        Assert.Equal(["Enter", "Over", "Drop"], images.Calls);
        Assert.True(drop.Handled);

        return Task.CompletedTask;
    });

    [Fact]
    public Task RowThatTakesNothingSaysSo() => ShellTestContext.OnUiThreadAsync(_ =>
    {
        var file = new SampleEntry("a.txt") { IsFile = true };
        var tree = TreeOf(file);

        var over = Raise(tree, row: 0, DragDrop.PreviewDragOverEvent);
        Raise(tree, row: 0, DragDrop.PreviewDropEvent);

        Assert.Equal((true, DragDropEffects.None), (over.Handled, over.Effects));
        Assert.Empty(file.Calls);

        return Task.CompletedTask;
    });

    private static TreeView TreeOf(params SampleEntry[] entries)
    {
        var workshop = new RowWorkshop(new WeakReferenceMessenger());
        var tree = new TreeView();
        foreach (var entry in entries)
        {
            tree.Items.Add(new TreeViewItem { DataContext = workshop.RowOf(entry) });
        }

        EntryDragging.SetIsEnabled(tree, true);

        return tree;
    }

    // WPF makes the arguments only while something is dragged with the mouse.
    private static DragEventArgs Raise(TreeView tree, int row, RoutedEvent what)
    {
        var target = Assert.IsType<TreeViewItem>(tree.Items[row]);
        var made = Activator.CreateInstance(
            typeof(DragEventArgs),
            BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null,
            [new DataObject("a note"), DragDropKeyStates.None, DragDropEffects.All, target, default(Point)],
            culture: null);
        var args = Assert.IsType<DragEventArgs>(made);
        args.RoutedEvent = what;
        target.RaiseEvent(args);

        return args;
    }
}
