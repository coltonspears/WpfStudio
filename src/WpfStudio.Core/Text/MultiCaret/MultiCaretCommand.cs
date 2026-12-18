namespace WpfStudio.Core.Text.MultiCaret;

/// <summary>The caret commands of the Edit menu and the command palette, which the editor showing the file carries out.</summary>
public enum MultiCaretCommand
{
    /// <summary>Shift+Alt+.: select the next occurrence of the selection, or the word at the caret, and add it.</summary>
    AddNextOccurrence,
    /// <summary>Shift+Alt+;: select every occurrence in the file.</summary>
    SelectAllOccurrences,
    /// <summary>Shift+Alt+,: take away the caret added last.</summary>
    RemoveLastCaret,
    /// <summary>Ctrl+Alt+Up: add a caret on the line above.</summary>
    AddCaretAbove,
    /// <summary>Ctrl+Alt+Down: add a caret on the line below.</summary>
    AddCaretBelow,
    /// <summary>Esc: back to the primary caret alone.</summary>
    SingleCaret,
}
