using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfStudio.App.Features.CodeMetrics;

public partial class CodeMetricsOverlay : UserControl
{
    public CodeMetricsOverlay() => InitializeComponent();

    // The table is a tree: a header click sorts each level's rows among themselves, which the view model does, not the grid.
    private void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (DataContext is not CodeMetricsViewModel model || !Enum.TryParse<CodeMetricColumn>(e.Column.SortMemberPath, out var column)) return;
        model.SortCommand.Execute(column);
        foreach (var other in MetricsTable.Columns) other.SortDirection = null;
        e.Column.SortDirection = model.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
    }

    // Right opens the selected row and Left closes it or goes to the row above it, as in a tree.
    private void OnTableKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not CodeMetricsViewModel { SelectedRow: { } row } model || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.Right && row.HasChildren && !row.ShowsChildren)
        {
            row.ShowsChildren = true;
            e.Handled = true;
        }
        else if (e.Key == Key.Left && row.HasChildren && row.ShowsChildren)
        {
            row.ShowsChildren = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Left && row.Parent is { } parent && model.Rows.Contains(parent))
        {
            model.SelectedRow = parent;
            MetricsTable.ScrollIntoView(parent);
            e.Handled = true;
        }
    }
}
