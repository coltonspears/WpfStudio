namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// How to save.
/// </summary>
[Flags]
public enum VSSAVEFLAGS
{
    VSSAVE_Save = 0,
    VSSAVE_SaveAs = 1,
    VSSAVE_SilentSave = 2,
    VSSAVE_SaveCopyAs = 3
}
