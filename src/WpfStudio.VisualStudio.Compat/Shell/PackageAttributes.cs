namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Reads what a package says about itself.
/// </summary>
internal static class PackageAttributes
{
    public static IEnumerable<ProvideToolWindowAttribute> ToolWindows(Type package)
    {
        return (ProvideToolWindowAttribute[])package.GetCustomAttributes(typeof(ProvideToolWindowAttribute), true);
    }
}
