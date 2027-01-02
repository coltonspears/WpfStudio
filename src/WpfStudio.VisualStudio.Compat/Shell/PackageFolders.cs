using System.IO;
using Microsoft.Win32;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The places where packages keep their data.
/// </summary>
internal static class PackageFolders
{
    private const string RegistryRoot = @"Software\WpfStudio\Extensions";

    public static string Roaming { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WpfStudio", "extension-data");

    public static string Local { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfStudio", "extension-data");

    public static RegistryKey OpenRegistry(Type package, string part)
    {
        return Registry.CurrentUser.CreateSubKey($@"{RegistryRoot}\{package.GUID:B}\{part}");
    }

    public static RegistryKey OpenSharedRegistry(string part, bool isWritable)
    {
        return Registry.CurrentUser.CreateSubKey($@"{RegistryRoot}\{part}", isWritable);
    }
}
