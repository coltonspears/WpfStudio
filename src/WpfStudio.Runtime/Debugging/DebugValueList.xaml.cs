using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfStudio.Runtime.Debugging;

/// <summary>Values of the program in columns of name, value and type. A value with members opens, and one that can be changed is changed in its place.</summary>
public partial class DebugValueList : UserControl
{
    private const double SmallestShare = 0.08, LargestShare = 0.8;

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(nameof(ItemsSource), typeof(IEnumerable), typeof(DebugValueList));
    public static readonly DependencyProperty HoldsWatchesProperty = DependencyProperty.Register(nameof(HoldsWatches), typeof(bool), typeof(DebugValueList));

    public DebugValueList() => InitializeComponent();

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>The rows of the first level are the user's watches, which can be taken off the list.</summary>
    public bool HoldsWatches
    {
        get => (bool)GetValue(HoldsWatchesProperty);
        set => SetValue(HoldsWatchesProperty, value);
    }

    private DebuggerViewModel? Debugger => DataContext as DebuggerViewModel;
    private DebugVariableViewModel? Selected => Tree.SelectedItem as DebugVariableViewModel;

    private void NameColumnDragged(object sender, DragDeltaEventArgs e) => Share(ValueRowPanel.NameShareProperty, ValueRowPanel.GetTypeShare(this), e.HorizontalChange);
    private void TypeColumnDragged(object sender, DragDeltaEventArgs e) => Share(ValueRowPanel.TypeShareProperty, ValueRowPanel.GetNameShare(this), -e.HorizontalChange);

    private void Share(DependencyProperty column, double other, double change)
    {
        if (Header.ActualWidth <= 0) return;
        double share = (double)GetValue(column) + change / Header.ActualWidth;
        SetValue(column, Math.Clamp(share, SmallestShare, Math.Max(SmallestShare, LargestShare - other)));
    }

    private void TreeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox || Selected is not { } row) return;
        if (e.Key == Key.F2 && row.CanEdit) row.BeginEditCommand.Execute(null);
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) Debugger?.CopyCommand.Execute(row.Value);
        else if (e.Key == Key.Delete && CanRemove(row)) Debugger?.RemoveWatchCommand.Execute(row);
        else return;
        e.Handled = true;
    }

    /// <summary>The menu is for the row under the pointer, which a right click alone does not select.</summary>
    private void TreeRightClicked(object sender, MouseButtonEventArgs e)
    {
        for (var element = e.OriginalSource as DependencyObject; element is not null and not TreeView; element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is not TreeViewItem item) continue;
            item.IsSelected = true;
            return;
        }
    }

    private void MenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (Selected is not { } row)
        {
            e.Handled = true;
            return;
        }
        EditItem.IsEnabled = row.CanEdit;
        EditItem.ToolTip = row.CanEdit ? null : row.ReadOnlyReason;
        CopyExpressionItem.IsEnabled = WatchItem.IsEnabled = row.ReadAt >= 0;
        WatchItem.Visibility = CanRemove(row) ? Visibility.Collapsed : Visibility.Visible;
        RemoveItem.Visibility = CanRemove(row) ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool CanRemove(DebugVariableViewModel row) => HoldsWatches && row.Depth == 0;

    private void ChangeValueClicked(object sender, RoutedEventArgs e) => Selected?.BeginEditCommand.Execute(null);
    private void CopyValueClicked(object sender, RoutedEventArgs e) => Debugger?.CopyCommand.Execute(Selected?.Value);
    private void CopyExpressionClicked(object sender, RoutedEventArgs e) => Debugger?.CopyCommand.Execute(Selected is { EvaluateName.Length: > 0 } row ? row.EvaluateName : Selected?.Name);
    private void WatchClicked(object sender, RoutedEventArgs e) => Debugger?.WatchValueCommand.Execute(Selected);
    private void RemoveClicked(object sender, RoutedEventArgs e) => Debugger?.RemoveWatchCommand.Execute(Selected);

    /// <summary>The box opens with the current value selected, so typing replaces it. Focus waits for the box to be laid out.</summary>
    private void ValueEditorVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox { IsVisible: true } box) return;
        _ = box.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            box.Focus();
            box.SelectAll();
        });
    }

    /// <summary>Clicking elsewhere cancels, as Escape does; an assignment already sent finishes first.</summary>
    private void ValueEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: DebugVariableViewModel { IsEditing: true, IsAssigning: false } variable }) variable.CancelEditCommand.Execute(null);
    }
}
