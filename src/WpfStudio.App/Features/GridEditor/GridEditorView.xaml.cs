using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WpfStudio.App.Features.GridEditor;

public partial class GridEditorView : UserControl
{
    private GridEditorViewModel? _model;
    private GridEditorDeleteQuestion? _question;

    public GridEditorView()
    {
        InitializeComponent();
        // Each time the form opens the keyboard goes to the caret's row, so the keys and Esc work at once.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => RowsTable.FocusSelected());
        };
        DataContextChanged += (_, e) =>
        {
            if (_model is not null) _model.PropertyChanged -= ModelChanged;
            _model = e.NewValue as GridEditorViewModel;
            if (_model is not null) _model.PropertyChanged += ModelChanged;
        };
    }

    /// <summary>Once the delete question is answered the keyboard goes back to the table it was asked from.</summary>
    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GridEditorViewModel.PendingDelete) || _model is null) return;
        var asked = _question;
        _question = _model.PendingDelete;
        if (_question is null && asked is not null && _model.IsOpen)
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (asked.Table.IsRows ? RowsTable : ColumnsTable).FocusSelected());
    }
}
