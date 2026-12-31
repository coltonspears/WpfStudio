using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;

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

    /// <summary>Shows a second view of the active file in its tab, moves it there, or takes it away where it is.</summary>
    [RelayCommand]
    private void SplitEditor(SecondView place)
    {
        if (ActiveDocument is not { } document)
        {
            Status = "Open a file to see it twice";
            return;
        }
        document.SecondView = document.SecondView == place ? SecondView.None : place;
    }

    /// <summary>Turns a setting of the text editor that is changed while reading, such as word wrap, on or off.</summary>
    [RelayCommand]
    private void ToggleEditorOption(string? option)
    {
        switch (option)
        {
            case nameof(EditorPreferences.WordWrap):
                Editor.WordWrap = !Editor.WordWrap;
                Status = Editor.WordWrap ? "Long lines are wrapped" : "Long lines are not wrapped";
                break;
            case nameof(EditorPreferences.ShowWhitespace):
                Editor.ShowWhitespace = !Editor.ShowWhitespace;
                Status = Editor.ShowWhitespace ? "White space is shown" : "White space is not shown";
                break;
            case nameof(EditorPreferences.ShouldHideDocumentation):
                Editor.ShouldHideDocumentation = !Editor.ShouldHideDocumentation;
                Status = Editor.ShouldHideDocumentation ? "Documentation comments are hidden" : "Documentation comments are shown";
                break;
        }
    }

    private static string NothingToDo(TextCommand command) => command switch
    {
        TextCommand.MatchingBracket or TextCommand.SelectToMatchingBracket => "There is no bracket or tag around the caret",
        TextCommand.Uppercase or TextCommand.Lowercase => "Select text, or put the caret in a word, to change its case",
        TextCommand.JoinLines => "There is no line below to join",
        TextCommand.NextUse or TextCommand.PreviousUse => "The caret is at no name that is used elsewhere in this file",
        _ => "Select the lines first",
    };

    private IEnumerable<PaletteEntry> TextCommands()
    {
        yield return Command("Window", "Second view of the file below", SplitEditorCommand, SecondView.Below, icon: "SplitView", detail: "Two places of the active file in its tab; again to go back to one");
        yield return Command("Window", "Second view of the file beside", SplitEditorCommand, SecondView.Beside, icon: "SplitView", detail: "Two places of the active file in its tab; again to go back to one");
        yield return Command("View", "Word wrap", ToggleEditorOptionCommand, nameof(EditorPreferences.WordWrap), "Ctrl+E, Ctrl+W", detail: Editor.WordWrap ? "On" : "Off");
        yield return Command("View", "White space", ToggleEditorOptionCommand, nameof(EditorPreferences.ShowWhitespace), "Ctrl+R, Ctrl+W", detail: Editor.ShowWhitespace ? "On" : "Off");
        yield return Command(
            "View",
            "Hide documentation comments",
            ToggleEditorOptionCommand,
            nameof(EditorPreferences.ShouldHideDocumentation),
            detail: Editor.ShouldHideDocumentation ? "On" : "Off");
        yield return Entry(TextCommand.MatchingBracket, "Go to the matching bracket or tag", "Between the brackets of a pair, or the tags of an element; from inside a block, to where it opens", "Ctrl+]");
        yield return Entry(TextCommand.SelectToMatchingBracket, "Select to the matching bracket or tag", "", "Ctrl+Shift+]");
        yield return Entry(TextCommand.NextUse, "Next use of the name at the caret", "In this file; in C# only what is the same symbol", "Ctrl+Shift+Down");
        yield return Entry(TextCommand.PreviousUse, "Previous use of the name at the caret", "In this file; in C# only what is the same symbol", "Ctrl+Shift+Up");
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
