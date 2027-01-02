using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Buffers;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Sessions;

/// <summary>
/// What an editor shows, and for whom.
/// </summary>
/// <param name="Text">The text.</param>
internal sealed record ViewSubject(OpenText Text)
{
    /// <summary>
    /// The older form of the editor. Null when an extension has made it in the newer one, which Visual Studio's older parts know nothing of.
    /// </summary>
    public OlderForm? Older { get; init; }

    /// <summary>
    /// What the editor is used for.
    /// </summary>
    public ITextViewRoleSet Roles { get; init; } = RoleSet.Document;

    /// <summary>
    /// Sets the editor up before any extension sees it. What it returns ends with the editor.
    /// </summary>
    public Func<EditorView, IDisposable>? Prepare { get; init; }
}
