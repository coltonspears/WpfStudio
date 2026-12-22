using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Contracts;
using WpfStudio.Core.Packages;

namespace WpfStudio.App.Features.Packages;

/// <summary>
/// A row with a target-version dropdown. It starts with the versions the report already knows; opening the dropdown asks the package source
/// for the rest once, so a long list costs nothing until someone looks at it.
/// </summary>
public abstract partial class PackageVersionRow(string id, IEnumerable<string> knownVersions, string targetVersion, Func<PackageVersionRow, Task> loadVersions) : ObservableObject
{
    private bool _versionsRequested;
    public string Id { get; } = id;
    public ObservableCollection<string> Versions { get; } = [.. knownVersions];

    [ObservableProperty]
    public partial string TargetVersion { get; set; } = targetVersion;

    [ObservableProperty]
    public partial bool IsVersionListOpen { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Whether the dropdown offers a version the source lists; every version unless a row says otherwise.</summary>
    public virtual bool Offers(string version) => true;

    partial void OnIsVersionListOpenChanged(bool value)
    {
        if (!value || _versionsRequested) return;
        _versionsRequested = true;
        loadVersions(this).Forget();
    }

    /// <summary>Puts the source's versions in the list, newest first, keeping the chosen one.</summary>
    public void SetVersions(IEnumerable<string> versions)
    {
        var target = TargetVersion;
        var offered = versions.Concat(Versions).Where(Offers)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(v => v, PackageVersions.Comparer).Take(60).ToArray();
        Versions.Clear();
        foreach (var version in offered)
        {
            Versions.Add(version);
        }
        // A row without a choice yet (a vulnerability) takes the newest version offered.
        TargetVersion = target.Length > 0 || Versions.Count == 0 ? target : Versions[0];
    }

    /// <summary>Lets the next opening of the dropdown ask the source again, after a failure.</summary>
    internal void AllowReload() => _versionsRequested = false;
}

/// <summary>An Updates row: a package with a newer version, in every project that references it.</summary>
public sealed class PackageUpdateRow(PackageUpdateSummary summary, Func<PackageVersionRow, Task> loadVersions)
    : PackageVersionRow(summary.Id, [summary.LatestVersion], summary.LatestVersion, loadVersions)
{
    public PackageUpdateSummary Summary { get; } = summary;
    public string CurrentText => string.Join(", ", Summary.CurrentVersions);
    public string LatestVersion => Summary.LatestVersion;
    public string ProjectsText => string.Join(", ", Summary.Usages.Select(u => u.ProjectName));
    /// <summary>Nothing older than the oldest version in use.</summary>
    public override bool Offers(string version) => PackageVersions.Compare(version, Summary.CurrentVersions.Min(PackageVersions.Comparer)) >= 0;
}

/// <summary>A Vulnerabilities row: a package version with advisories, where it is used, and for a transitive one what brings it in.</summary>
public sealed partial class VulnerablePackageRow(VulnerablePackageSummary summary, Func<PackageVersionRow, Task> loadVersions)
    : PackageVersionRow(summary.Id, [], "", loadVersions)
{
    public VulnerablePackageSummary Summary { get; } = summary;
    public string Version => Summary.Version;
    public string Severity => Summary.Severity;
    /// <summary>Critical and High read as errors, the rest as warnings.</summary>
    public bool IsSevere => PackageAdvisory.SeverityRank(Summary.Severity) >= 3;
    public IReadOnlyList<string> AdvisoryUrls => Summary.AdvisoryUrls;
    public string ProjectsText => string.Join(", ", Summary.Usages.Select(u => u.ProjectName));
    public bool IsTransitive => Summary.IsTransitiveOnly;
    public string FixLabel => IsTransitive ? "Add direct reference" : "Update";

    public string FixToolTip => IsTransitive
        ? "Reference this package directly at the chosen version, which overrides the vulnerable one (under central package management, a central version). Check the advisory for the first fixed version."
        : "Update the reference to the chosen version. Check the advisory for the first fixed version.";

    [ObservableProperty]
    public partial string BroughtInBy { get; set; } = "";

    /// <summary>Only versions newer than the vulnerable one.</summary>
    public override bool Offers(string version) => PackageVersions.Compare(version, Summary.Version) > 0;
}

/// <summary>A Consolidate row: a package referenced at more than one version.</summary>
public sealed class PackageConsolidationRow(PackageConsolidationSummary summary, Func<PackageVersionRow, Task> loadVersions)
    : PackageVersionRow(summary.Id, summary.Versions, summary.Versions[0], loadVersions)
{
    public PackageConsolidationSummary Summary { get; } = summary;
    public string VersionsText => string.Join(", ", Summary.Usages.Select(u => $"{u.ProjectName} {u.ResolvedVersion}"));
}

/// <summary>One choice of the Updates tab's "Offer" dropdown.</summary>
public sealed record PackageOfferChoice(string Label, PackageUpdateRange Range)
{
    public override string ToString() => Label;
}
