namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Which projects to step through.
/// </summary>
[Flags]
public enum __VSENUMPROJFLAGS
{
    EPF_LOADEDINSOLUTION = 1,
    EPF_UNLOADEDINSOLUTION = 2,
    EPF_ALLINSOLUTION = 3,
    EPF_MATCHTYPE = 4,
    EPF_VIRTUALVISIBLEPROJECT = 8,
    EPF_VIRTUALNONVISIBLEPROJECT = 16,
    EPF_ALLVIRTUAL = 24,
    EPF_ALLPROJECTS = 27
}
