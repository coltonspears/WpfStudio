using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using WpfStudio.App.Services;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensions.Host.Editing.GuestEditors;

namespace WpfStudio.App.Features.Extensions.Editors.Guests;

/// <summary>
/// Gives the editors that extensions make the font and the colours of WpfStudio's own.
/// </summary>
/// <param name="preferences">How the user wants editors to look.</param>
internal sealed class EditorMaker(EditorPreferences preferences) : IEditorMaker
{
    /// <inheritdoc/>
    public TextEditor Create()
    {
        var editor = new TextEditor();
        editor.SetResourceReference(Control.BackgroundProperty, "EditorBrush");
        editor.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        editor.SetResourceReference(TextEditor.LineNumbersForegroundProperty, "GutterTextBrush");
        editor.SetBinding(Control.FontFamilyProperty, Follow(nameof(EditorPreferences.EditorFont)));
        editor.SetBinding(Control.FontSizeProperty, Follow(nameof(EditorPreferences.FontSize)));

        // The height of a line belongs to the text alone, as in the editors of files.
        var area = editor.TextArea;
        area.SetBinding(TextElement.FontFamilyProperty, Follow(nameof(EditorPreferences.EditorLineFont)));
        area.SetBinding(TextElement.FontWeightProperty, Follow(nameof(EditorPreferences.EditorFontWeight)));
        area.SetResourceReference(TextArea.SelectionBrushProperty, "EditorSelectionBrush");
        area.SelectionBorder = null;
        area.SelectionForeground = null;

        return editor;
    }

    /// <inheritdoc/>
    public void ShowList(TextEditor editor, CompletionOffer offer, Action<ICompletionItem, string?> accept) => new GuestList(editor, offer, accept).Show();

    private Binding Follow(string preference) => new(preference)
    {
        Source = preferences
    };
}
