using System.Windows.Documents;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Document;

namespace WpfStudio.App.Controls.Editor.Documentation;

/// <summary>
/// Tells what a command would delete: past the line the caret is on, or the selection.
/// </summary>
internal static class DeletionReach
{
    private static readonly ICommand[] SelectionDeletions =
    [
        EditingCommands.Backspace,
        EditingCommands.Delete,
        EditingCommands.DeletePreviousWord,
        EditingCommands.DeleteNextWord,
        ApplicationCommands.Cut,
        ApplicationCommands.Paste,
    ];

    /// <summary>
    /// <paramref name="command"/> takes the selected text away, if there is any.
    /// </summary>
    public static bool IncludesSelection(ICommand command) => SelectionDeletions.Contains(command);

    /// <summary>
    /// The line end that <paramref name="command"/> would delete across from <paramref name="caret"/>. Null when it stays within the line,
    /// or is no deletion.
    /// </summary>
    public static int? Of(ICommand command, TextDocument document, int caret)
    {
        var line = document.GetLineByOffset(caret);

        if (IsBackward(command, document, line, caret))
        {
            return line.PreviousLine?.EndOffset;
        }

        return IsForward(command, document, line, caret) ? line.EndOffset : null;
    }

    private static bool IsBackward(ICommand command, TextDocument document, DocumentLine line, int caret)
    {
        var isInIndentation = caret <= TextUtilities.GetLeadingWhitespace(document, line).EndOffset;

        return (command == EditingCommands.Backspace && caret == line.Offset)
            || (command == EditingCommands.DeletePreviousWord && isInIndentation);
    }

    private static bool IsForward(ICommand command, TextDocument document, DocumentLine line, int caret)
    {
        var isBeforeBlanks = string.IsNullOrWhiteSpace(document.GetText(caret, line.EndOffset - caret));

        return (command == EditingCommands.Delete && caret == line.EndOffset)
            || (command == EditingCommands.DeleteNextWord && isBeforeBlanks);
    }
}
