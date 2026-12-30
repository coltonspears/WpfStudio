namespace WpfStudio.App.Features.Api;

/// <summary>
/// How a test or capture went the last time its request was sent, which colours its row.
/// </summary>
public static class CheckState
{
    /// <summary>
    /// The request has not been sent since the row was last edited.
    /// </summary>
    public const string None = "";

    /// <summary>
    /// The test held, or the capture found a value.
    /// </summary>
    public const string Passed = "Passed";

    /// <summary>
    /// The test did not hold, or the capture found nothing.
    /// </summary>
    public const string Failed = "Failed";
}
