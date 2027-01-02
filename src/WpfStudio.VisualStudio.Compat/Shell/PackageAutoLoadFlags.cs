namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// How a package starts by itself.
/// </summary>
[Flags]
public enum PackageAutoLoadFlags
{
    None = 0,
    SkipWhenUIContextRulesActive = 1,
    BackgroundLoad = 2
}
