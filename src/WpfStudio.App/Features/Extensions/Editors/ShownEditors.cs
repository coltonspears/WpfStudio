using System.Windows.Controls;
using ICSharpCode.AvalonEdit;
using WpfStudio.App.Features.Extensions.Session;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Editing;

namespace WpfStudio.App.Features.Extensions.Editors;

/// <summary>
/// Keeps a list of the editors on the screen, and lets extensions into them once those run. Editors open long before that, and without
/// extensions nothing else ever happens here.
/// </summary>
/// <param name="extensions">The extensions. They need the window, which needs this.</param>
/// <param name="documents">The documents of the window.</param>
public sealed class ShownEditors(Lazy<IEditorExtensions> extensions, Lazy<IIdeDocuments> documents) : IShownEditors, ISessionPart
{
    private readonly List<ShownEditor> _editors = [];
    private IEditorExtensions? _guests;

    /// <inheritdoc/>
    public IDisposable Show(TextEditor editor, EditorViewModel file)
    {
        var shown = new ShownEditor(editor, file, ended => _editors.Remove(ended));
        _editors.Add(shown);
        LetIn(shown);

        return shown;
    }

    /// <inheritdoc/>
    public void Begin()
    {
        // They wait for the first extension with something for editors, so they have to be there even while no file is open.
        _guests = extensions.Value;
        foreach (var editor in _editors.ToList())
        {
            LetIn(editor);
        }
    }

    private void LetIn(ShownEditor shown)
    {
        if (_guests is not null && documents.Value.Find(shown.File.State.Path) is { } document)
        {
            shown.Guests = _guests.Attach(new EditorSite(shown.Editor, document, shown.Editor.Parent as DockPanel));
        }
    }
}
