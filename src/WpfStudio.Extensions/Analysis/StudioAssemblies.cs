namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Tells which libraries extensions use together with WpfStudio. The copy of such a library in a package is never loaded.
/// </summary>
public static class StudioAssemblies
{
    private static readonly string[] s_ofAll = ["WpfStudio.Bridge", "WpfStudio.Extensibility"];

    // Extensions made for WpfStudio hand types of these to it. The others don't, and may need another version.
    private static readonly string[] s_ofOwnExtensions = ["CommunityToolkit.Mvvm", "Microsoft.Extensions.Options"];

    /// <summary>
    /// Whether WpfStudio's own copy of a library is used.
    /// </summary>
    /// <param name="name">The library's name.</param>
    /// <param name="isForStudio">Whether the extension that asks is made for WpfStudio.</param>
    public static bool IsShared(string name, bool isForStudio) =>
        s_ofAll.Contains(name, StringComparer.OrdinalIgnoreCase)
        || (isForStudio && s_ofOwnExtensions.Contains(name, StringComparer.OrdinalIgnoreCase));
}
