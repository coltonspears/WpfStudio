using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Features.Documents;

/// <summary>Shows a <see cref="DocumentPreviewViewModel"/>'s rows and columns. A double click on a row goes to its line in the text.</summary>
public partial class TableView : UserControl
{
    private const double NarrowestColumn = 60, WidestColumn = 380;
    private DocumentPreviewViewModel? _preview;

    public TableView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Observe();
        Loaded += (_, _) => Observe();
        Unloaded += (_, _) => Observe();
        Cells.MouseDoubleClick += OnDoubleClick;
    }

    /// <summary>Attaches to what is to be shown now: a view is taken off the screen with its tab and can come back with another document.</summary>
    private void Observe()
    {
        var preview = IsLoaded && DataContext is DocumentPreviewViewModel { Kind: PreviewKind.Table } shown ? shown : null;
        if (ReferenceEquals(preview, _preview)) return;
        if (_preview is { } previous) previous.PropertyChanged -= PreviewChanged;
        _preview = preview;
        if (preview is not null) preview.PropertyChanged += PreviewChanged;
        Cells.ItemsSource = null;
        Cells.Columns.Clear();
        Update();
    }

    private void PreviewChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DocumentPreviewViewModel.Table)) Update();
    }

    private void Update()
    {
        if (_preview?.Table is not { } table) return;
        // Typing in the text seldom changes the columns. Left as they are, they keep the widths the user gave them.
        if (!Cells.Columns.Skip(1).Select(column => column.Header as string).SequenceEqual(table.Columns.Select(column => column.Name)))
        {
            Cells.Columns.Clear();
            Cells.Columns.Add(Column("", nameof(DelimitedRow.Line), "TableLine", width: 52));
            foreach (var column in table.Columns)
            {
                // Values are in the order of the file's columns, whatever their names; two can have the same one.
                var cells = Column(column.Name, $"[{column.Index}]", column.IsNumeric ? "TableNumber" : "TableText", Math.Clamp(column.Length * 7.2 + 24, NarrowestColumn, WidestColumn));
                if (column.IsNumeric) cells.HeaderStyle = (Style)FindResource("TableNumberHeader");
                Cells.Columns.Add(cells);
            }
        }
        var offset = Scroller()?.VerticalOffset ?? 0;
        Cells.ItemsSource = table.Rows;
        if (offset > 0)
        {
            Cells.UpdateLayout();
            Scroller()?.ScrollToVerticalOffset(offset);
        }

        DataGridTextColumn Column(string name, string path, string style, double width) => new()
        {
            Header = name,
            Width = width,
            // The rows never change, they are replaced. Watching each cell for changes would be a cost for nothing.
            Binding = new Binding(path) { Mode = BindingMode.OneTime, Converter = OneLineConverter.Instance },
            ClipboardContentBinding = new Binding(path) { Mode = BindingMode.OneTime },
            ElementStyle = (Style)FindResource(style)
        };
    }

    private ScrollViewer? Scroller() => Find(Cells);

    private static ScrollViewer? Find(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child as ScrollViewer is { } found || (found = Find(child)!) is not null) return found;
        }
        return null;
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs args)
    {
        if (args.ChangedButton != MouseButton.Left || args.OriginalSource is not DependencyObject clicked || ItemsControl.ContainerFromElement(Cells, clicked) is not DataGridRow { Item: DelimitedRow row }) return;
        _preview?.ShowLine(row.Line);
        args.Handled = true;
    }

    /// <summary>A value with line breaks in it, on the one line a row has.</summary>
    private sealed class OneLineConverter : IValueConverter
    {
        public static OneLineConverter Instance { get; } = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is string text && text.AsSpan().ContainsAny('\r', '\n') ? text.ReplaceLineEndings(" ⏎ ") : value;

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
