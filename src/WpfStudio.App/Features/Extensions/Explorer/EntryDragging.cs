using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfStudio.Extensibility.Explorer;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// Lets the rows of extensions be dragged out of Solution Explorer's tree, and things be dropped on them. What is dragged is up to the
/// extension.
/// </summary>
public static class EntryDragging
{
    /// <summary>
    /// Whether a tree has such rows.
    /// </summary>
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(EntryDragging), new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty PressProperty =
        DependencyProperty.RegisterAttached("Press", typeof(Press), typeof(EntryDragging));

    // Extensions are told when the pointer comes over a row and leaves it, and WPF tells that of every element in a row.
    private static readonly DependencyProperty TargetProperty =
        DependencyProperty.RegisterAttached("Target", typeof(EntryRow), typeof(EntryDragging));

    /// <summary>
    /// Gets whether a tree has rows of extensions.
    /// </summary>
    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    /// <summary>
    /// Sets whether a tree has rows of extensions.
    /// </summary>
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not TreeView tree)
        {
            return;
        }

        tree.PreviewMouseLeftButtonDown -= OnMouseDown;
        tree.PreviewMouseMove -= OnMouseMove;
        tree.PreviewDragOver -= OnDragOver;
        tree.PreviewDragLeave -= OnDragLeave;
        tree.PreviewDrop -= OnDrop;
        if (args.NewValue is false)
        {
            return;
        }

        tree.PreviewMouseLeftButtonDown += OnMouseDown;
        tree.PreviewMouseMove += OnMouseMove;
        tree.PreviewDragOver += OnDragOver;
        tree.PreviewDragLeave += OnDragLeave;
        tree.PreviewDrop += OnDrop;
    }

    private static void OnMouseDown(object sender, MouseButtonEventArgs args)
    {
        var tree = (TreeView)sender;
        var row = args.ClickCount == 1 ? args.OriginalSource.EntryAt(tree) : null;
        tree.SetValue(PressProperty, row is null ? null : new Press(args.GetPosition(tree), row));
    }

    private static void OnMouseMove(object sender, MouseEventArgs args)
    {
        var tree = (TreeView)sender;
        if (args.LeftButton != MouseButtonState.Pressed || tree.GetValue(PressProperty) is not Press press)
        {
            return;
        }

        var moved = args.GetPosition(tree) - press.At;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        tree.ClearValue(PressProperty);
        if (press.Row.CanBeDragged())
        {
            press.Row.StartDrag();
        }
    }

    private static void OnDragOver(object sender, DragEventArgs args)
    {
        var tree = (TreeView)sender;
        var row = args.OriginalSource.EntryAt(tree);
        Enter(tree, row, args);
        if (row is not null)
        {
            // Also where the extension doesn't want it: the tree's own rows decide for themselves, and there is none here.
            args.Handled = true;
            if (row.CanTakeDrops())
            {
                row.Drag(EntryDragStep.Over, args);
            }
            else
            {
                args.Effects = DragDropEffects.None;
            }
        }
    }

    private static void OnDragLeave(object sender, DragEventArgs args)
    {
        var tree = (TreeView)sender;
        var at = args.GetPosition(tree);
        if (at.X < 0 || at.Y < 0 || at.X >= tree.ActualWidth || at.Y >= tree.ActualHeight)
        {
            Enter(tree, null, args);
        }
    }

    private static void OnDrop(object sender, DragEventArgs args)
    {
        var tree = (TreeView)sender;
        tree.ClearValue(TargetProperty);
        if (args.OriginalSource.EntryAt(tree) is { } row)
        {
            args.Handled = true;
            if (row.CanTakeDrops())
            {
                row.Drag(EntryDragStep.Drop, args);
            }
        }
    }

    private static void Enter(TreeView tree, EntryRow? row, DragEventArgs args)
    {
        var before = tree.GetValue(TargetProperty) as EntryRow;
        if (ReferenceEquals(before, row))
        {
            return;
        }

        tree.SetValue(TargetProperty, row);
        if (before?.CanTakeDrops() == true)
        {
            before.Drag(EntryDragStep.Leave, args);
        }

        if (row?.CanTakeDrops() == true)
        {
            row.Drag(EntryDragStep.Enter, args);
        }
    }

    // Where the button went down, and on what: the pointer can be over another row when the drag begins.
    private sealed record Press(Point At, EntryRow Row);
}
