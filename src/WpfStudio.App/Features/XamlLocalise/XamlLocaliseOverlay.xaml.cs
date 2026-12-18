using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfStudio.App.Features.XamlLocalise;

public partial class XamlLocaliseOverlay : UserControl
{
    public XamlLocaliseOverlay() => InitializeComponent();

    // Double-click or Enter on a row goes to the text; in the name box or on the tick box they keep their usual meaning.
    private void OnTableDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsInEditor(e.OriginalSource as DependencyObject) || ItemsControl.ContainerFromElement(Table, (DependencyObject)e.OriginalSource) is not ListBoxItem { DataContext: XamlLocaliseRowViewModel row }) return;
        e.Handled = true;
        GoTo(row);
    }

    private void OnTableKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || IsInEditor(e.OriginalSource as DependencyObject) || Table.SelectedItem is not XamlLocaliseRowViewModel row) return;
        e.Handled = true;
        GoTo(row);
    }

    private void GoTo(XamlLocaliseRowViewModel row)
    {
        if (DataContext is XamlLocaliseViewModel model && model.GoToCommand.CanExecute(row)) model.GoToCommand.Execute(row);
    }

    private bool IsInEditor(DependencyObject? source)
    {
        for (var current = source; current is not null && !ReferenceEquals(current, Table); current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (current is TextBoxBase or ToggleButton) return true;
        return false;
    }
}
