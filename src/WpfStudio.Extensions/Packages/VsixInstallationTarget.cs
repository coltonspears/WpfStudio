namespace WpfStudio.Extensions.Packages;

/// <summary>
/// A product an extension says it is made for.
/// </summary>
/// <param name="Id">The product, such as <c>Microsoft.VisualStudio.Community</c>.</param>
/// <param name="Range">Its versions.</param>
/// <param name="Architecture">The processor, such as <c>amd64</c>, or null when the extension doesn't say.</param>
public sealed record VsixInstallationTarget(string Id, VersionRange Range, string? Architecture)
{
    /// <summary>
    /// Whether the product is Visual Studio and not, for example, SQL Server Management Studio.
    /// </summary>
    public bool IsVisualStudio =>
        Id.StartsWith("Microsoft.VisualStudio.", StringComparison.OrdinalIgnoreCase)
        && !Id.Contains("Ssms", StringComparison.OrdinalIgnoreCase);
}
