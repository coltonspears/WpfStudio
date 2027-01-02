using System.Windows.Input;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Languages.Popups;

/// <summary>
/// Gives the keys that move through a list to the one that an extension has open. Enter and Tab stay with the extension.
/// </summary>
/// <param name="stack">What is open over the editor.</param>
internal sealed class SessionKeys(IIntellisenseSessionStack stack) : KeyProcessor
{
    /// <inheritdoc/>
    public override void PreviewKeyDown(KeyEventArgs args)
    {
        if (args.Handled || Keyboard.Modifiers != ModifierKeys.None || CommandOf(args.Key) is not { } command)
        {
            return;
        }

        foreach (var session in stack.Sessions.ToList())
        {
            if (session.Presenter is IIntellisenseCommandTarget target && target.ExecuteKeyboardCommand(command))
            {
                args.Handled = true;

                return;
            }

            if (command == IntellisenseKeyboardCommand.Escape)
            {
                session.Dismiss();
                args.Handled = true;

                return;
            }
        }
    }

    private static IntellisenseKeyboardCommand? CommandOf(Key key) => key switch
    {
        Key.Up       => IntellisenseKeyboardCommand.Up,
        Key.Down     => IntellisenseKeyboardCommand.Down,
        Key.PageUp   => IntellisenseKeyboardCommand.PageUp,
        Key.PageDown => IntellisenseKeyboardCommand.PageDown,
        Key.Escape   => IntellisenseKeyboardCommand.Escape,
        _            => null
    };
}
