using System.ComponentModel.Design;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The commands of a package.
/// </summary>
public class OleMenuCommandService : MenuCommandService, OLE.Interop.IOleCommandTarget
{
    private readonly List<MenuCommand> _commands = [];

    public OleMenuCommandService(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public OleMenuCommandService(IServiceProvider serviceProvider, OLE.Interop.IOleCommandTarget parentCommandTarget)
        : base(serviceProvider)
    {
        ParentTarget = parentCommandTarget;
    }

    public OLE.Interop.IOleCommandTarget ParentTarget { get; set; }

    internal IReadOnlyList<MenuCommand> All => _commands;

    public override void AddCommand(MenuCommand command)
    {
        base.AddCommand(command);
        _commands.Add(command);
    }

    public override void RemoveCommand(MenuCommand command)
    {
        base.RemoveCommand(command);
        _commands.Remove(command);
    }

    public override bool GlobalInvoke(CommandID commandID)
    {
        return GlobalInvoke(commandID, null);
    }

    public override bool GlobalInvoke(CommandID commandID, object arg)
    {
        if (FindCommand(commandID) is { } command)
        {
            command.Invoke(arg);
            return true;
        }

        return false;
    }

    int OLE.Interop.IOleCommandTarget.QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLE.Interop.OLECMD[] prgCmds, IntPtr pCmdText)
    {
        if (prgCmds is not { Length: > 0 } || FindCommand(new CommandID(pguidCmdGroup, (int)prgCmds[0].cmdID)) is not { } command)
        {
            return (int)OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
        }

        (command as OleMenuCommand)?.Query();
        prgCmds[0].cmdf = (uint)command.OleStatus;
        return VSConstants.S_OK;
    }

    int OLE.Interop.IOleCommandTarget.Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
    {
        return GlobalInvoke(new CommandID(pguidCmdGroup, (int)nCmdID)) ? VSConstants.S_OK : (int)OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
    }
}
