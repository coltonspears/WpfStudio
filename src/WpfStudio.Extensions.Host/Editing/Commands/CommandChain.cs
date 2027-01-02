using System.ComponentModel.Design;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Editing.Commands;

/// <summary>
/// Leads a command past the extensions that watch an editor, the one that came last being the first to see it.
/// </summary>
/// <param name="end">What comes after all of them.</param>
/// <param name="priority">The extensions that want to see commands before anyone else.</param>
/// <param name="guard">Keeps failures of extensions with them.</param>
internal sealed class CommandChain(ChainEnd end, PriorityCommands priority, IGuardedOperations guard) : IOleCommandTarget
{
    private readonly List<ChainLink> _links = [];

    /// <summary>
    /// Whether anyone watches.
    /// </summary>
    public bool IsWatched => _links.Count > 0 || priority.Targets.Count > 0;

    private IOleCommandTarget First => _links.Count > 0 ? _links[0].Filter : end;

    /// <summary>
    /// Lets an extension watch.
    /// </summary>
    /// <param name="filter">The extension.</param>
    /// <returns>What it passes commands on to.</returns>
    public IOleCommandTarget Add(IOleCommandTarget filter)
    {
        var link = new ChainLink(this, filter);
        _links.Insert(0, link);

        return link;
    }

    /// <summary>
    /// An extension no longer watches.
    /// </summary>
    /// <param name="filter">The extension.</param>
    /// <returns>False when it did not watch.</returns>
    public bool Remove(IOleCommandTarget filter) => _links.RemoveAll(link => ReferenceEquals(link.Filter, filter)) > 0;

    /// <summary>
    /// Who comes after an extension.
    /// </summary>
    /// <param name="link">The extension.</param>
    public IOleCommandTarget After(ChainLink link)
    {
        var index = _links.IndexOf(link);

        return index >= 0 && index + 1 < _links.Count ? _links[index + 1].Filter : end;
    }

    /// <summary>
    /// Runs a command that came from the user.
    /// </summary>
    /// <param name="id">The command.</param>
    /// <param name="argument">What comes with it.</param>
    public void Run(CommandID id, nint argument)
    {
        if (priority.Targets.Any(target => Try(target, id, argument) == VSConstants.S_OK))
        {
            return;
        }

        var before = end.Arrivals;
        var result = Try(First, id, argument);

        // An extension that only says that it doesn't know a command, or fails, must not keep the user from typing.
        if (result < 0 && end.Arrivals == before)
        {
            var group = id.Guid;
            end.Exec(ref group, (uint)id.ID, 0, argument, 0);
        }
    }

    /// <summary>
    /// Asks the extensions to run a command that WpfStudio has one of its own for.
    /// </summary>
    /// <param name="id">The command.</param>
    /// <returns>False when none of them does.</returns>
    public bool TryRun(CommandID id)
    {
        if (end.IsPassingOn)
        {
            return false;
        }

        end.IsAsking = true;
        try
        {
            Run(id, 0);

            return !end.IsDeclined;
        }
        finally
        {
            end.IsAsking = false;
        }
    }

    /// <inheritdoc/>
    public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, nint pvaIn, nint pvaOut) => First.Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut);

    /// <inheritdoc/>
    public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, nint pCmdText) => First.QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText);

    private int Try(IOleCommandTarget target, CommandID id, nint argument)
    {
        var group = id.Guid;

        return guard.CallExtensionPoint(target, () => target.Exec(ref group, (uint)id.ID, 0, argument, 0), VSConstants.E_FAIL);
    }
}
