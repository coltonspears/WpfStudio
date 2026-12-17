namespace WpfStudio.Core.Packages;

/// <summary>Where a package is used: one project, the frameworks it is listed for there, and the versions it asks for and gets.</summary>
public sealed record PackageUsage(string ProjectPath, string Frameworks, string? RequestedVersion, string ResolvedVersion, bool IsTransitive)
{
    public string ProjectName => new ListedProject(ProjectPath, []).Name;
}

/// <summary>A package with a newer version, across every project that references it directly.</summary>
public sealed record PackageUpdateSummary(string Id, IReadOnlyList<string> CurrentVersions, string LatestVersion, IReadOnlyList<PackageUsage> Usages);

/// <summary>A package version with known advisories, and every project that ends up with it.</summary>
public sealed record VulnerablePackageSummary(string Id, string Version, string Severity, IReadOnlyList<string> AdvisoryUrls, IReadOnlyList<PackageUsage> Usages)
{
    /// <summary>No project references it directly: it arrives through another package.</summary>
    public bool IsTransitiveOnly => Usages.All(usage => usage.IsTransitive);
}

/// <summary>A package the solution references at more than one version.</summary>
public sealed record PackageConsolidationSummary(string Id, IReadOnlyList<string> Versions, IReadOnlyList<PackageUsage> Usages);

/// <summary>Why a package is deprecated and what to use instead, as the package source says.</summary>
public sealed record PackageDeprecation(string Id, string Version, IReadOnlyList<string> Reasons, PackageAlternative? Alternative)
{
    public string Text => $"Deprecated ({(Reasons.Count == 0 ? "no reason given" : string.Join(", ", Reasons))})"
        + (Alternative is null ? "" : $"; use {Alternative.Id}{(Alternative.VersionRange is { Length: > 0 } range && range != ">= 0.0.0" ? " " + range : "")} instead");
}

/// <summary>Turns reports into the rows of the Updates, Vulnerabilities and Consolidate lists. Each list is ordered and bounded.</summary>
public static class PackageSummaries
{
    /// <summary>The most rows a list shows; a solution with more is told to narrow the scope.</summary>
    public const int MaxRows = 500;

    public static IReadOnlyList<PackageUpdateSummary> Updates(PackageListReport report) => Usages(report, package => !package.IsTransitive && !package.AutoReferenced && package.LatestVersion is not null)
        // By package and offered version: with --highest-minor one package can be offered 12.0.3 in one project and 13.0.4 in another,
        // and one row per offer keeps each project within the range that was asked for.
        .GroupBy(item => (Id: item.Package.Id.ToUpperInvariant(), Latest: item.Package.LatestVersion!.ToUpperInvariant()))
        .Select(group =>
        {
            var latest = group.First().Package.LatestVersion!;
            var usages = Merge(group);
            var current = usages.Select(usage => usage.ResolvedVersion).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(v => v, PackageVersions.Comparer).ToArray();
            return new PackageUpdateSummary(group.First().Package.Id, current, latest, usages);
        })
        // --outdated lists a package whose resolved version is newer than "latest" when the source lacks it; that is not an update.
        .Where(row => row.CurrentVersions.Any(version => PackageVersions.Compare(version, row.LatestVersion) < 0))
        .OrderBy(row => row.Id, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.LatestVersion, PackageVersions.Comparer).Take(MaxRows).ToArray();

    public static IReadOnlyList<VulnerablePackageSummary> Vulnerabilities(PackageListReport report) => Usages(report, package => package.Advisories.Count > 0)
        .GroupBy(item => (Id: item.Package.Id.ToUpperInvariant(), Version: item.Package.ResolvedVersion.ToUpperInvariant()))
        .Select(group =>
        {
            var advisories = group.SelectMany(item => item.Package.Advisories).ToArray();
            var worst = advisories.OrderByDescending(advisory => advisory.Rank).First().Severity;
            return new VulnerablePackageSummary(group.First().Package.Id, group.First().Package.ResolvedVersion, worst,
                advisories.Select(advisory => advisory.AdvisoryUrl).Where(url => url.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), Merge(group));
        })
        .OrderByDescending(row => PackageAdvisory.SeverityRank(row.Severity)).ThenBy(row => row.Id, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Version, PackageVersions.Comparer).Take(MaxRows).ToArray();

    /// <summary>Packages that projects reference directly at different versions, from a plain (or any) listing.</summary>
    public static IReadOnlyList<PackageConsolidationSummary> Consolidation(PackageListReport report) => Usages(report, package => !package.IsTransitive && !package.AutoReferenced)
        .GroupBy(item => item.Package.Id, StringComparer.OrdinalIgnoreCase)
        .Select(group => new PackageConsolidationSummary(group.First().Package.Id,
            group.Select(item => item.Package.ResolvedVersion).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(v => v, PackageVersions.Comparer).ToArray(), Merge(group)))
        .Where(row => row.Versions.Count > 1)
        .OrderBy(row => row.Id, StringComparer.OrdinalIgnoreCase).Take(MaxRows).ToArray();

    /// <summary>Deprecated packages of a <c>--deprecated</c> report by ID, for marking the Installed list.</summary>
    public static IReadOnlyDictionary<string, PackageDeprecation> Deprecations(PackageListReport report)
    {
        var result = new Dictionary<string, PackageDeprecation>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, _, package) in Usages(report, package => package.Deprecation.Count > 0 || package.Alternative is not null))
            result.TryAdd(package.Id, new(package.Id, package.ResolvedVersion, package.Deprecation, package.Alternative));
        return result;
    }

    /// <summary>True when the report has more rows than a list shows.</summary>
    public static bool IsTruncated<T>(IReadOnlyList<T> rows) => rows.Count >= MaxRows;

    private static IEnumerable<(ListedProject Project, ListedFramework Framework, ListedPackage Package)> Usages(PackageListReport report, Func<ListedPackage, bool> include) =>
        from project in report.Projects from framework in project.Frameworks from package in framework.Packages where include(package) select (project, framework, package);

    /// <summary>One usage per project and version: a multi-targeting project lists a package once per framework.</summary>
    private static IReadOnlyList<PackageUsage> Merge(IEnumerable<(ListedProject Project, ListedFramework Framework, ListedPackage Package)> items) => items
        .GroupBy(item => (Path: item.Project.Path.ToUpperInvariant(), Version: item.Package.ResolvedVersion.ToUpperInvariant(), item.Package.IsTransitive))
        .Select(group => new PackageUsage(group.First().Project.Path, string.Join(", ", group.Select(item => item.Framework.Framework).Distinct(StringComparer.OrdinalIgnoreCase)),
            group.First().Package.RequestedVersion, group.First().Package.ResolvedVersion, group.Key.IsTransitive))
        .OrderBy(usage => usage.ProjectName, StringComparer.OrdinalIgnoreCase).ToArray();
}
