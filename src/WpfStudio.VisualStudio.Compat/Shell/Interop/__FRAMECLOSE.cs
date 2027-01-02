namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Whether to save when a frame closes.
/// </summary>
public enum __FRAMECLOSE
{
    FRAMECLOSE_NoSave = 65792,
    FRAMECLOSE_SaveIfDirty = 66048,
    FRAMECLOSE_PromptSave = 66560
}
