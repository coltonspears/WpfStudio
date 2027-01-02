namespace WpfStudio.Extensions.Installed;

/// <summary>
/// What came of installing a package.
/// </summary>
/// <param name="Extension">The extension as it is installed now, or null when it isn't.</param>
/// <param name="Problem">Why it isn't installed, in words for the user. Empty when it is.</param>
/// <param name="IsRestartNeeded">Whether it takes effect only when WpfStudio starts next, because an older version is in use.</param>
public sealed record InstallResult(InstalledExtension? Extension, string Problem, bool IsRestartNeeded)
{
    /// <summary>
    /// The result of a package that can't be installed.
    /// </summary>
    public static InstallResult Failed(string problem) => new(null, problem, false);
}
