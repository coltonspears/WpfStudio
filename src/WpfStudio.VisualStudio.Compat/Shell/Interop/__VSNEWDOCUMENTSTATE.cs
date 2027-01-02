namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// How a document opens.
/// </summary>
[Flags]
public enum __VSNEWDOCUMENTSTATE
{
    NDS_NoActivate = -2147483648,
    NDS_Unspecified = 0,
    NDS_Provisional = 1,
    NDS_Permanent = 2,
    NDS_StateMask = 255,
    NDS_OnlyFastViews = 1073741824
}
