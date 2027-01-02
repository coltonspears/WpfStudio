using System.ComponentModel.Design;
using System.Windows.Input;

namespace WpfStudio.Extensions.Host.Editing.Commands;

/// <summary>
/// What the editor does by itself once extensions have let a command through.
/// </summary>
internal interface IEditorDefaults
{
    /// <summary>
    /// Runs a command of the editor.
    /// </summary>
    /// <param name="command">The command.</param>
    void Run(RoutedCommand command);

    /// <summary>
    /// Types a character.
    /// </summary>
    /// <param name="character">The character.</param>
    void Type(char character);

    /// <summary>
    /// Lets the Escape key do what it does.
    /// </summary>
    void Cancel();

    /// <summary>
    /// Runs a command that the editor does itself although WPF has none for it.
    /// </summary>
    /// <param name="id">The command.</param>
    /// <returns>False if the window does it.</returns>
    bool TryRun(CommandID id);
}
