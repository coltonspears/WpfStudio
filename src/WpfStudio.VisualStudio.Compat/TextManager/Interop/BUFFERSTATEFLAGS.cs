namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// The state of a text.
/// </summary>
[Flags]
public enum BUFFERSTATEFLAGS
{
    BSF_USER_READONLY = 1,
    BSF_FILESYS_READONLY = 2,
    BSF_MODIFIED = 4,
    BSF_SUPPRESS_UI = 8,
}
