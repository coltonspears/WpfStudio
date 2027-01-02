using Microsoft.VisualStudio.Text;
using Selection = Microsoft.VisualStudio.Text.Selection;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// Keeps the caret of the editor and the first one of the model of several carets at the same place. Only the editor's is on the screen.
/// </summary>
internal sealed class SelectionLink
{
    private readonly EditorView _view;
    private bool _isBusy;

    /// <summary>
    /// Begins to keep both the same.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="broker">The model of several carets.</param>
    public SelectionLink(EditorView view, IMultiSelectionBroker broker)
    {
        _view = view;
        Broker = broker;
        Read();
        broker.MultiSelectionSessionChanged += OnModelChanged;
    }

    /// <summary>
    /// The model of several carets.
    /// </summary>
    public IMultiSelectionBroker Broker { get; }

    /// <summary>
    /// Takes over the place of the editor's caret.
    /// </summary>
    public void Read()
    {
        // The model learns of a new text with the layout.
        if (_isBusy || Broker.CurrentSnapshot != _view.TextSnapshot)
        {
            return;
        }

        var selection = new Selection(_view.Selection.AnchorPoint, _view.Selection.ActivePoint);
        if (selection != Broker.PrimarySelection)
        {
            _isBusy = true;
            try
            {
                Broker.SetSelection(selection);
            }
            finally
            {
                _isBusy = false;
            }
        }
    }

    private void OnModelChanged(object? sender, EventArgs e)
    {
        if (_isBusy || Broker.CurrentSnapshot != _view.TextSnapshot)
        {
            return;
        }

        _isBusy = true;
        try
        {
            var selection = Broker.PrimarySelection;
            if (selection.IsEmpty)
            {
                _view.Selection.Clear();
                _view.Caret.MoveTo(selection.InsertionPoint, selection.InsertionPointAffinity);
            }
            else
            {
                _view.Selection.Select(selection.AnchorPoint, selection.ActivePoint);
            }
        }
        finally
        {
            _isBusy = false;
        }
    }
}
