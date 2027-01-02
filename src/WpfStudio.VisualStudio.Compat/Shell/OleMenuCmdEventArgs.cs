namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// How a command was run.
/// </summary>
public class OleMenuCmdEventArgs : EventArgs
{
    public OleMenuCmdEventArgs(object inParam, IntPtr outParam)
        : this(inParam, outParam, OLE.Interop.OLECMDEXECOPT.OLECMDEXECOPT_DODEFAULT)
    {
    }

    public OleMenuCmdEventArgs(object inParam, IntPtr outParam, OLE.Interop.OLECMDEXECOPT options)
    {
        InValue = inParam;
        OutValue = outParam;
        Options = options;
    }

    public object InValue { get; }

    public IntPtr OutValue { get; }

    public OLE.Interop.OLECMDEXECOPT Options { get; }
}
