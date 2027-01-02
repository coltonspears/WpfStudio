using ICSharpCode.AvalonEdit;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.Extensions.Editors;

/// <summary>
/// The editors on the screen.
/// </summary>
public interface IShownEditors
{
    /// <summary>
    /// An editor shows a file now.
    /// </summary>
    /// <param name="editor">The editor.</param>
    /// <param name="file">The file.</param>
    /// <returns>Ends it, because the editor shows another file or none.</returns>
    IDisposable Show(TextEditor editor, EditorViewModel file);
}
