using System.Windows.Documents;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Document;

namespace WpfStudio.App.Controls.Editor.Documentation;

/// <summary>
/// Tells which deletions at the caret go past the line they start on.
/// </summary>
internal static class DeletionReach
{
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
