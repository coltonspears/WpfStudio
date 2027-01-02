using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Controls.Editor.Help;
using WpfStudio.App.Services;
using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.App.Features.Extensions.Editors.Guests;

/// <summary>
/// The list of entries in an editor that an extension has made.
/// </summary>
internal sealed class GuestList
{
    private const double MaximumHeight = 312;

    private readonly TextEditor _editor;
    private readonly CompletionOffer _offer;
    private readonly CompletionWindow _window;
    private readonly int _openedAt;
    private ICompletionData? _unconfirmed;

    /// <summary>
    /// Fills the list.
    /// </summary>
    /// <param name="editor">The editor.</param>
    /// <param name="offer">The entries.</param>
    /// <param name="accept">Puts an entry into the text, with what the user typed to take it.</param>
    public GuestList(TextEditor editor, CompletionOffer offer, Action<ICompletionItem, string?> accept)
    {
        _editor = editor;
        _offer = offer;
        _openedAt = editor.CaretOffset;
        _window = new CompletionWindow(editor.TextArea)
        {
            StartOffset = offer.Start,
            EndOffset = Math.Max(offer.Start + offer.Length, _openedAt),
            CloseWhenCaretAtBeginning = offer.Start < _openedAt,
            MaxHeight = MaximumHeight
        };
        foreach (var item in offer.Items)
        {
            List.CompletionData.Add(new OfferedRow(editor, item, (_, typed) => accept(item, typed), report: null));
        }

        if (editor.TryFindResource("CodeCompletionList") is Style rows)
        {
            List.Style = rows;
        }

        _window.Width = CompletionRow.WidthFor([.. List.CompletionData.OfType<CompletionRow>()]);
        _ = new CompletionDetails(_window);
    }

    private CompletionList List => _window.CompletionList;

    private string Typed
    {
        get
        {
            var caret = _editor.CaretOffset;

            return caret > _window.StartOffset ? _editor.Document.GetText(_window.StartOffset, caret - _window.StartOffset) : "";
        }
    }

    /// <summary>
    /// Opens it.
    /// </summary>
    public void Show()
    {
        _window.SourceInitialized += OnSourceInitialized;
        _window.Closed += OnClosed;
        _editor.TextArea.Caret.PositionChanged += OnCaretMoved;
        _editor.TextArea.TextEntering += OnTextEntering;
        _window.Show();
        _offer.Listener?.OnShown(new ShownList(_window));

        var typed = Typed;
        CompletionLabel.SetQuery(_window, typed);
        if (typed.Length > 0)
        {
            List.SelectItem(typed);
        }

        List.SelectedItem ??= List.CompletionData.FirstOrDefault();
        _unconfirmed = List.SelectedItem;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (_editor.TryFindResource(Palette.ResourceKey) is Palette palette)
        {
            WindowChromeService.ApplyFrame(_window, palette);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _editor.TextArea.Caret.PositionChanged -= OnCaretMoved;
        _editor.TextArea.TextEntering -= OnTextEntering;

        // The list closes before it puts in the entry that was taken, and that one still counts.
        if (_offer.Listener is { } listener)
        {
            _ = _editor.Dispatcher.BeginInvoke(listener.OnGone);
        }
    }

    private void OnCaretMoved(object? sender, EventArgs e) => CompletionLabel.SetQuery(_window, Typed);

    // The extension says itself which characters take its entry. Others go on with the name, or end the list.
    private void OnTextEntering(object sender, TextCompositionEventArgs e)
    {
        if (e.Text is not [var typed, ..] || char.IsLetterOrDigit(typed) || typed == '_')
        {
            return;
        }

        var name = Typed + e.Text;
        if (List.CompletionData.Any(data => data.Text.Contains(name, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        // The entry that is selected at first isn't the user's choice: a closing bracket must not take it.
        var isChosen = !ReferenceEquals(List.SelectedItem, _unconfirmed) || _editor.CaretOffset != _openedAt;
        if (isChosen && List.SelectedItem is OfferedRow row && row.Item.IsTakenBy(typed))
        {
            List.RequestInsertion(e);
        }
        else
        {
            _window.Close();

            // At once, because this very character may open the next list.
            _offer.Listener?.OnGone();
        }
    }
}
