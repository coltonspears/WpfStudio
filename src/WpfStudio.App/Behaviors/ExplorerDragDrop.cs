using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Drag and drop inside Solution Explorer's tree: a file or folder dragged onto a project, a folder or a file in a folder
/// is handed to the command as an <see cref="ExplorerDrop"/>, as a copy when Ctrl is held. The view model decides the rest.
/// Files dragged in from Windows are taken the same way, always as a copy.
/// </summary>
public static class ExplorerDragDrop
{
    private const string Format = "WpfStudio.ExplorerNode";
    public static readonly DependencyProperty DropCommandProperty = DependencyProperty.RegisterAttached("DropCommand", typeof(ICommand), typeof(ExplorerDragDrop), new PropertyMetadata(null, DropCommandChanged));
    public static void SetDropCommand(DependencyObject target, ICommand? value) => target.SetValue(DropCommandProperty, value);
    public static ICommand? GetDropCommand(DependencyObject target) => (ICommand?)target.GetValue(DropCommandProperty);
    private static readonly DependencyProperty PressProperty = DependencyProperty.RegisterAttached("Press", typeof(Press), typeof(ExplorerDragDrop));

    /// <summary>Where the button went down and on what: by the time a drag starts, the pointer can be over the next row.</summary>
    private sealed record Press(Point At, ExplorerNode Node);

    private static void DropCommandChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is not TreeView tree) return;
        // Also after a press that selects several, which the tree itself does not get.
        tree.RemoveHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnMouseDown));
        tree.PreviewMouseMove -= OnMouseMove; tree.DragOver -= OnDragOver; tree.Drop -= OnDrop;
        tree.AllowDrop = args.NewValue is not null;
        if (args.NewValue is null) return;
        tree.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnMouseDown), handledEventsToo: true);
        tree.PreviewMouseMove += OnMouseMove; tree.DragOver += OnDragOver; tree.Drop += OnDrop;
    }

    private static void OnMouseDown(object sender, MouseButtonEventArgs args) =>
        ((TreeView)sender).SetValue(PressProperty, NodeAt(args.OriginalSource) is { IsProjectItem: true } node ? new Press(args.GetPosition((TreeView)sender), node) : null);

    private static void OnMouseMove(object sender, MouseEventArgs args)
    {
        var tree = (TreeView)sender;
        if (args.LeftButton != MouseButtonState.Pressed || tree.GetValue(PressProperty) is not Press press) return;
        var moved = args.GetPosition(tree) - press.At;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        tree.SetValue(PressProperty, null);
        var node = press.Node;
        ExplorerMarks.ForgetPress(tree);
        // An array of its own: the selection can change while the drag goes on.
        ExplorerNode[] dragged = [.. ExplorerMarks.GetExplorer(tree)?.DraggedWith(node) ?? [node]];
        DragDrop.DoDragDrop(tree, new DataObject(Format, dragged), DragDropEffects.Move | DragDropEffects.Copy);
    }

    private static void OnDragOver(object sender, DragEventArgs args)
    {
        if (args.Data.GetDataPresent(DataFormats.FileDrop))
        {
            args.Effects = Target(args.OriginalSource) is not null ? args.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
            args.Handled = true;
            return;
        }
        args.Effects = Target(args.OriginalSource) is { } target && args.Data.GetData(Format) is ExplorerNode[] dragged && !dragged.Contains(target)
            ? (args.KeyStates.HasFlag(DragDropKeyStates.ControlKey) ? DragDropEffects.Copy : DragDropEffects.Move) : DragDropEffects.None;
        args.Handled = true;
    }

    private static void OnDrop(object sender, DragEventArgs args)
    {
        args.Handled = true;
        if (Target(args.OriginalSource) is { } folder && FileDrop.PathsIn(args.Data) is { Count: > 0 } files)
        {
            var tree = (TreeView)sender;
            // Said to where the files come from, which may delete what it is told was moved.
            args.Effects = DragDropEffects.Copy;
            var added = new ExplorerDrop([], folder, Copy: true) { Files = files };
            // Windows waits for the drop to end, and a question about a name that is taken must not hold it up.
            _ = tree.Dispatcher.BeginInvoke(() =>
            {
                if (GetDropCommand(tree) is { } add && add.CanExecute(added)) add.Execute(added);
            });
            return;
        }
        if (Target(args.OriginalSource) is not { } target || args.Data.GetData(Format) is not ExplorerNode[] dragged || dragged.Contains(target)) return;
        var drop = new ExplorerDrop(dragged, target, args.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
        if (GetDropCommand((TreeView)sender) is { } command && command.CanExecute(drop)) command.Execute(drop);
    }

    /// <summary>The node a drop goes into: a project or folder, or a file of a project, whose folder takes it.</summary>
    internal static ExplorerNode? Target(object source) => NodeAt(source) is { } node && (node.IsContainer || node.IsProjectItem) ? node : null;

    private static ExplorerNode? NodeAt(object source)
    {
        for (var element = source as DependencyObject; element is not null; element = element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
            if (element is TreeViewItem { DataContext: ExplorerNode node }) return node;
        return null;
    }
}
