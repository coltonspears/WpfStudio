using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace WpfStudio.Runtime.Debugging;

public partial class DebuggerPane : UserControl
{
    private DebuggerViewModel? _observed;

    public DebuggerPane()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Observe(DataContext as DebuggerViewModel);
        Unloaded += (_, _) => Observe(null);
        Loaded += (_, _) => Observe(DataContext as DebuggerViewModel);
    }

    private void Observe(DebuggerViewModel? debugger)
    {
        if (ReferenceEquals(_observed, debugger)) return;
        if (_observed is not null) _observed.PropertyChanged -= DebuggerPropertyChanged;
        _observed = debugger;
        if (_observed is not null) _observed.PropertyChanged += DebuggerPropertyChanged;
    }

    /// <summary>
    /// Shows the method names found for what is being typed, without taking the caret: opening an editable box selects all
    /// its text, which the next keystroke would replace, so the caret and selection are put back as they were.
    /// </summary>
    private void DebuggerPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DebuggerViewModel.FunctionNameSuggestions) || !FunctionNameBox.IsKeyboardFocusWithin) return;
        var found = _observed?.FunctionNameSuggestions.Count > 0;
        if (FunctionNameBox.IsDropDownOpen == found) return;
        if (FunctionNameBox.Template?.FindName("PART_EditableTextBox", FunctionNameBox) is not TextBox box) { FunctionNameBox.IsDropDownOpen = found; return; }
        var (start, length) = (box.SelectionStart, box.SelectionLength);
        FunctionNameBox.IsDropDownOpen = found;
        void Restore() { if (box.IsKeyboardFocused && start + length <= box.Text.Length) box.Select(start, length); }
        Restore();
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, Restore);
    }

    /// <summary>Enter takes the highlighted suggestion while the list is open, and adds the breakpoint once it is closed.</summary>
    private void FunctionNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not DebuggerViewModel debugger) return;
        if (FunctionNameBox.IsDropDownOpen) { FunctionNameBox.IsDropDownOpen = false; e.Handled = true; return; }
        debugger.AddFunctionBreakpointCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>The menu is for the row it is opened on, or for all selected rows when that is one of them.</summary>
    private void SelectRowForMenu(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || ItemsControl.ContainerFromElement((ItemsControl)sender, source) is not DataGridRow { IsSelected: false } row) return;
        ((DataGrid)sender).SelectedItem = row.Item;
    }

    /// <summary>F2 changes the selected value, as in Visual Studio's Locals and Watch windows.</summary>
    private void VariablesKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F2 || sender is not TreeView { SelectedItem: DebugVariableViewModel { CanEdit: true } variable }) return;
        variable.BeginEditCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>Up and Down walk the Immediate window's history, leaving the caret at the end of the line.</summary>
    private void ImmediateKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box || DataContext is not DebuggerViewModel debugger || e.Key is not (Key.Up or Key.Down)) return;
        (e.Key == Key.Up ? debugger.ImmediatePreviousCommand : debugger.ImmediateNextCommand).Execute(null);
        box.CaretIndex = box.Text.Length;
        e.Handled = true;
    }

    /// <summary>The box opens with the current value selected, so typing replaces it. Focus waits for the box to be laid out.</summary>
    private void ValueEditorVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox { IsVisible: true } box) return;
        _ = box.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { box.Focus(); box.SelectAll(); });
    }

    /// <summary>Clicking elsewhere cancels, as Escape does; an assignment already sent finishes first.</summary>
    private void ValueEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: DebugVariableViewModel { IsEditing: true, IsAssigning: false } variable }) variable.CancelEditCommand.Execute(null);
    }
}
