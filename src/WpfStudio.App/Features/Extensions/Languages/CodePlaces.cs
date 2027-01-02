using WpfStudio.App.Controls;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Languages;

namespace WpfStudio.App.Features.Extensions.Languages;

/// <summary>
/// Says in an extension's terms where something is in an editor.
/// </summary>
internal static class CodePlaces
{
    /// <summary>
    /// A place in the text of an editor, with what is selected.
    /// </summary>
    /// <param name="editor">The editor.</param>
    /// <param name="offset">The place.</param>
    public static CodePlace PlaceAt(this EditorSurface editor, int offset) => new(editor.ViewModel?.State.Path ?? "", offset)
    {
        SelectionStart = editor.SelectionStart,
        SelectionLength = editor.SelectionLength
    };

    /// <summary>
    /// Where the caret of a file is, with what is selected.
    /// </summary>
    /// <param name="file">The file.</param>
    public static CodePlace CaretPlace(this EditorViewModel file) => new(file.State.Path, file.State.CaretOffset)
    {
        SelectionStart = file.SelectionLength > 0 ? file.SelectionStart : file.State.CaretOffset,
        SelectionLength = file.SelectionLength
    };

    /// <summary>
    /// Lets an extension do a command in its own way.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="command">The command.</param>
    /// <returns>Whether one has done it.</returns>
    public static bool RunsInExtension(this EditorViewModel file, CodeCommand command) => file.CodeHelp?.TryRun(file.State.Path, command) == true;
}
