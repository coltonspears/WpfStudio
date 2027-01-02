using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;

namespace WpfStudio.Extensions.Tests.Menus;

/// <summary>
/// A window of an extension that answers for the entries of the menu it opens, as its authors write one.
/// </summary>
internal sealed class MenuOwner : IOleCommandTarget
{
    private const int NotSupported = -2147221248;

    /// <summary>
    /// The commands it knows, and the state of each.
    /// </summary>
    public Dictionary<int, OLECMDF> Commands { get; } = [];

    /// <summary>
    /// What an entry is called, if it has a name of its own.
    /// </summary>
    public string Text { get; init; } = "";

    /// <summary>
    /// The commands that were run.
    /// </summary>
    public List<int> Ran { get; } = [];

    /// <inheritdoc/>
    public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, nint pCmdText)
    {
        if (!Commands.TryGetValue((int)prgCmds[0].cmdID, out var state))
        {
            return NotSupported;
        }

        prgCmds[0].cmdf = (uint)state;
        if (pCmdText != 0)
        {
            // In memory the text follows the three numbers.
            Marshal.WriteInt32(pCmdText, sizeof(int), Text.Length);
            Marshal.Copy(Text.ToCharArray(), 0, pCmdText + (3 * sizeof(int)), Text.Length);
        }

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, nint pvaIn, nint pvaOut)
    {
        Ran.Add((int)nCmdID);

        return VSConstants.S_OK;
    }
}
