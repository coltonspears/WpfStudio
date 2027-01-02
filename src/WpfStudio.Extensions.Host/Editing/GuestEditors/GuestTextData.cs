using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Documents;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// A text that an extension has made, in the older form that counts in lines.
/// </summary>
/// <param name="text">The text.</param>
/// <param name="documents">The documents of the window.</param>
internal sealed class GuestTextData(GuestText text, IIdeDocuments documents) : TextDocumentData(text, documents)
{
    /// <summary>
    /// The text in its newer form.
    /// </summary>
    public ITextBuffer Buffer => text.Buffer;

    /// <inheritdoc/>
    public override int InitializeContent(string pszText, int iLength)
    {
        text.Edit([new DocumentEdit(0, text.Text.Length, pszText[..Math.Clamp(iLength, 0, pszText.Length)])]);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public override int SetStateFlags(uint dwReadOnlyFlags)
    {
        text.IsReadOnly = ((BUFFERSTATEFLAGS)dwReadOnlyFlags).HasFlag(BUFFERSTATEFLAGS.BSF_USER_READONLY);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public override int SaveDocData(VSSAVEFLAGS dwSave, out string pbstrMkDocumentNew, out int pfSaveCanceled)
    {
        pbstrMkDocumentNew = "";
        pfSaveCanceled = 1;

        return VSConstants.E_NOTIMPL;
    }
}
