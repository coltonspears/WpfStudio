using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensions.Host.Editing.GuestEditors;
using WpfStudio.Extensions.Host.Editing.Sessions;

namespace WpfStudio.Extensions.Host.Editing.Adapters;

/// <summary>
/// Opens an editor for an extension that works with the older form of them.
/// </summary>
/// <param name="editors">Opens editors.</param>
/// <param name="roles">What it is used for.</param>
internal sealed class ViewStarter(EditorOpener editors, ITextViewRoleSet roles) : IViewStarter
{
    /// <inheritdoc/>
    public bool Start(TextViewAdapter view, IVsTextLines lines, TextViewInitFlags flags, INITVIEW look)
    {
        if (editors.Texts.BufferOf(lines) is not { } buffer)
        {
            return false;
        }

        editors.Open(new EditorOrder(buffer, roles)
        {
            Older = new OlderForm(view, lines),
            SetUp = options => options.SetUp(flags, look)
        });

        return true;
    }
}
