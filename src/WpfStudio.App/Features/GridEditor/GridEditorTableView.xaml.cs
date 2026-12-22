using System.Windows.Controls;
using System.Windows.Input;

namespace WpfStudio.App.Features.GridEditor;

public partial class GridEditorTableView : UserControl
{
    public GridEditorTableView() => InitializeComponent();

    /// <summary>Focus in a line's size, minimum or group selects the line, so Delete and the move buttons act on the one being edited.</summary>
    private void SelectLine(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is ListBoxItem { IsSelected: false } item) item.IsSelected = true;
    }

    /// <summary>Puts the keyboard on the selected line, scrolled into view.</summary>
    internal void FocusSelected()
    {
        if (List.SelectedItem is not { } selected)
        {
            List.Focus();
            return;
        }
        List.ScrollIntoView(selected);
        if (List.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem container) container.Focus();
        else List.Focus();
    }
}
