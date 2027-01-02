using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Margins;
using WpfStudio.Extensions.Host.Editing.Views;
using WpfStudio.Extensions.Host.NewModel.Windows;
using Task = System.Threading.Tasks.Task;
using TextRange = Microsoft.VisualStudio.Extensibility.Editor.TextRange;
using TextEdit = Microsoft.VisualStudio.Extensibility.Editor.TextEdit;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// Tells something of an extension what happens in one editor, until the editor closes.
/// </summary>
internal sealed class GuestLink
{
    private readonly EditorGuest _guest;
    private readonly EditorView _view;
    private EditorState _last;

    /// <summary>
    /// Begins to tell.
    /// </summary>
    /// <param name="guest">What the extension adds.</param>
    /// <param name="view">The editor.</param>
    public GuestLink(EditorGuest guest, EditorView view)
    {
        _guest = guest;
        _view = view;
        _last = new EditorState(view);
        var opened = _last;
        if (guest.Part is ITextViewOpenClosedListener listener)
        {
            _ = guest.Work.AddAsync(() => listener.TextViewOpenedAsync(opened, CancellationToken.None));
        }

        if (guest.Part is ITextViewMarginProvider provider)
        {
            _ = guest.Work.AddAsync(() => AddMarginAsync(provider, opened));
        }

        if (guest.Part is ITextViewChangedListener)
        {
            view.TextBuffer.Changed += OnTextChanged;
            view.Caret.PositionChanged += OnMoved;
            view.Selection.SelectionChanged += OnMoved;
        }

        view.Closed += OnClosed;
    }

    private async Task AddMarginAsync(ITextViewMarginProvider provider, EditorState state)
    {
        var configuration = provider.TextViewMarginProviderConfiguration;
        var content = await provider.CreateVisualElementAsync(state, CancellationToken.None);
        var element = await RemoteView.MakeAsync(content);
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
        if (!_view.IsClosed && _view.Properties.TryGetProperty(typeof(IWpfTextViewHost), out EditorViewHost host))
        {
            host.Add(configuration.MarginContainer.ToString(), new ElementMargin(provider.GetType().FullName ?? "", element, content));
        }
    }

    private void OnTextChanged(object? sender, TextContentChangedEventArgs e)
    {
        var before = DocumentText.Of(_view.Text, e.Before);
        Tell([.. e.Changes.Select(change => new TextEdit(new TextRange(before, change.OldPosition, change.OldLength), change.NewText))]);
    }

    private void OnMoved(object? sender, EventArgs e)
    {
        // The caret also moves as the text changes. What happened to the text is told then, and the caret with it.
        if (_view.TextSnapshot == _last.Text.Snapshot)
        {
            Tell([]);
        }
    }

    private void Tell(IReadOnlyList<TextEdit> edits)
    {
        var before = _last;
        var after = new EditorState(_view);
        _last = after;
        if (edits.Count == 0 && before.Document == after.Document && before.Selection == after.Selection)
        {
            return;
        }

        if (_guest.Part is ITextViewChangedListener listener)
        {
            _ = _guest.Work.AddAsync(() => listener.TextViewChangedAsync(new TextViewChangedArgs(before, after, edits), CancellationToken.None));
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _view.Closed -= OnClosed;
        _view.TextBuffer.Changed -= OnTextChanged;
        _view.Caret.PositionChanged -= OnMoved;
        _view.Selection.SelectionChanged -= OnMoved;
        var last = _last;
        if (_guest.Part is ITextViewOpenClosedListener listener)
        {
            _ = _guest.Work.AddAsync(() => listener.TextViewClosedAsync(last, CancellationToken.None));
        }
    }
}
