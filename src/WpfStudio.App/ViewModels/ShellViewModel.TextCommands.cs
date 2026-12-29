using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Controls;

namespace WpfStudio.App.ViewModels;

public sealed partial class ShellViewModel
{
    /// <summary>Runs a command of Edit > Lines and case in the active editor.</summary>
    /// <param name="command">The name of a <see cref="TextCommand"/>.</param>
    [RelayCommand]
    private void EditText(string? command)
    {
        if (!Enum.TryParse<TextCommand>(command, out var parsed)) return;
        if (ActiveDocument?.TextCommandRunner is not { } run)
        {
            Status = "Open a file to use this command";
            return;
        }
        if (!run(parsed)) Status = NothingToDo(parsed);
    }

    private static string NothingToDo(TextCommand command) => command switch
    {
        TextCommand.MatchingBracket or TextCommand.SelectToMatchingBracket => "There is no bracket or tag around the caret",
        TextCommand.Uppercase or TextCommand.Lowercase => "Select text, or put the caret in a word, to change its case",
        TextCommand.JoinLines => "There is no line below to join",
        _ => "Select the lines first",
    };

    private IEnumerable<PaletteEntry> TextCommands()
    {
        yield return Entry(TextCommand.MatchingBracket, "Go to the matching bracket or tag", "Between the brackets of a pair, or the tags of an element; from inside a block, to where it opens", "Ctrl+]");
        yield return Entry(TextCommand.SelectToMatchingBracket, "Select to the matching bracket or tag", "", "Ctrl+Shift+]");
        yield return Entry(TextCommand.JoinLines, "Join lines", "The selected lines become one, or the caret's line takes in the next", "Shift+Alt+L, Shift+Alt+J");
        yield return Entry(TextCommand.SortLines, "Sort the selected lines", "A to Z", "Shift+Alt+L, Shift+Alt+S");
        yield return Entry(TextCommand.SortLinesDescending, "Sort the selected lines, Z to A", "");
        yield return Entry(TextCommand.RemoveDuplicateLines, "Remove repeated lines", "Of the selected lines, the first of each stays");
        yield return Entry(TextCommand.Uppercase, "Make uppercase", "The selection, or the word at the caret", "Ctrl+Shift+U");
        yield return Entry(TextCommand.Lowercase, "Make lowercase", "The selection, or the word at the caret", "Ctrl+U");

        PaletteEntry Entry(TextCommand command, string title, string detail, string shortcut = "") =>
            Command("Edit", title, EditTextCommand, command.ToString(), shortcut, detail: detail);
    }
}
