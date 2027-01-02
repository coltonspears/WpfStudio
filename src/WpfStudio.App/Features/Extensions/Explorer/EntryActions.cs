using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Explorer;

/// <summary>
/// What the mouse and the keyboard do with the rows of extensions in Solution Explorer's tree. The tree's own rows are left to it.
/// </summary>
public static class EntryActions
{
    /// <summary>
    /// The rows of extensions in the tree.
    /// </summary>
    public static readonly DependencyProperty EntriesProperty =
        DependencyProperty.RegisterAttached("Entries", typeof(IAddedEntries), typeof(EntryActions), new PropertyMetadata(null, OnEntriesChanged));

    /// <summary>
    /// Gets the rows of extensions in a tree.
    /// </summary>
    public static IAddedEntries? GetEntries(DependencyObject element) => (IAddedEntries?)element.GetValue(EntriesProperty);

    /// <summary>
    /// Sets the rows of extensions in a tree.
    /// </summary>
    public static void SetEntries(DependencyObject element, IAddedEntries? value) => element.SetValue(EntriesProperty, value);

    private static void OnEntriesChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not TreeView tree)
        {
            return;
        }

        tree.RemoveHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler(OnExpanded));
        tree.PreviewMouseLeftButtonDown -= OnMouseDown;
        tree.PreviewKeyDown -= OnKeyDown;
        tree.ContextMenuOpening -= OnMenuOpening;
        if (args.NewValue is null)
        {
            return;
        }

        tree.AddHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler(OnExpanded));
        tree.PreviewMouseLeftButtonDown += OnMouseDown;
        tree.PreviewKeyDown += OnKeyDown;
        tree.ContextMenuOpening += OnMenuOpening;
    }

    private static void OnExpanded(object sender, RoutedEventArgs args)
    {
        if (args.OriginalSource is TreeViewItem { DataContext: ExplorerNode node } && GetEntries((TreeView)sender) is { } entries)
        {
            entries.Open(node);
        }
    }

    // The tree would open or close the row by itself, before the extension is asked.
    private static void OnMouseDown(object sender, MouseButtonEventArgs args)
    {
        if (args.ClickCount == 2 && args.OriginalSource.EntryAt((TreeView)sender) is { } row)
        {
            args.Handled = true;
            row.Activate(EntryOpening.DoubleClick);
        }
    }

    private static void OnKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && ((TreeView)sender).SelectedItem is EntryRow row)
        {
            args.Handled = true;
            row.Activate(EntryOpening.Key);
        }
    }

    // The menu of the tree is for files of projects. An extension has one of its own, or none.
    private static void OnMenuOpening(object sender, ContextMenuEventArgs args)
    {
        var tree = (TreeView)sender;
        var isAtPointer = args.CursorLeft >= 0;
        if ((isAtPointer ? args.OriginalSource.EntryAt(tree) : tree.SelectedItem as EntryRow) is not { } row)
        {
            return;
        }

        args.Handled = true;
        var point = isAtPointer ? tree.PointToScreen(Mouse.GetPosition(tree)) : BelowFocus(tree);

        // The extension comes back only when its menu has closed, which the event must not wait for.
        _ = tree.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => row.ShowMenu(new ScreenPoint(point.X, point.Y)));
    }

    private static Point BelowFocus(TreeView tree)
    {
        var element = Keyboard.FocusedElement as TreeViewItem ?? (FrameworkElement)tree;

        return element.PointToScreen(new Point(24, Math.Min(24, element.ActualHeight)));
    }
}
