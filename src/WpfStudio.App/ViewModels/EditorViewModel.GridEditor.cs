using WpfStudio.Contracts;
using WpfStudio.Core.Xaml;

namespace WpfStudio.App.ViewModels;

public sealed partial class EditorViewModel
{
    /// <summary>
    /// "Insert row above/below…" when the caret is in a child of a Grid, or in one of its rows: each opens the grid editor with the row already
    /// inserted. Read on a worker: it parses the whole file, and Ctrl+. must not wait for that on the UI thread.
    /// </summary>
    internal static Task<XamlRefactoringOffer[]> GridEditorOffersAsync(XamlRefactoringRequest request, CancellationToken token) => Task.Run(() =>
    {
        if (request.SelectionLength > 0 || GridEditorReader.ReadAt(request.Document.Text, request.Document.Position).Grid is not { CaretRow: not null, Rows.CanEdit: true })
            return [];
        return new XamlRefactoringOffer[] { new(GridEditorKinds.InsertRowAbove, GridEditorKinds.InsertRowAboveTitle), new(GridEditorKinds.InsertRowBelow, GridEditorKinds.InsertRowBelowTitle) };
    }, token);
}
