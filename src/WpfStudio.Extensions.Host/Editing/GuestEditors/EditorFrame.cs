using System.Windows.Controls;
using ICSharpCode.AvalonEdit;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// An editor of an extension with room for what is at its edges. This is what the extension puts into its window.
/// </summary>
internal sealed class EditorFrame : ContentControl
{
    /// <summary>
    /// Puts an editor into a frame.
    /// </summary>
    /// <param name="editor">The editor.</param>
    public EditorFrame(TextEditor editor)
    {
        Surroundings = new DockPanel();
        Surroundings.Children.Add(editor);
        Content = Surroundings;
    }

    /// <summary>
    /// The panel around the editor.
    /// </summary>
    public DockPanel Surroundings { get; }
}
