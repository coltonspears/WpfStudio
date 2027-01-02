using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Compares what an extension uses with what WpfStudio offers.
/// </summary>
/// <param name="catalog">What WpfStudio offers.</param>
public sealed class CompatibilityAnalyzer(PlatformCatalog catalog)
{
    // Above this share of missing parts, an extension rarely gets past its start.
    private const double PoorShare = 0.2;

    /// <summary>
    /// Judges a package.
    /// </summary>
    public CompatibilityReport Analyze(VsixContents contents)
    {
        var report = AnalyzeCode(contents);
        if (report.Verdict == CompatibilityVerdict.Refused)
        {
            return report;
        }

        if (contents.Manifest.IsForManagementStudio)
        {
            return report with
            {
                Verdict = CompatibilityVerdict.Poor,
                Summary = "It is made for SQL Server Management Studio and not for Visual Studio, so much of what it adds has no place in WpfStudio."
            };
        }

        return contents.PackMembers.Count > 0 && report.Verdict == CompatibilityVerdict.Good
            ? report with { Summary = $"It is a pack: it does nothing by itself and brings together {contents.PackMembers.Count} other extensions. Each of them is checked and installed on its own." }
            : report;
    }

    private CompatibilityReport AnalyzeCode(VsixContents contents)
    {
        var manifest = contents.Manifest;
        if (PublisherPolicy.IsRefused(manifest.Publisher))
        {
            return Without(CompatibilityVerdict.Refused, PublisherPolicy.ReasonFor(manifest.Publisher));
        }

        if (contents.Assemblies.Count == 0)
        {
            return Without(CompatibilityVerdict.Good, "It brings only files such as snippets, templates or colours, and runs no code.");
        }

        var brought = contents.Assemblies
            .Select(assembly => assembly.Name)
            .Where(name => !VisualStudioAssemblies.IsPartOfVisualStudio(name) && !StudioAssemblies.IsShared(name, contents.StudioLibraries.Count > 0))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var own = OwnAssemblies(contents);
        var uses = contents.Assemblies
            .Where(assembly => brought.Contains(assembly.Name))
            .SelectMany(assembly => assembly.Uses.Where(use => !brought.Contains(use.Assembly)).Select(use => new UseIn(assembly.Name, use)))
            .GroupBy(item => item.Use)
            .ToList();
        var findings = uses
            .Select(group => ToFinding(group, own))
            .Where(finding => finding.Support != ApiSupport.Works)
            .ToList();
        var known = WithoutRepeats(findings)
            .OrderByDescending(finding => finding.IsInOwnCode)
            .ThenByDescending(finding => finding.Support)
            .ThenBy(finding => finding.Use.DisplayName, StringComparer.Ordinal)
            .ToList();

        return Judge(known, uses.Count(group => VisualStudioAssemblies.IsPartOfVisualStudio(group.Key.Assembly)));
    }

    // The assemblies with the packages and exported parts are the extension. The others are libraries, of which it may use little.
    private static HashSet<string> OwnAssemblies(VsixContents contents)
    {
        var registered = contents.Registration.Packages
            .Select(package => package.Assembly)
            .Concat(contents.Registration.Classes.Select(type => type.Assembly))
            .Concat(contents.Manifest.Assets.Where(asset => asset.HasParts).Select(asset => asset.Path))
            .Concat(contents.StudioLibraries)
            .Concat(contents.ModelLibraries)
            .Select(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(path) : path.Split(',').First().Trim())
            .Where(name => name.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return registered.Count > 0 ? registered : [.. contents.Assemblies.Select(assembly => assembly.Name)];
    }

    private ApiFinding ToFinding(IGrouping<ApiUse, UseIn> group, HashSet<string> own)
    {
        var answer = catalog.Check(group.Key);
        var users = group
            .Select(item => item.Assembly)
            .Distinct()
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ApiFinding(group.Key, answer.Support, answer.Note, users, users.Any(own.Contains));
    }

    // When a whole type is missing, its members are missing for the same reason and needn't be listed one by one.
    private static IEnumerable<ApiFinding> WithoutRepeats(List<ApiFinding> findings)
    {
        var missingTypes = findings
            .Where(finding => finding.Use.Kind == ApiUseKind.Type && finding.Support == ApiSupport.Missing)
            .Select(finding => finding.Use.Type)
            .ToHashSet(StringComparer.Ordinal);

        return findings
            .Where(finding => finding.Use.Kind == ApiUseKind.Type || !missingTypes.Contains(finding.Use.Type))
            .DistinctBy(finding => $"{finding.Use.DisplayName} {finding.Support} {finding.IsInOwnCode}");
    }

    private static CompatibilityReport Judge(List<ApiFinding> findings, int usedCount)
    {
        var missing = findings.Count(finding => finding.IsInOwnCode && finding.Support == ApiSupport.Missing);
        var limited = findings.Count(finding => finding.IsInOwnCode && finding.Support is ApiSupport.Unsupported or ApiSupport.Partial);
        if (missing == 0 && limited == 0)
        {
            var inLibraries = findings.Count(finding => finding.Support == ApiSupport.Missing);
            var summary = inLibraries == 0
                ? "Everything it uses is supported."
                : $"Everything its own code uses is supported. Libraries it brings name {inLibraries} more parts that are missing, which it may never use.";

            return new CompatibilityReport(CompatibilityVerdict.Good, summary, findings, usedCount);
        }

        if (missing > PoorShare * Math.Max(usedCount, 1))
        {
            return new CompatibilityReport(CompatibilityVerdict.Poor, $"{missing} of the {usedCount} parts of Visual Studio it uses are missing, so it probably won't start.", findings, usedCount);
        }

        var what = missing == 0 ? $"{limited} parts of Visual Studio it uses work only partly." : $"{missing} of the {usedCount} parts of Visual Studio it uses are missing.";

        return new CompatibilityReport(CompatibilityVerdict.Partly, $"{what} Features that need them won't work.", findings, usedCount);
    }

    private static CompatibilityReport Without(CompatibilityVerdict verdict, string summary) => new(verdict, summary, [], 0);

    private sealed record UseIn(string Assembly, ApiUse Use);
}
