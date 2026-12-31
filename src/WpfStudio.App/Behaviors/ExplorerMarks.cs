using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Selects several rows of Solution Explorer's tree: Ctrl+click adds a row or takes it out, Shift+click and Shift with the arrow keys
/// select from one row to another. A WPF tree has only one selected row, so the view model keeps the others.
/// </summary>
public static class ExplorerMarks
{
    public static readonly DependencyProperty ExplorerProperty = DependencyProperty.RegisterAttached("Explorer", typeof(SolutionExplorerViewModel), typeof(ExplorerMarks), new PropertyMetadata(null, ExplorerChanged));

    public static void SetExplorer(DependencyObject target, SolutionExplorerViewModel? value) => target.SetValue(ExplorerProperty, value);

    public static SolutionExplorerViewModel? GetExplorer(DependencyObject target) => (SolutionExplorerViewModel?)target.GetValue(ExplorerProperty);

    /// <summary>On a row: it is drawn as selected.</summary>
    public static readonly DependencyProperty IsMarkedProperty = DependencyProperty.RegisterAttached("IsMarked", typeof(bool), typeof(ExplorerMarks), new PropertyMetadata(false));

    public static void SetIsMarked(DependencyObject target, bool value) => target.SetValue(IsMarkedProperty, value);

    public static bool GetIsMarked(DependencyObject target) => (bool)target.GetValue(IsMarkedProperty);

    // A press on a row that is part of the selection may begin a drag of all of it, so what it does waits until the button is let go.
    private static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached("Pressed", typeof(ExplorerNode), typeof(ExplorerMarks));

    private static void ExplorerChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is not TreeView tree) return;
        tree.PreviewMouseLeftButtonDown -= OnMouseDown;
        tree.PreviewMouseLeftButtonUp -= OnMouseUp;
        tree.PreviewKeyDown -= OnKeyDown;
        if (args.NewValue is null) return;
        tree.PreviewMouseLeftButtonDown += OnMouseDown;
        tree.PreviewMouseLeftButtonUp += OnMouseUp;
        tree.PreviewKeyDown += OnKeyDown;
    }

    /// <summary>A drag has begun: the button that is let go at its end is not a click.</summary>
    internal static void ForgetPress(TreeView tree) => tree.ClearValue(PressedProperty);

    private static void OnMouseDown(object sender, MouseButtonEventArgs args)
    {
        var tree = (TreeView)sender;
        ForgetPress(tree);
        if (GetExplorer(tree) is { } explorer && RowAt(tree, args.OriginalSource as DependencyObject) is { DataContext: ExplorerNode node } row)
            args.Handled = Press(tree, explorer, row, node, Keyboard.Modifiers);
    }

    /// <summary>What a press on a row does. True when the tree has no part in it.</summary>
    internal static bool Press(TreeView tree, SolutionExplorerViewModel explorer, TreeViewItem row, ExplorerNode node, ModifierKeys modifiers)
    {
        if (modifiers is ModifierKeys.None or ModifierKeys.Control && explorer.IsMarked(node))
        {
            tree.SetValue(PressedProperty, node);
            return modifiers == ModifierKeys.Control;
        }
        if (modifiers == ModifierKeys.Control) explorer.Toggle(node);
        else if (modifiers == ModifierKeys.Shift) explorer.ExtendTo(node);
        else return false;
        row.Focus();
        return true;
    }

    private static void OnMouseUp(object sender, MouseButtonEventArgs args)
    {
        var tree = (TreeView)sender;
        if (tree.GetValue(PressedProperty) is not ExplorerNode node || GetExplorer(tree) is not { } explorer) return;
        ForgetPress(tree);
        if (RowAt(tree, args.OriginalSource as DependencyObject) is { } row && ReferenceEquals(row.DataContext, node)) Release(explorer, node, Keyboard.Modifiers);
    }

    /// <summary>What letting go of a row that was part of the selection does.</summary>
    internal static void Release(SolutionExplorerViewModel explorer, ExplorerNode node, ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.Control) explorer.Toggle(node);
        else explorer.SelectAlone(node);
    }

    private static void OnKeyDown(object sender, KeyEventArgs args)
    {
        var tree = (TreeView)sender;
        if (GetExplorer(tree) is { } explorer) args.Handled = Key(tree, explorer, args.Key, Keyboard.Modifiers);
    }

    /// <summary>What a key does to the selection. True when the tree has no part in it.</summary>
    internal static bool Key(TreeView tree, SolutionExplorerViewModel explorer, Key key, ModifierKeys modifiers)
    {
        switch (key)
        {
            case System.Windows.Input.Key.Up or System.Windows.Input.Key.Down when modifiers == ModifierKeys.Shift:
                if (explorer.ExtendBy(key == System.Windows.Input.Key.Down ? 1 : -1) is { Count: > 0 } steps) TreeRows.RowOf(tree, steps)?.Focus();
                return true;
            case System.Windows.Input.Key.Up or System.Windows.Input.Key.Down or System.Windows.Input.Key.Left or System.Windows.Input.Key.Right
                or System.Windows.Input.Key.Home or System.Windows.Input.Key.End or System.Windows.Input.Key.PageUp or System.Windows.Input.Key.PageDown:
                if (explorer.HasSeveral) explorer.ForgetSeveral();
                return false;
            case System.Windows.Input.Key.Escape when explorer.HasSeveral:
                explorer.ForgetSeveral();
                return true;
            default:
                return false;
        }
    }

    private static TreeViewItem? RowAt(TreeView tree, DependencyObject? source)
    {
        for (var element = source; element is not null && !ReferenceEquals(element, tree); element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            // The arrow that opens a row, and buttons in it, do their own thing.
            if (element is ButtonBase or ScrollBar) return null;
            if (element is TreeViewItem row) return row;
        }
        return null;
    }
}
