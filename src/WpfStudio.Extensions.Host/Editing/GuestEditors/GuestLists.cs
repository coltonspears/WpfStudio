using System.Windows.Input;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensions.Host.Editing.Languages.Completion;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// Offers what extensions have for the text in an editor that one of them has made, as the user types there or asks for it.
/// </summary>
internal sealed class GuestLists : IDisposable
{
    private readonly EditorView _view;
    private readonly GuestCompletion _completion;
    private readonly IEditorMaker _maker;
    private readonly ITroubles _troubles;
    private CancellationTokenSource _search = new();

    /// <summary>
    /// Begins to watch what is typed.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="completion">What extensions have for its text.</param>
    /// <param name="maker">Shows the list.</param>
    /// <param name="troubles">Takes what goes wrong in extensions.</param>
    public GuestLists(EditorView view, GuestCompletion completion, IEditorMaker maker, ITroubles troubles)
    {
        _view = view;
        _completion = completion;
        _maker = maker;
        _troubles = troubles;
        view.Area.TextEntered += OnTextEntered;
    }

    /// <summary>
    /// Opens the list because the user asks for it.
    /// </summary>
    public void Show() => _ = ShowAsync(typed: null);

    /// <inheritdoc/>
    public void Dispose()
    {
        _view.Area.TextEntered -= OnTextEntered;
        _search.Cancel();
        _search.Dispose();
        _completion.Session?.Dismiss();
    }

    private void OnTextEntered(object sender, TextCompositionEventArgs e)
    {
        // An open list narrows by itself.
        if (e.Text is [var typed] && !char.IsControl(typed) && _completion.Session is not { IsShown: true })
        {
            _ = ShowAsync(typed);
        }
    }

    private async Task ShowAsync(char? typed)
    {
        await _search.CancelAsync();
        _search.Dispose();
        _search = new CancellationTokenSource();
        var token = _search.Token;
        try
        {
            if (await _completion.OfferAsync(_view.Editor.CaretOffset, typed, token) is not { } offer)
            {
                return;
            }

            if (token.IsCancellationRequested || _view.IsClosed || _view.Editor.CaretOffset < offer.Start)
            {
                offer.Listener?.OnGone();

                return;
            }

            _maker.ShowList(_view.Editor, offer, (item, character) => _ = AcceptAsync(item, character));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _troubles.Tell(_view.TextBuffer.ContentType.DisplayName, error);
        }
        catch (OperationCanceledException)
        {
            // More has been typed, and the search for that is under way.
        }
    }

    private async Task AcceptAsync(ICompletionItem item, string? typed)
    {
        try
        {
            var editor = _view.Editor;
            var change = await item.AcceptAsync(editor.CaretOffset, 0, typed?[0]);
            using (editor.Document.RunUpdate())
            {
                foreach (var edit in change.Edits.OrderByDescending(edit => edit.Start))
                {
                    editor.Document.Replace(edit.Start, edit.Length, edit.Text);
                }
            }

            if (typed is not null && !change.HasTypedCharacter)
            {
                // This list has done its work, and the character may open the next one.
                _completion.Session?.Dismiss();
                _view.Area.PerformTextInput(typed);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _troubles.Tell(_view.TextBuffer.ContentType.DisplayName, error);
        }
    }
}
