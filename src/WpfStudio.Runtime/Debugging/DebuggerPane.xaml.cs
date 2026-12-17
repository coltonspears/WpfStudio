using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace WpfStudio.Runtime.Debugging;

public partial class DebuggerPane : UserControl
{
    public DebuggerPane() => InitializeComponent();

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
