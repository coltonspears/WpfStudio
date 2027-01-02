namespace Microsoft.VisualStudio.TextManager.Interop;

/// <summary>
/// Whether a title says that a file can't be changed.
/// </summary>
public enum READONLYSTATUS
{
    ROSTATUS_NotReadOnly = 0,
    ROSTATUS_ReadOnly = 1,
    ROSTATUS_Unknown = 2,
}
