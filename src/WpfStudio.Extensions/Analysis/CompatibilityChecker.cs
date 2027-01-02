using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.Extensions.Options;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Judges packages against what the running WpfStudio offers.
/// </summary>
/// <param name="paths">Where the stand-ins for Visual Studio's assemblies are.</param>
public sealed class CompatibilityChecker(IOptions<ExtensionPaths> paths) : ICompatibilityChecker
{
    private readonly Lazy<string> _platform = new(() => string.Join(' ', paths.Value.StandIns.Order(StringComparer.OrdinalIgnoreCase).Select(BuildOf)));

    /// <inheritdoc/>
    public string Platform => _platform.Value;

    /// <inheritdoc/>
    public CompatibilityReport Check(VsixContents contents)
    {
        // Opened for each check: it holds some two hundred files open, and packages are judged rarely.
        using var catalog = PlatformCatalog.OfThisProcess(paths.Value.StandIns);

        return new CompatibilityAnalyzer(catalog).Analyze(contents);
    }

    // The compiler gives each different assembly another id.
    private static string BuildOf(string assembly)
    {
        using var file = new PEReader(File.OpenRead(assembly));
        var metadata = file.GetMetadataReader();

        return metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("N");
    }
}
