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
/// </summary>
public static class ExplorerDragDrop
{
    private const string Format = "WpfStudio.ExplorerNode";
    public static readonly DependencyProperty DropCommandProperty = DependencyProperty.RegisterAttached("DropCommand", typeof(ICommand), typeof(ExplorerDragDrop), new PropertyMetadata(null, DropCommandChanged));
    public static void SetDropCommand(DependencyObject target, ICommand? value) => target.SetValue(DropCommandProperty, value);
    public static ICommand? GetDropCommand(DependencyObject target) => (ICommand?)target.GetValue(DropCommandProperty);
    private static readonly DependencyProperty DragStartProperty = DependencyProperty.RegisterAttached("DragStart", typeof(Point?), typeof(ExplorerDragDrop));

    private static void DropCommandChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is not TreeView tree) return;
        tree.PreviewMouseLeftButtonDown -= OnMouseDown;
        tree.PreviewMouseMove -= OnMouseMove;
        tree.DragOver -= OnDragOver;
        tree.Drop -= OnDrop;
        tree.AllowDrop = args.NewValue is not null;
        if (args.NewValue is null) return;
        tree.PreviewMouseLeftButtonDown += OnMouseDown;
        tree.PreviewMouseMove += OnMouseMove;
        tree.DragOver += OnDragOver;
        tree.Drop += OnDrop;
    }

    private static void OnMouseDown(object sender, MouseButtonEventArgs args) =>
        ((TreeView)sender).SetValue(DragStartProperty, NodeAt(args.OriginalSource) is { IsProjectItem: true } ? args.GetPosition((TreeView)sender) : null);

    private static void OnMouseMove(object sender, MouseEventArgs args)
    {
        var tree = (TreeView)sender;
        if (args.LeftButton != MouseButtonState.Pressed || tree.GetValue(DragStartProperty) is not Point start) return;
        var moved = args.GetPosition(tree) - start;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        tree.SetValue(DragStartProperty, null);
        if (NodeAt(args.OriginalSource) is not { IsProjectItem: true } node) return;
        DragDrop.DoDragDrop(tree, new DataObject(Format, node), DragDropEffects.Move | DragDropEffects.Copy);
    }

    private static void OnDragOver(object sender, DragEventArgs args)
    {
        args.Effects = Target(args) is { } target && args.Data.GetData(Format) is ExplorerNode dragged && !ReferenceEquals(dragged, target)
            ? (args.KeyStates.HasFlag(DragDropKeyStates.ControlKey) ? DragDropEffects.Copy : DragDropEffects.Move) : DragDropEffects.None;
        args.Handled = true;
    }

    private static void OnDrop(object sender, DragEventArgs args)
    {
        args.Handled = true;
        if (Target(args) is not { } target || args.Data.GetData(Format) is not ExplorerNode dragged || ReferenceEquals(dragged, target)) return;
        var drop = new ExplorerDrop([dragged], target, args.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
        if (GetDropCommand((TreeView)sender) is { } command && command.CanExecute(drop)) command.Execute(drop);
    }

    /// <summary>The node a drop goes into: a project or folder, or a file of a project, whose folder takes it.</summary>
    private static ExplorerNode? Target(DragEventArgs args) => NodeAt(args.OriginalSource) is { } node && (node.IsContainer || node.IsProjectItem) ? node : null;

    private static ExplorerNode? NodeAt(object source)
    {
        for (var element = source as DependencyObject; element is not null; element = element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
            if (element is TreeViewItem { DataContext: ExplorerNode node }) return node;
        return null;
    }
}
