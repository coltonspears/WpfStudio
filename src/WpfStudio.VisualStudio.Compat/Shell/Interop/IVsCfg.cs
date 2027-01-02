namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A configuration, such as Debug.
/// </summary>
public interface IVsCfg
{
    int get_DisplayName(out string pbstrDisplayName);

    int get_IsDebugOnly(out int pfIsDebugOnly);

    int get_IsReleaseOnly(out int pfIsReleaseOnly);
}
