using System.IO;
using WpfStudio.Core.Packages;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Packages;

/// <summary>
/// The packages of the open solution as an agent reads them: what each project uses, read from restore output as the Installed tab and
/// the consolidation check read it, joined with what the pane's own update, vulnerability and deprecation checks show. Nothing here asks
/// a package source. Called on the UI thread.
/// </summary>
public partial class PackagesViewModel
{
    public async Task<StudioPackages> PackagesForAgentAsync(string? workspacePath, IReadOnlyList<string> projectPaths, bool includeTransitive, CancellationToken token)
    {
        // A solution or project is listed in one go; a folder has no file to list, so each project is.
        IReadOnlyList<string> targets = workspacePath is { } path && File.Exists(path) ? [path] : projectPaths;
        if (targets.Count == 0) throw new InvalidOperationException("The open workspace has no projects whose packages could be listed.");
        var projects = new List<ListedProject>();
        var problems = new List<string>();
        foreach (var target in targets)
        {
            try
            {
                var report = await _service.ListAsync(new(target, PackageListKind.Installed, includeTransitive), token);
                projects.AddRange(report.Projects);
                problems.AddRange(report.Problems.Select(problem => problem.Text).Where(text => text.Length > 0));
            }
            catch (PackageListException exception)
            {
                problems.Add(exception.Message);
            }
        }
        var updates = Updates.SelectMany(row => row.Summary.Usages.Select(usage => (usage.ProjectPath, row.Summary.Id, row.Summary.LatestVersion)))
            .GroupBy(entry => (Project: Path.GetFullPath(entry.ProjectPath), entry.Id), entry => entry.LatestVersion, ProjectAndId).ToDictionary(group => group.Key, group => group.First(), ProjectAndId);
        var advisories = Vulnerabilities.SelectMany(row => row.Summary.Usages.Select(usage => (usage.ProjectPath, row.Summary.Id, row.Summary.Version, row.Summary.Severity, row.Summary.AdvisoryUrls)))
            .ToLookup(entry => (Project: Path.GetFullPath(entry.ProjectPath), entry.Id), ProjectAndId);
        // The Installed tab knows deprecations for the one project it shows, once its check ran.
        var deprecations = SelectedProject is { } shown && !IsSolutionScope
            ? Installed.Where(row => row.Deprecation is not null).ToDictionary(row => (Project: Path.GetFullPath(shown.ProjectPath), row.Id), row => row.Deprecation!, ProjectAndId)
            : new Dictionary<(string Project, string Id), string>(ProjectAndId);
        var packages = new List<StudioPackage>();
        foreach (var project in projects)
        {
            string full = Path.GetFullPath(project.Path);
            foreach (var group in project.Frameworks.SelectMany(framework => framework.Packages.Select(package => (framework.Framework, Package: package)))
                .GroupBy(entry => (entry.Package.Id, entry.Package.ResolvedVersion, entry.Package.IsTransitive)))
            {
                var package = group.First().Package;
                var key = (full, package.Id);
                packages.Add(new(full, package.Id, package.RequestedVersion, package.ResolvedVersion, package.IsTransitive, [.. group.Select(entry => entry.Framework)],
                    updates.GetValueOrDefault(key), deprecations.GetValueOrDefault(key),
                    [.. advisories[key].Where(entry => entry.Version.Equals(package.ResolvedVersion, StringComparison.OrdinalIgnoreCase))
                        .SelectMany(entry => entry.AdvisoryUrls.Count == 0 ? [new StudioPackageAdvisory(entry.Severity, null)] : entry.AdvisoryUrls.Select(url => new StudioPackageAdvisory(entry.Severity, url)))]));
            }
        }
        return new(packages, _updatesFrom?.Scope, _vulnerabilitiesFrom?.Scope, problems);
    }

    private static readonly IEqualityComparer<(string Project, string Id)> ProjectAndId = EqualityComparer<(string Project, string Id)>.Create(
        (left, right) => string.Equals(left.Project, right.Project, StringComparison.OrdinalIgnoreCase) && string.Equals(left.Id, right.Id, StringComparison.OrdinalIgnoreCase),
        key => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.Project), StringComparer.OrdinalIgnoreCase.GetHashCode(key.Id)));
}
