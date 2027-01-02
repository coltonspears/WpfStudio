namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// How sure a project is that a file belongs to it.
/// </summary>
public enum VSDOCUMENTPRIORITY
{
    DP_Unsupported = 0,
    DP_CanAddAsExternal = 10,
    DP_External = 20,
    DP_CanAddAsNonMember = 30,
    DP_NonMember = 40,
    DP_Standard = 50,
    DP_Intrinsic = 60
}
