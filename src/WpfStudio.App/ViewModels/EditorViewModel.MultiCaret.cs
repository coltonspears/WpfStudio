using WpfStudio.Core.Text.MultiCaret;

namespace WpfStudio.App.ViewModels;

public sealed partial class EditorViewModel
{
    /// <summary>A caret command from the menu or the command palette, for the editor showing this file to carry out.</summary>
    public event Action<MultiCaretCommand>? CaretsRequested;

    /// <summary>Asks the editor showing this file to add, remove or reset carets. False when no editor shows it.</summary>
    public bool RequestCarets(MultiCaretCommand command)
    {
        if (CaretsRequested is not { } handler) return false;
        handler(command);
        return true;
    }
}
