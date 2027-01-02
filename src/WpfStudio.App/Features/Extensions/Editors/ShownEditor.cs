using ICSharpCode.AvalonEdit;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.Extensions.Editors;

/// <summary>
/// An editor on the screen.
/// </summary>
/// <param name="editor">The editor.</param>
/// <param name="file">The file that it shows.</param>
/// <param name="end">Takes it off the list.</param>
internal sealed class ShownEditor(TextEditor editor, EditorViewModel file, Action<ShownEditor> end) : IDisposable
{
    /// <summary>
    /// The editor.
    /// </summary>
    public TextEditor Editor { get; } = editor;

    /// <summary>
    /// The file that it shows.
    /// </summary>
    public EditorViewModel File { get; } = file;

    /// <summary>
    /// What ends the work of extensions in it. Null while there are none.
    /// </summary>
    public IDisposable? Guests { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        end(this);
        Guests?.Dispose();
        Guests = null;
    }
}
