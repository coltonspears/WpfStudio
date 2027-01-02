namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// How to add a file to a project.
/// </summary>
public enum VSADDITEMOPERATION
{
    VSADDITEMOP_OPENFILE = 1,
    VSADDITEMOP_CLONEFILE = 2,
    VSADDITEMOP_RUNWIZARD = 3,
    VSADDITEMOP_LINKTOFILE = 4
}
