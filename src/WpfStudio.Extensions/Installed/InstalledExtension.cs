namespace WpfStudio.Extensions.Installed;

/// <summary>
/// An extension on this computer.
/// </summary>
/// <param name="Id">The extension's identifier.</param>
/// <param name="Version">The version installed.</param>
/// <param name="Name">Its name.</param>
/// <param name="Publisher">Its publisher.</param>
/// <param name="Description">What it does.</param>
/// <param name="Folder">The name of its folder below the extensions folder.</param>
public sealed record InstalledExtension(string Id, string Version, string Name, string Publisher, string Description, string Folder)
{
    /// <summary>
    /// Whether it runs.
    /// </summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>
    /// Whether it goes away when WpfStudio starts next.
    /// </summary>
    public bool IsLeaving { get; init; }

    /// <summary>
    /// Why WpfStudio turned it off by itself. Empty when it didn't.
    /// </summary>
    public string Trouble { get; init; } = "";

    /// <summary>
    /// The gallery it came from. Empty for one installed from a file.
    /// </summary>
    public string Gallery { get; init; } = "";

    /// <summary>
    /// The result of its compatibility report.
    /// </summary>
    public string Compatibility { get; init; } = "";

    /// <summary>
    /// The form of WpfStudio that it was judged against. Another one may support more.
    /// </summary>
    public string CheckedAgainst { get; init; } = "";
}
