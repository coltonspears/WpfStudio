namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// How to show two files side by side.
/// </summary>
public enum __VSDIFFSERVICEOPTIONS
{
    VSDIFFOPT_DoNotShow = 1,
    VSDIFFOPT_DetectBinaryFiles = 2,
    VSDIFFOPT_PromptForEncodingForLeft = 4,
    VSDIFFOPT_PromptForEncodingForRight = 8,
    VSDIFFOPT_LeftFileIsTemporary = 16,
    VSDIFFOPT_RightFileIsTemporary = 32
}
