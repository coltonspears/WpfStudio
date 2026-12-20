using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Text.MultiCaret;

namespace WpfStudio.App.ViewModels;

/// <summary>The Edit menu's caret commands. The editor handles the same keys itself; these reach it from the menu and the palette.</summary>
public sealed partial class ShellViewModel
{
    [RelayCommand]
    private void AddNextOccurrence() => RequestCarets(MultiCaretCommand.AddNextOccurrence);

    [RelayCommand]
    private void SelectAllOccurrences() => RequestCarets(MultiCaretCommand.SelectAllOccurrences);

    [RelayCommand]
    private void RemoveLastCaret() => RequestCarets(MultiCaretCommand.RemoveLastCaret);

    [RelayCommand]
    private void AddCaretAbove() => RequestCarets(MultiCaretCommand.AddCaretAbove);

    [RelayCommand]
    private void AddCaretBelow() => RequestCarets(MultiCaretCommand.AddCaretBelow);

    [RelayCommand]
    private void SingleCaret() => RequestCarets(MultiCaretCommand.SingleCaret);

    private void RequestCarets(MultiCaretCommand command)
    {
        if (ActiveDocument?.RequestCarets(command) != true) Status = "Open a file in the editor to add carets";
    }
}
