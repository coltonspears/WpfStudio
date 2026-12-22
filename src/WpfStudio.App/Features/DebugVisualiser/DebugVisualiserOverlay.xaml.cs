using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using WpfStudio.App.Controls;
using WpfStudio.Core.Debugging.DebugVisualiser;

namespace WpfStudio.App.Features.DebugVisualiser;

public partial class DebugVisualiserOverlay : UserControl
{
    private IInputElement? returnFocus;

    public DebugVisualiserOverlay() => InitializeComponent();

    /// <summary>
    /// Opening takes the keyboard, so Esc reaches the overlay, and closing gives it back to where it was, usually the
    /// debugger's tree. The overlay is built when first opened and then kept, so this runs on every open and close.
    /// </summary>
    private void OverlayVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            returnFocus = Keyboard.FocusedElement is DependencyObject focused && IsAncestorOf(focused) ? null : Keyboard.FocusedElement;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (IsVisible) CloseButton.Focus();
            });
        }
        else
        {
            if (returnFocus is UIElement { IsVisible: true } target) target.Focus();
            returnFocus = null;
        }
    }
}

/// <summary>
/// Shows read-only text in an AvalonEdit editor, whose text is not a dependency property, with the highlighting of
/// its language and the find bar the code editors have (Ctrl+F, F3, Shift+F3).
/// </summary>
public static class DebugVisualiserEditor
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(DebugVisualiserEditor), new PropertyMetadata("", TextChanged));
    public static readonly DependencyProperty LanguageProperty = DependencyProperty.RegisterAttached("Language", typeof(string), typeof(DebugVisualiserEditor), new PropertyMetadata("text", LanguageChanged));
    private static readonly DependencyProperty SearchInstalledProperty = DependencyProperty.RegisterAttached("SearchInstalled", typeof(bool), typeof(DebugVisualiserEditor), new PropertyMetadata(false));

    public static string GetText(DependencyObject target) => (string)target.GetValue(TextProperty);
    public static void SetText(DependencyObject target, string value) => target.SetValue(TextProperty, value);
    public static string GetLanguage(DependencyObject target) => (string)target.GetValue(LanguageProperty);
    public static void SetLanguage(DependencyObject target, string value) => target.SetValue(LanguageProperty, value);

    private static void TextChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not TextEditor editor) return;
        if (!(bool)editor.GetValue(SearchInstalledProperty))
        {
            editor.SetValue(SearchInstalledProperty, true);
            ICSharpCode.AvalonEdit.Search.SearchPanel.Install(editor);
        }
        var text = args.NewValue as string ?? "";
        if (editor.Text == text) return;
        editor.Text = text;
        editor.ScrollToHome();
    }

    private static void LanguageChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is TextEditor editor)
            editor.SyntaxHighlighting = SyntaxHighlightingSelector.For(args.NewValue switch { "json" => "value.json", "xml" => "value.xml", _ => null });
    }
}

/// <summary>
/// Gives the table visualiser's grid one column per name, bound to that cell of each row. Sorting is the view model's,
/// over the rows read so far; double-clicking a cell asks the view model to open it.
/// </summary>
public static class DebugVisualiserGrid
{
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.RegisterAttached("Columns", typeof(IReadOnlyList<string>), typeof(DebugVisualiserGrid), new PropertyMetadata(null, ColumnsChanged));
    private static readonly DependencyProperty AttachedProperty = DependencyProperty.RegisterAttached("Attached", typeof(bool), typeof(DebugVisualiserGrid), new PropertyMetadata(false));

    public static IReadOnlyList<string>? GetColumns(DependencyObject target) => (IReadOnlyList<string>?)target.GetValue(ColumnsProperty);
    public static void SetColumns(DependencyObject target, IReadOnlyList<string>? value) => target.SetValue(ColumnsProperty, value);

    private static void ColumnsChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not DataGrid grid) return;
        if (!(bool)grid.GetValue(AttachedProperty))
        {
            grid.SetValue(AttachedProperty, true);
            grid.Sorting += Sorting;
            grid.MouseDoubleClick += DoubleClick;
        }
        grid.Columns.Clear();
        if (args.NewValue is not IReadOnlyList<string> names) return;
        for (var index = 0; index < names.Count; index++)
        {
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = names[index],
                Binding = new Binding($"Cells[{index}].Display") { Mode = BindingMode.OneWay },
                SortMemberPath = names[index],
                MaxWidth = 420,
                IsReadOnly = true
            });
        }
    }

    private static void Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (sender is not DataGrid { DataContext: DebugVisualiserTableViewModel table } grid) return;
        table.SortBy(grid.Columns.IndexOf(e.Column));
        foreach (var column in grid.Columns) column.SortDirection = null;
        if (table.SortColumn is { } sorted && sorted < grid.Columns.Count)
            grid.Columns[sorted].SortDirection = table.SortDescending ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending;
    }

    private static void DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid { DataContext: DebugVisualiserTableViewModel table } grid) return;
        var element = e.OriginalSource as DependencyObject;
        while (element is not null and not DataGridCell) element = element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        if (element is not DataGridCell { DataContext: DebugVisualiserRow row } cell) return;
        var index = grid.Columns.IndexOf(cell.Column);
        if (index < 0 || index >= row.Cells.Count) return;
        table.OpenCellCommand.Execute(row.Cells[index]);
        e.Handled = true;
    }
}
