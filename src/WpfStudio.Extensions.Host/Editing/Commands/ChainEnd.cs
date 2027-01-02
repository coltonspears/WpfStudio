using System.ComponentModel.Design;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Text.Editor.Commanding;
using Microsoft.VisualStudio.Text.Editor.Commanding.Commands;
using WpfStudio.Extensions.Host.Services;
using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;

namespace WpfStudio.Extensions.Host.Editing.Commands;

/// <summary>
/// The last one to see a command: the newer command handlers of extensions, and then the editor itself.
/// </summary>
/// <param name="handlers">The newer command handlers.</param>
/// <param name="defaults">The editor itself.</param>
/// <param name="router">Runs commands that aren't about the editor.</param>
internal sealed class ChainEnd(IEditorCommandHandlerService handlers, IEditorDefaults defaults, CommandRouter router) : IOleCommandTarget
{
    /// <summary>
    /// How many commands have come this far.
    /// </summary>
    public int Arrivals { get; private set; }

    /// <summary>
    /// Whether the last command was one that only extensions were asked to run, and none of them did.
    /// </summary>
    public bool IsDeclined { get; private set; }

    /// <summary>
    /// Whether WpfStudio waits to hear if an extension runs a command, and does it itself if not.
    /// </summary>
    public bool IsAsking
    {
        get;
        set
        {
            field = value;
            IsDeclined = false;
        }
    }

    /// <summary>
    /// Whether WpfStudio is doing a command that the extensions have already seen, so that they aren't asked about it again.
    /// </summary>
    public bool IsPassingOn { get; private set; }

    /// <inheritdoc/>
    public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, nint pvaIn, nint pvaOut)
    {
        Arrivals++;
        var id = new CommandID(pguidCmdGroup, (int)nCmdID);
        if (id.Equals(EditorCommands.Type))
        {
            if (TypedCharacter.Read(pvaIn) is { } character)
            {
                handlers.Execute((view, buffer) => new TypeCharCommandArgs(view, buffer, character), () => defaults.Type(character));
            }

            return VSConstants.S_OK;
        }

        if (EditorCommands.Find(id) is { } command)
        {
            command.Handle(handlers, () => Default(command));

            return VSConstants.S_OK;
        }

        return router.Run(id, argument: null) ? VSConstants.S_OK : (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
    }

    /// <inheritdoc/>
    public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, nint pCmdText)
    {
        for (var index = 0; index < prgCmds.Length; index++)
        {
            var id = new CommandID(pguidCmdGroup, (int)prgCmds[index].cmdID);
            if (!id.Equals(EditorCommands.Type) && EditorCommands.Find(id) is null)
            {
                return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;
            }

            prgCmds[index].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
        }

        return VSConstants.S_OK;
    }

    private void Default(EditorCommand command)
    {
        if (command.Routed is { } routed)
        {
            defaults.Run(routed);
        }
        else if (command.Id.Equals(EditorCommands.Cancel))
        {
            defaults.Cancel();
        }
        else if (IsAsking)
        {
            IsDeclined = true;
        }
        else if (!defaults.TryRun(command.Id))
        {
            PassOn(command);
        }
    }

    private void PassOn(EditorCommand command)
    {
        IsPassingOn = true;
        try
        {
            router.RunByName(CommandNames.Of(command.Id), argument: null);
        }
        finally
        {
            IsPassingOn = false;
        }
    }
}
