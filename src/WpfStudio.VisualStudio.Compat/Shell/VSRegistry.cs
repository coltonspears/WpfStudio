using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.Win32;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The registry keys of the IDE. They are WpfStudio's own, never those of an installed Visual Studio.
/// </summary>
public static class VSRegistry
{
    public static RegistryKey RegistryRoot(__VsLocalRegistryType registryType)
    {
        return RegistryRoot(registryType, writable: false);
    }

    public static RegistryKey RegistryRoot(__VsLocalRegistryType registryType, bool writable)
    {
        return PackageFolders.OpenSharedRegistry(registryType == __VsLocalRegistryType.RegType_Configuration ? "Configuration" : "User", writable);
    }

    public static RegistryKey RegistryRoot(IServiceProvider provider, __VsLocalRegistryType registryType, bool writable)
    {
        return RegistryRoot(registryType, writable);
    }
}
