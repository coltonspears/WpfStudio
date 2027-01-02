namespace WpfStudio.Extensions.Installed;

/// <summary>
/// How a package is installed.
/// </summary>
public sealed record InstallOptions
{
    /// <summary>
    /// The gallery the package came from. Empty for a file.
    /// </summary>
    public string Gallery { get; init; } = "";

    /// <summary>
    /// The result of its compatibility report.
    /// </summary>
    public string Compatibility { get; init; } = "";

    /// <summary>
    /// The form of WpfStudio that the report is about.
    /// </summary>
    public string CheckedAgainst { get; init; } = "";
}
