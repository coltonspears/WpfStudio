using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.ViewModels;

/// <summary>The command palette's way to the XAML colour picker, for a keyboard user.</summary>
public sealed partial class ShellViewModel
{
    [RelayCommand]
    private void PickXamlColour()
    {
        if (ActiveDocument is not { IsXaml: true } editor)
        {
            Status = "Open a XAML file and put the caret in a colour value to pick a colour";
            return;
        }
        if (editor.IsReadOnly)
        {
            Status = "This file is read-only";
            return;
        }
        if (!editor.RequestXamlColourPick()) Status = "Show the XAML file's editor to pick a colour";
    }
}
