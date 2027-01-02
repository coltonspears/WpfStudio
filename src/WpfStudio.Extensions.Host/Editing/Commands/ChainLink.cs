using Microsoft.VisualStudio.OLE.Interop;

namespace WpfStudio.Extensions.Host.Editing.Commands;

/// <summary>
/// What an extension that watches commands passes them on to. Who comes next can change while the editor is open.
/// </summary>
/// <param name="chain">Everyone who watches.</param>
/// <param name="filter">The extension.</param>
internal sealed class ChainLink(CommandChain chain, IOleCommandTarget filter) : IOleCommandTarget
{
    /// <summary>
    /// The extension.
    /// </summary>
    public IOleCommandTarget Filter => filter;

    /// <inheritdoc/>
    public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, nint pvaIn, nint pvaOut) =>
        chain.After(this).Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut);

    /// <inheritdoc/>
    public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, nint pCmdText) =>
        chain.After(this).QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText);
}
