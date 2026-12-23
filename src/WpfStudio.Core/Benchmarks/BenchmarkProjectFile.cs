using System.Xml;
using System.Xml.Linq;
using WpfStudio.Core.IO;

namespace WpfStudio.Core.Benchmarks;

/// <summary>
/// What a project file says about benchmarking it: whether it names the BenchmarkDotNet package, and whether its Release build turns
/// optimisation off, which BenchmarkDotNet refuses to measure. Read from the file as written, without evaluating MSBuild.
/// </summary>
public static class BenchmarkProjectFile
{
    public const string Package = "BenchmarkDotNet";

    /// <summary>The project file references the BenchmarkDotNet package (or one of its parts, such as BenchmarkDotNet.Annotations).</summary>
    public static bool ReferencesPackage(XDocument project) => project.Descendants().Any(element => element.Name.LocalName == "PackageReference"
        && ((string?)element.Attribute("Include") ?? (string?)element.Attribute("Update"))?.Trim() is { } name
        && (name.Equals(Package, StringComparison.OrdinalIgnoreCase) || name.StartsWith(Package + ".", StringComparison.OrdinalIgnoreCase)));

    /// <summary>The restore assets list a BenchmarkDotNet library, reached directly or through another package or project.</summary>
    public static bool AssetsReferencePackage(string assetsJson) =>
        assetsJson.Contains("\"" + Package + "/", StringComparison.OrdinalIgnoreCase) || assetsJson.Contains("\"" + Package + ".Annotations/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Why a Release build of the project would not be optimised, in a sentence; null when nothing in the file turns optimisation off.
    /// An &lt;Optimize&gt;false&lt;/Optimize&gt; that applies to every configuration, or names Release, counts.
    /// </summary>
    public static string? UnoptimisedReason(XDocument project)
    {
        foreach (var optimize in project.Descendants().Where(element => element.Name.LocalName == "Optimize"))
        {
            if (!string.Equals(optimize.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase)) continue;
            var condition = string.Concat(optimize.AncestorsAndSelf().Select(element => (string?)element.Attribute("Condition") ?? ""));
            if (condition.Length == 0 || condition.Contains("Release", StringComparison.OrdinalIgnoreCase))
                return "The project file sets <Optimize>false</Optimize>" + (condition.Length == 0 ? "" : " for Release") + ", and BenchmarkDotNet refuses to measure code built without optimisation.";
        }
        return null;
    }

    /// <summary>Reads <see cref="UnoptimisedReason(XDocument)"/> from a project file; null when the file cannot be read.</summary>
    public static async Task<string?> UnoptimisedReasonAsync(string projectPath, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var stream = SharedFile.OpenRead(projectPath);
            return UnoptimisedReason(await XDocument.LoadAsync(stream, LoadOptions.None, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException) { return null; }
    }
}
