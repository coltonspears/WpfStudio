namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Which windows a list holds.
/// </summary>
[Flags]
public enum __WindowFrameTypeFlags : uint
{
    WINDOWFRAMETYPE_Document = 0x00000001,
    WINDOWFRAMETYPE_Tool = 0x00000002,
    WINDOWFRAMETYPE_All = 0x00FFFFFF,
    WINDOWFRAMETYPE_Uninitialized = 0x80000000,
    WINDOWFRAMETYPE_AllStates = 0xFF000000
}
