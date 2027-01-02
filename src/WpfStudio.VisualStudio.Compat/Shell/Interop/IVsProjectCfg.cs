namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A configuration of a project.
/// </summary>
public interface IVsProjectCfg : IVsCfg
{
    new int get_DisplayName(out string pbstrDisplayName);

    new int get_IsDebugOnly(out int pfIsDebugOnly);

    new int get_IsReleaseOnly(out int pfIsReleaseOnly);
}
