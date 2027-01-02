using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// A message or question of an extension.
/// </summary>
/// <param name="Title">The dialog's title.</param>
/// <param name="Text">The message.</param>
/// <param name="Kind">How serious it is.</param>
/// <param name="Buttons">The texts of the buttons, in order.</param>
/// <param name="DefaultButton">The number of the button that Enter presses.</param>
public sealed record IdeQuestion(string Title, string Text, InfoBarKind Kind, IReadOnlyList<string> Buttons, int DefaultButton)
{
    /// <summary>
    /// What the extension shows in the dialog below the text. Null for nothing.
    /// </summary>
    public object? Content { get; init; }
}
