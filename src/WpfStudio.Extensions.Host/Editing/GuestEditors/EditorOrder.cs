using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Sessions;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// An editor that an extension wants to have.
/// </summary>
/// <param name="Buffer">What it shows.</param>
/// <param name="Roles">What it is used for.</param>
internal sealed record EditorOrder(ITextBuffer Buffer, ITextViewRoleSet Roles)
{
    /// <summary>
    /// The older form of the editor, if the extension works with that.
    /// </summary>
    public OlderForm? Older { get; init; }

    /// <summary>
    /// The options that count wherever the editor has none of its own.
    /// </summary>
    public IEditorOptions? ParentOptions { get; init; }

    /// <summary>
    /// What is set up before any extension sees the editor.
    /// </summary>
    public Action<IEditorOptions> SetUp { get; init; } = _ => { };
}
