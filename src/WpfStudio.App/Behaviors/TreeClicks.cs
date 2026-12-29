using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Runs a command with the row of a tree that is clicked once. The keyboard stays in the tree, so that the arrow keys, Delete and F2
/// still act on the row, whatever the command opens.
/// </summary>
public static class TreeClicks
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached("Command", typeof(ICommand), typeof(TreeClicks), new PropertyMetadata(null, CommandChanged));
    public static void SetCommand(DependencyObject target, ICommand? value) => target.SetValue(CommandProperty, value);
    public static ICommand? GetCommand(DependencyObject target) => (ICommand?)target.GetValue(CommandProperty);

    /// <summary>Counts the clicks in a tree, so that what follows an earlier one can tell that another came.</summary>
    private static readonly DependencyProperty ClicksProperty = DependencyProperty.RegisterAttached("Clicks", typeof(int), typeof(TreeClicks), new PropertyMetadata(0));

    private static void CommandChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is not TreeView tree) return;
        tree.PreviewMouseLeftButtonDown -= Pressed;
        tree.PreviewMouseLeftButtonUp -= Released;
        if (args.NewValue is null) return;
        tree.PreviewMouseLeftButtonDown += Pressed;
        tree.PreviewMouseLeftButtonUp += Released;
    }

    private static void Pressed(object sender, MouseButtonEventArgs args)
    {
        var tree = (TreeView)sender;
        tree.SetValue(ClicksProperty, (int)tree.GetValue(ClicksProperty) + 1);
    }

    private static void Released(object sender, MouseButtonEventArgs args)
    {
        // The second click of two opens the row, and Ctrl or Shift with a click asks for something else.
        if (args.ClickCount > 1 || Keyboard.Modifiers != ModifierKeys.None) return;
        var tree = (TreeView)sender;
        if (RowAt(tree, args.OriginalSource as DependencyObject) is not { IsSelected: true } row) return;
        ClickAsync(tree, row).Forget(_ => { });
    }

    /// <summary>What a click on a row does.</summary>
    internal static async Task ClickAsync(TreeView tree, TreeViewItem row)
    {
        if (GetCommand(tree) is not { } command || !command.CanExecute(row.DataContext)) return;
        var clicks = (int)tree.GetValue(ClicksProperty);
        if (command is IAsyncRelayCommand running) await running.ExecuteAsync(row.DataContext);
        else command.Execute(row.DataContext);
        // What was opened takes the keyboard once it is laid out. A click since then has decided where the keyboard belongs.
        await tree.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        if (clicks == (int)tree.GetValue(ClicksProperty) && row.IsVisible && row.IsSelected && !row.IsKeyboardFocusWithin) row.Focus();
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
