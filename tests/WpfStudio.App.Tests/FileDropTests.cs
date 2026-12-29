using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Behaviors;

namespace WpfStudio.App.Tests;

public sealed class FileDropTests
{
    [Fact]
    public Task FilesReachTheCommandAndTextDoesNot() => WpfTest.RunAsync(async () =>
    {
        IReadOnlyList<string>? opened = null;
        var box = new TextBox();
        var tree = new TreeView();
        var window = new Window { Content = new StackPanel { Children = { box, tree } }, ShowInTaskbar = false, ShowActivated = false, Width = 200, Height = 100, Left = -5000 };
        FileDrop.SetCommand(window, new RelayCommand<IReadOnlyList<string>>(paths => opened = paths));
        ExplorerDragDrop.SetDropCommand(tree, new RelayCommand<object>(_ => { }));
        window.Show();
        try
        {
            var files = new DataObject(DataFormats.FileDrop, new[] { @"C:\a.cs", @"C:\b.cs" });
            Assert.Equal(DragDropEffects.Copy, Raise(DragDrop.PreviewDragOverEvent, box, files).Effects);
            Assert.True(Raise(DragDrop.PreviewDropEvent, box, files).Handled);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            Assert.Equal([@"C:\a.cs", @"C:\b.cs"], opened);

            Assert.False(Raise(DragDrop.PreviewDragOverEvent, box, new DataObject(DataFormats.UnicodeText, "text")).Handled);
            // Solution Explorer copies files into the folder they are dropped on.
            Assert.False(Raise(DragDrop.PreviewDropEvent, tree, files).Handled);
        }
        finally
        {
            window.Close();
        }
    });

    private static DragEventArgs Raise(RoutedEvent routed, UIElement target, IDataObject data)
    {
        // Only WPF makes these, in the middle of a drag.
        var args = (DragEventArgs)typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
            .Invoke([data, DragDropKeyStates.LeftMouseButton, DragDropEffects.Copy | DragDropEffects.Move, target, new Point()]);
        args.RoutedEvent = routed;
        target.RaiseEvent(args);
        return args;
    }
}
