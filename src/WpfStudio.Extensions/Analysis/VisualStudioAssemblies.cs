namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Tells Visual Studio's assemblies from others by name.
/// </summary>
public static class VisualStudioAssemblies
{
    private static readonly string[] Prefixes =
        ["Microsoft.VisualStudio.", "Microsoft.Internal.VisualStudio.", "EnvDTE", "VSLangProj", "VsWebSite.", "VSSDK.", "Microsoft.ServiceHub."];

    // Libraries under Visual Studio's name that are open source and not part of it. WpfStudio has the originals.
    private static readonly string[] Libraries =
        ["Microsoft.VisualStudio.Threading", "Microsoft.VisualStudio.Threading.Only", "Microsoft.VisualStudio.Validation", "Microsoft.VisualStudio.SolutionPersistence", "Microsoft.VisualStudio.Composition"];

    /// <summary>
    /// Whether an assembly belongs to Visual Studio, so that only stand-ins for it can be used here.
    /// </summary>
    public static bool IsPartOfVisualStudio(string name) =>
        name.Equals("stdole", StringComparison.OrdinalIgnoreCase)
        || (Prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            && !Libraries.Contains(name, StringComparer.OrdinalIgnoreCase));
}
