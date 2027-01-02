namespace Microsoft.VisualStudio.OLE.Interop;

/// <summary>
/// How to run a command.
/// </summary>
public enum OLECMDEXECOPT
{
    OLECMDEXECOPT_DODEFAULT = 0,
    OLECMDEXECOPT_PROMPTUSER = 1,
    OLECMDEXECOPT_DONTPROMPTUSER = 2,
    OLECMDEXECOPT_SHOWHELP = 3
}
