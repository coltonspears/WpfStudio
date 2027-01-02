using System.ComponentModel.Design;
using System.Windows.Input;
using WpfStudio.Extensions.Host.Editing.Commands;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// The keys that ask for help with code, in an editor that an extension has made. The window has them too, but for the editor of the
/// open file.
/// </summary>
internal sealed class GuestKeys : IDisposable
{
    private readonly EditorView _view;
    private readonly CommandChain _chain;

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="chain">Takes the commands.</param>
    public GuestKeys(EditorView view, CommandChain chain)
    {
        _view = view;
        _chain = chain;
        view.Editor.PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <inheritdoc/>
    public void Dispose() => _view.Editor.PreviewKeyDown -= OnPreviewKeyDown;

    private static CommandID? CommandOf(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
        (Key.Space, ModifierKeys.Control)                      => EditorCommands.Complete,
        (Key.J, ModifierKeys.Control)                          => EditorCommands.ShowMembers,
        (Key.Space, ModifierKeys.Control | ModifierKeys.Shift) => EditorCommands.ShowParameters,
        _                                                      => null
    };

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!e.Handled && CommandOf(e.Key, Keyboard.Modifiers) is { } command)
        {
            e.Handled = true;
            _chain.Run(command, 0);
        }
    }
}
