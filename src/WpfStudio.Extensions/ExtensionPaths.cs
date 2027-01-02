namespace WpfStudio.Extensions;

/// <summary>
/// The places that the support for extensions uses.
/// </summary>
public sealed class ExtensionPaths
{
    /// <summary>
    /// The folder with the installed extensions and the list of galleries.
    /// </summary>
    public string Installed { get; set; } = "";

    /// <summary>
    /// The folder for packages that were fetched and not yet installed.
    /// </summary>
    public string Downloads { get; set; } = "";

    /// <summary>
    /// The files of the stand-ins for Visual Studio's assemblies.
    /// </summary>
    public IReadOnlyList<string> StandIns { get; set; } = [];
}
