using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfStudio.App.Features.Resources;

/// <summary>
/// Makes the table's columns, one per culture file, whenever the family's cultures change, and turns the keys and clicks a grid
/// handles by itself into the table's commands: Alt+Enter and an edit of a value of several lines open the larger editor.
/// </summary>
public partial class ResxTableView : UserControl
{
    private ResxTableViewModel? _model;

    public ResxTableView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as ResxTableViewModel);
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as ResxTableViewModel);
        Table.BeginningEdit += OnBeginningEdit;
        Table.PreviewKeyDown += OnPreviewKeyDown;
        Table.PreviewMouseRightButtonDown += OnPreviewMouseRightButtonDown;
    }

    private void Attach(ResxTableViewModel? model)
    {
        if (ReferenceEquals(model, _model)) return;
        if (_model is not null) _model.Columns.CollectionChanged -= OnColumnsChanged;
        _model = model;
        if (_model is not null) _model.Columns.CollectionChanged += OnColumnsChanged;
        BuildColumns();
    }

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs args) => BuildColumns();

    private void BuildColumns()
    {
        // Columns are swapped only between edits: the view model changes them when it reads the files, not during a cell edit.
        Table.Columns.Clear();
        if (_model is null) return;
        var cellText = (Style)FindResource("CellText");
        Table.Columns.Add(new DataGridTemplateColumn { CellTemplate = (DataTemplate)FindResource("ExpandCell"), Width = new DataGridLength(28), CanUserResize = false });
        Table.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Binding(nameof(ResxRowViewModel.Name)) { Mode = BindingMode.OneWay }, IsReadOnly = true, ElementStyle = cellText, Width = new DataGridLength(180) });
        Table.Columns.Add(new DataGridTextColumn
        {
            Header = "Neutral", Binding = new Binding(nameof(ResxRowViewModel.NeutralValue)), ElementStyle = (Style)FindResource("TypedCellText"),
            Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 140
        });
        for (int i = 0; i < _model.Columns.Count; i++)
        {
            var column = _model.Columns[i];
            var missing = new Style(typeof(DataGridCell), (Style?)TryFindResource(typeof(DataGridCell)));
            var trigger = new DataTrigger { Binding = new Binding($"Cells[{i}].IsMissing"), Value = true };
            trigger.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("WarningSoftBrush")));
            trigger.Setters.Add(new Setter(ToolTipProperty, $"No {column.Culture} text: the neutral value is shown"));
            missing.Triggers.Add(trigger);
            Table.Columns.Add(new DataGridTextColumn
            {
                Header = column, HeaderTemplate = (DataTemplate)FindResource("CultureHeader"),
                Binding = new Binding($"Cells[{i}].Value"), ElementStyle = cellText, CellStyle = missing,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 120
            });
        }
        Table.Columns.Add(new DataGridTextColumn { Header = "Comment", Binding = new Binding(nameof(ResxRowViewModel.Comment)), ElementStyle = cellText, Width = new DataGridLength(160) });
    }

    // A type that is not a string is not edited as text, and a value of several lines does not fit a one-line cell.
    private void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs args)
    {
        if (args.Row.Item is not ResxRowViewModel row || _model is null) return;
        bool isComment = args.Column.Header as string == "Comment";
        if (!row.IsString && !isComment)
        {
            args.Cancel = true;
            return;
        }
        if (row.IsMultiLine || isComment && row.Comment.Contains('\n'))
        {
            args.Cancel = true;
            _model.ExpandRowCommand.Execute(row);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (_model is null) return;
        if (args.Key == Key.System && args.SystemKey == Key.Enter && Keyboard.Modifiers == ModifierKeys.Alt)
        {
            _model.ExpandRowCommand.Execute(_model.SelectedRow);
            args.Handled = true;
        }
    }

    // A right click selects the row under the pointer first, so the menu acts on the row that was clicked.
    private void OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs args)
    {
        for (var element = args.OriginalSource as DependencyObject; element is not null && element != Table; element = ParentOf(element))
            if (element is DataGridRow { Item: ResxRowViewModel row })
            {
                Table.SelectedItem = row;
                return;
            }
    }

    // Text in a cell is a Run, which is not in the visual tree.
    private static DependencyObject? ParentOf(DependencyObject element) =>
        element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
}
