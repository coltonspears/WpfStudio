using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensibility.Languages.Regions;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Tells extensions which file an editor shows, and the editor what they have found in it.
/// </summary>
/// <param name="editor">The editor.</param>
internal sealed class EditorGuests(EditorSurface editor) : ICodeHelpListener
{
    private IDisposable? _shown;
    private EditorViewModel? _file;

    /// <summary>
    /// The editor shows a file now. An editor that only leaves the screen, because another tab comes to the front, keeps its file.
    /// </summary>
    /// <param name="file">The file, or null for none.</param>
    public void Show(EditorViewModel? file)
    {
        if (ReferenceEquals(file, _file))
        {
            return;
        }

        _shown?.Dispose();
        _file = file;
        file?.CodeHelp?.Follow(this);
        _shown = file?.ShownEditors?.Show(editor, file);
    }

    /// <inheritdoc/>
    public void Receive(RegionsChangedMessage message)
    {
        // An editor behind another tab has given its regions away, and finds them again when it comes back.
        if (_file is not null && ReferenceEquals(_file, editor.AttachedModel) && message.Path.Equals(_file.State.Path, StringComparison.OrdinalIgnoreCase))
        {
            editor.Folding.OnRegionsOffered();
        }
    }

    /// <inheritdoc/>
    public void Receive(FileTypesChangedMessage message)
    {
        if (_file is not null && ReferenceEquals(_file, editor.AttachedModel))
        {
            _file.OnFileTypeChanged();
            editor.SyntaxHighlighting = SyntaxHighlightingSelector.For(_file.State.Path);
        }
    }

    /// <inheritdoc/>
    public void Receive(LensesChangedMessage message)
    {
        if (_file is not null && ReferenceEquals(_file, editor.AttachedModel) && message.Path.Equals(_file.State.Path, StringComparison.OrdinalIgnoreCase))
        {
            editor.OnLensesOffered();
        }
    }
}
