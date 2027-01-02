using System.ComponentModel.Design;
using System.Windows.Input;
using Microsoft.VisualStudio.Text.Editor.Commanding;

namespace WpfStudio.Extensions.Host.Editing.Commands;

/// <summary>
/// A command of the editor, in the forms in which extensions and WPF know it.
/// </summary>
/// <param name="Id">The id in Visual Studio.</param>
/// <param name="Routed">The command that the editor listens to. Null for Escape, which the editor sees as a key.</param>
/// <param name="Handle">Asks the handlers of extensions, and then whatever comes after them.</param>
internal sealed record EditorCommand(CommandID Id, RoutedCommand? Routed, Action<IEditorCommandHandlerService, Action> Handle);
