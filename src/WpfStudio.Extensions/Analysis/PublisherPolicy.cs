namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Which publishers' extensions WpfStudio refuses. The terms of Visual Studio's Marketplace allow those of Microsoft and
/// GitHub in Microsoft's own products only, whatever way they were obtained.
/// </summary>
public static class PublisherPolicy
{
    private static readonly string[] Refused = ["Microsoft", "GitHub"];

    /// <summary>
    /// Whether the publisher's extensions are refused.
    /// </summary>
    public static bool IsRefused(string publisher)
    {
        var name = publisher.Trim();

        return Refused.Any(refused =>
            name.Equals(refused, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(refused + " ", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(refused + ",", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Why an extension of this publisher is refused, in words for the user.
    /// </summary>
    public static string ReasonFor(string publisher) =>
        $"{publisher.Trim()} allows its extensions in its own products only, so WpfStudio doesn't install them.";
}
