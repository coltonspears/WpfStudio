using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Editing;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// The keyboard of tests.
/// </summary>
internal static class TypingEx
{
    /// <summary>
    /// Types as the keyboard would.
    /// </summary>
    /// <param name="area">Where the caret is.</param>
    /// <param name="text">The characters.</param>
    public static void Type(this TextArea area, string text)
    {
        foreach (var character in text)
        {
            var composition = new TextComposition(InputManager.Current, area, character.ToString());
            var before = new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
            {
                RoutedEvent = UIElement.PreviewTextInputEvent
            };
            area.RaiseEvent(before);
            if (!before.Handled)
            {
                area.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
                {
                    RoutedEvent = UIElement.TextInputEvent
                });
            }
        }
    }
}
