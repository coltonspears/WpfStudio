namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// What is known about how well an extension works before it is run.
/// </summary>
/// <param name="Verdict">The result in one word.</param>
/// <param name="Summary">The result in one or two sentences for the user.</param>
/// <param name="Findings">What doesn't fully work, the worst first.</param>
/// <param name="UsedCount">How many parts of Visual Studio it uses.</param>
public sealed record CompatibilityReport(
    CompatibilityVerdict Verdict,
    string Summary,
    IReadOnlyList<ApiFinding> Findings,
    int UsedCount)
{
    /// <summary>
    /// Whether the extension may be installed.
    /// </summary>
    public bool CanInstall => Verdict != CompatibilityVerdict.Refused;
}
