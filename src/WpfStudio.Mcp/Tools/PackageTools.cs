using System.ComponentModel;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <summary>A known vulnerability of a package version, as the Packages pane's last check reported it.</summary>
public sealed record StudioPackageAdvisory(string Severity, string? Url);

/// <summary>
/// A package a project uses. <paramref name="Latest"/>, <paramref name="Deprecation"/> and <paramref name="Advisories"/> come from the Packages
/// pane's own checks and are null or empty when the pane has not made them.
/// </summary>
public sealed record StudioPackage(string Project, string Id, string? Requested, string? Resolved, bool Transitive, IReadOnlyList<string> Frameworks,
    string? Latest, string? Deprecation, IReadOnlyList<StudioPackageAdvisory> Advisories);

/// <param name="UpdatesCheckedFor">What the Packages pane's shown check for newer versions covered, such as "the solution" or a project's name; null when it shows none.</param>
/// <param name="VulnerabilitiesCheckedFor">What the Packages pane's shown check for known vulnerabilities covered; null when it shows none.</param>
/// <param name="Problems">What went wrong reading the projects, one sentence each.</param>
public sealed record StudioPackages(IReadOnlyList<StudioPackage> Packages, string? UpdatesCheckedFor, string? VulnerabilitiesCheckedFor, IReadOnlyList<string> Problems);

/// <summary>The NuGet packages of the open solution, as the IDE's Packages pane knows them. Every member may be called from any thread.</summary>
public interface IPackagesHost
{
    /// <summary>
    /// The packages each project uses, read from the projects' restore output the way the Packages pane's Installed tab reads it, so without a
    /// network call, joined with what the pane's own update and vulnerability checks found.
    /// </summary>
    /// <exception cref="InvalidOperationException">No solution is open, or the packages could not be listed; the message says why.</exception>
    Task<StudioPackages> GetPackagesAsync(bool includeTransitive, CancellationToken cancellationToken);
}

public sealed record PackageVulnerability(string Severity, string? Advisory = null);

/// <param name="Latest">The newest version the Packages pane found, when it is newer than the one in use.</param>
/// <param name="Deprecated">Why the package is deprecated, when the pane found it is.</param>
public sealed record PackageRow(string Project, string Package, string? Requested = null, string? Resolved = null, bool? Transitive = null, string? Latest = null, string? Deprecated = null, IReadOnlyList<PackageVulnerability>? Vulnerabilities = null);

/// <param name="Total">Packages that match, of which <paramref name="Packages"/> is one page.</param>
/// <param name="UpdatesChecked">What the Packages pane's check for newer versions covered ("the solution" or a project), or null when it shows none: latest is then unknown, not absent.</param>
/// <param name="VulnerabilitiesChecked">What the Packages pane's check for known vulnerabilities covered, or null when it shows none.</param>
public sealed record PackageList(int Total, IReadOnlyList<PackageRow> Packages, int? NextOffset = null, string? UpdatesChecked = null, string? VulnerabilitiesChecked = null, IReadOnlyList<string>? Problems = null, string? Note = null);

/// <summary>Reading the NuGet packages of the open solution, as the Packages pane shows them.</summary>
public sealed class PackageToolProvider(IPackagesHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "packages";
    public string Title => "Packages";
    public string Summary => "List the NuGet packages each project uses, with the versions requested and resolved, and what the Packages pane found about newer versions, deprecation and vulnerabilities.";
    public string? Instructions => null;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new PackageTools(host, studio));
}

internal sealed class PackageTools(IPackagesHost host, IStudioHost studio)
{
    [McpServerTool(Name = "packages_list", Title = "List the NuGet packages", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the NuGet packages of the open solution, per project: the version the project asks for and the one restore resolved. It reads the projects' restore output, so it makes no network call; a project that was never restored has nothing to list. latest, deprecated and vulnerabilities come from the checks the IDE's Packages pane shows (its Updates and Vulnerabilities tabs, and deprecation on its Installed tab); updatesChecked and vulnerabilitiesChecked say what those checks covered, the solution or one project, and are absent when the pane shows none, in which case nothing is known about newer versions or vulnerabilities.")]
    public async Task<PackageList> List(
        [Description("Only this project: its name, file name or path.")] string? project = null,
        [Description("Only packages whose id contains this text.")] string? package = null,
        [Description("Also list the packages the project's packages bring in.")] bool includeTransitive = false,
        [Description("Only packages the Packages pane found a newer version of.")] bool onlyOutdated = false,
        [Description("Only packages with a known vulnerability or a deprecation.")] bool onlyFlagged = false,
        [Description("Skip this many packages; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many packages, 1 to 500.")] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        string? projectPath = string.IsNullOrWhiteSpace(project) ? null : (await ToolInput.ProjectAsync(studio, project, cancellationToken).ConfigureAwait(false)).ProjectPath;
        var found = await host.GetPackagesAsync(includeTransitive, cancellationToken).ConfigureAwait(false);
        var matching = found.Packages.Where(p => (projectPath is null || ToolInput.SamePath(p.Project, projectPath))
                && (string.IsNullOrWhiteSpace(package) || p.Id.Contains(package.Trim(), StringComparison.OrdinalIgnoreCase))
                && (includeTransitive || !p.Transitive)
                && (!onlyOutdated || IsNewer(p))
                && (!onlyFlagged || p.Advisories.Count > 0 || p.Deprecation is not null))
            .OrderBy(p => Path.GetFileNameWithoutExtension(p.Project), StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Transitive).ThenBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        var (page, next) = ToolInput.Page(matching, offset, limit, 500);
        var rows = page.Select(p => new PackageRow(Path.GetFileNameWithoutExtension(p.Project), p.Id, p.Requested, p.Resolved, p.Transitive ? true : null,
            IsNewer(p) ? p.Latest : null, ToolInput.Clip(p.Deprecation, 300),
            p.Advisories.Count == 0 ? null : [.. p.Advisories.Take(10).Select(a => new PackageVulnerability(a.Severity, a.Url))])).ToArray();
        string? note = found.Packages.Count == 0 ? "No packages were found. A project that was never restored has none to list; building restores it."
            : matching.Length == 0 ? "No package matches."
            : (onlyOutdated && found.UpdatesCheckedFor is null) || (onlyFlagged && found.VulnerabilitiesCheckedFor is null)
                ? "The Packages pane has not checked for updates or vulnerabilities, so nothing is known about them. The user can check in the Packages pane (Tools > NuGet packages)."
                : null;
        return new(matching.Length, rows, next, found.UpdatesCheckedFor, found.VulnerabilitiesCheckedFor,
            found.Problems.Count == 0 ? null : [.. found.Problems.Take(20).Select(p => ToolInput.Clip(p, 500)!)], note);
    }

    /// <summary>Whether the newest version the pane found differs from the resolved one; the pane only records newer versions.</summary>
    private static bool IsNewer(StudioPackage package) =>
        package.Latest is { Length: > 0 } latest && !string.Equals(latest, package.Resolved, StringComparison.OrdinalIgnoreCase);
}
