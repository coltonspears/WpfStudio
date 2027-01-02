using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.App.Controls.Editor.Grammars;
using WpfStudio.App.Services;
using WpfStudio.Extensions.Grammars.Typing;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// What a keystroke does in a language whose brackets and indents an extension describes.
/// </summary>
/// <param name="owner">The editor.</param>
internal sealed class RuleTyping(EditorSurface owner)
{
    private static readonly string[] s_places = ["comment", "string"];

    private bool ShouldClosePairs => owner.ViewModel?.Preferences?.AutoCloseBrackets ?? true;

    /// <summary>
    /// Finds what typing something changes beyond the text itself.
    /// </summary>
    /// <param name="rules">The language.</param>
    /// <param name="input">What is typed.</param>
    /// <returns>Null when nothing special happens.</returns>
    public XamlTypingEdit? Type(LanguageRules rules, string input)
    {
        if (!owner.TextArea.Selection.IsEmpty)
        {
            return ShouldClosePairs && owner.TextArea.Selection is not RectangleSelection
                ? Write(PairTyping.Surround(rules, owner.Text, owner.SelectionStart, owner.SelectionLength, input))
                : null;
        }

        var place = Place();
        if (input == "\n")
        {
            return Write(EnterTyping.Enter(rules, place));
        }

        return ShouldClosePairs ? Write(PairTyping.Type(rules, place, input)) : null;
    }

    /// <summary>
    /// Finds what Backspace removes between a pair with nothing in it.
    /// </summary>
    /// <param name="rules">The language.</param>
    /// <returns>Null when it removes one character as always.</returns>
    public XamlTypingEdit? Backspace(LanguageRules rules) => ShouldClosePairs ? Write(PairTyping.Backspace(rules, Place())) : null;

    private TypingPlace Place()
    {
        var newLine = TextUtilities.GetNewLineFromDocument(owner.Document, owner.TextArea.Caret.Line);

        return new TypingPlace(owner.Text, owner.CaretOffset, owner.Options.IndentationString, newLine) { Within = FindPlace() };
    }

    private string? FindPlace()
    {
        var highlighter = owner.TextArea.TextView.Services.GetService(typeof(IHighlighter)) as GrammarHighlighter;
        for (var names = highlighter?.NamesAt(owner.CaretOffset); names is not null; names = names.Outer)
        {
            if (s_places.FirstOrDefault(place => names.Name.StartsWith(place, StringComparison.Ordinal)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static XamlTypingEdit? Write(TypingEdit? edit) => edit is null ? null : new XamlTypingEdit(new Contracts.TextEdit(edit.Start, edit.Length, edit.Text), edit.Caret);
}
