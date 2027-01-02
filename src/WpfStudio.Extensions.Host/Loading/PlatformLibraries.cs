using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// The libraries of .NET and WpfStudio, and those among them of which there may be only one copy in the process: .NET's own, and those
/// whose types an extension and the stand-ins hand to each other.
/// </summary>
public static class PlatformLibraries
{
    private static readonly string[] Exchanged =
        ["Microsoft.VisualStudio.Threading", "Microsoft.VisualStudio.Validation", "System.ComponentModel.Composition", "StreamJsonRpc", "Newtonsoft.Json",
            "Microsoft.Extensions.DependencyInjection.Abstractions", "System.IO.Pipelines"];

    // Extensions for the .NET Framework often bring System.Memory and others that are part of .NET today.
    private static readonly HashSet<string> Names = [.. RuntimeLibraries.List(), .. Exchanged];

    private static readonly HashSet<string> Present =
    [
        .. (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(file => Path.GetFileNameWithoutExtension(file))
    ];

    /// <summary>
    /// Whether WpfStudio's copy of a library has to be used, even when an extension brings its own.
    /// </summary>
    /// <param name="name">The library's name.</param>
    /// <returns>True when there may be only one copy.</returns>
    public static bool IsShared(string name) => Names.Contains(name);

    /// <summary>
    /// Finds a library that .NET or WpfStudio has, whatever its version. An extension can be built for a newer one than is here, such as
    /// 10.0.0.1 in place of 10.0.0.0, and .NET alone would then say that there is none.
    /// </summary>
    /// <param name="name">The library's name.</param>
    /// <returns>The library, or null when neither has it.</returns>
    public static Assembly? Find(string name) => Present.Contains(name) ? AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(name)) : null;
}
