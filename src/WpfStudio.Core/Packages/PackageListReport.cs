using System.Text.Json;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Packages;

/// <summary>What <c>dotnet list package --format json</c> reports: every project it read, and the problems it met on the way.</summary>
public sealed record PackageListReport(IReadOnlyList<ListedProject> Projects, IReadOnlyList<PackageListProblem> Problems, IReadOnlyList<string> Sources)
{
    public static PackageListReport Empty { get; } = new([], [], []);
    /// <summary>The problems as one sentence each, for a warning line; empty when there were none.</summary>
    public string ProblemText => string.Join(" ", Problems.Select(problem => problem.Text).Where(text => text.Length > 0));
}

/// <summary>A project in a report. A project with no packages of the asked kind has no frameworks.</summary>
public sealed record ListedProject(string Path, IReadOnlyList<ListedFramework> Frameworks)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path.Replace('\\', '/').Split('/')[^1]);
}

public sealed record ListedFramework(string Framework, IReadOnlyList<ListedPackage> Packages);

/// <param name="RequestedVersion">What the project asks for (a version or a range); null for a transitive package.</param>
/// <param name="LatestVersion">The newest version the sources offer, with <c>--outdated</c> only; null when absent or not a version.</param>
public sealed record ListedPackage(string Id, string? RequestedVersion, string ResolvedVersion, bool IsTransitive, bool AutoReferenced = false,
    string? LatestVersion = null, IReadOnlyList<PackageAdvisory>? Vulnerabilities = null, IReadOnlyList<string>? DeprecationReasons = null,
    PackageAlternative? Alternative = null)
{
    public IReadOnlyList<PackageAdvisory> Advisories => Vulnerabilities ?? [];
    public IReadOnlyList<string> Deprecation => DeprecationReasons ?? [];
}

public sealed record PackageAdvisory(string Severity, string AdvisoryUrl)
{
    /// <summary>Critical 4, High 3, Moderate 2, Low 1, anything else 0: the order a list of advisories is worked through.</summary>
    public int Rank => SeverityRank(Severity);
    public static int SeverityRank(string severity) => severity.ToUpperInvariant() switch { "CRITICAL" => 4, "HIGH" => 3, "MODERATE" or "MEDIUM" => 2, "LOW" => 1, _ => 0 };
}

public sealed record PackageAlternative(string Id, string VersionRange);
public sealed record PackageListProblem(string? Project, string Level, string Text);

/// <summary>A <c>dotnet list package</c> run that gave nothing to show, with the sentence that says why and what to do.</summary>
public sealed class PackageListException(string message) : Exception(message);

/// <summary>Reads the JSON of <c>dotnet list package</c> (output version 1, SDK 7.0.200 and later) for every kind of listing.</summary>
public static partial class PackageListReader
{
    /// <summary>The first SDK whose <c>dotnet list package</c> writes JSON.</summary>
    public const string MinimumJsonSdk = "7.0.200";

    public static string OldSdkMessage(string? sdkVersion) =>
        $"Package lists need .NET SDK {MinimumJsonSdk} or later, which can write them as JSON{(string.IsNullOrWhiteSpace(sdkVersion) ? "" : $"; this folder uses SDK {sdkVersion.Trim()}")}. Install a newer SDK, or allow one in global.json, then check again.";

    /// <summary>
    /// The report in a command's standard output. The SDK can print a notice line first, so the JSON starts at the first line that opens
    /// with a brace. Throws <see cref="PackageListException"/> with a readable reason when there is no report to show.
    /// </summary>
    public static PackageListReport Read(int exitCode, string standardOutput, string standardError = "", string? sdkVersion = null)
    {
        if (MentionsUnknownFormatOption(standardOutput + "\n" + standardError)) throw new PackageListException(OldSdkMessage(sdkVersion));
        var start = JsonLineRegex().Match(standardOutput);
        if (!start.Success) throw new PackageListException(Tail(standardError.Trim().Length > 0 ? standardOutput + standardError : standardOutput, "dotnet list package wrote no report."));
        PackageListReport report;
        try
        {
            using var json = JsonDocument.Parse(standardOutput[start.Index..]);
            report = Parse(json.RootElement);
        }
        catch (JsonException)
        {
            throw new PackageListException(Tail(standardOutput + standardError, "dotnet list package wrote a report that could not be read."));
        }
        // A failed run can still list the projects it read; with none of them it has nothing but its problems to say.
        if (exitCode != 0 && report.Projects.All(project => project.Frameworks.Count == 0))
            throw new PackageListException(report.ProblemText is { Length: > 0 } problems ? problems : Tail(standardOutput + standardError, $"dotnet list package exited with code {exitCode}."));
        return report;
    }

    private static PackageListReport Parse(JsonElement root)
    {
        var problems = new List<PackageListProblem>();
        if (root.TryGetProperty("problems", out var problemArray) && problemArray.ValueKind == JsonValueKind.Array)
            foreach (var problem in problemArray.EnumerateArray()) problems.Add(new(Text(problem, "project") is { Length: > 0 } p ? p : null, Text(problem, "level"), Text(problem, "text")));
        var sources = root.TryGetProperty("sources", out var sourceArray) && sourceArray.ValueKind == JsonValueKind.Array
            ? sourceArray.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray() : [];
        var projects = new List<ListedProject>();
        if (root.TryGetProperty("projects", out var projectArray) && projectArray.ValueKind == JsonValueKind.Array)
            foreach (var project in projectArray.EnumerateArray())
            {
                var frameworks = new List<ListedFramework>();
                if (project.TryGetProperty("frameworks", out var frameworkArray) && frameworkArray.ValueKind == JsonValueKind.Array)
                    foreach (var framework in frameworkArray.EnumerateArray())
                    {
                        var packages = new List<ListedPackage>();
                        Add(framework, "topLevelPackages", false, packages);
                        Add(framework, "transitivePackages", true, packages);
                        frameworks.Add(new(Text(framework, "framework"), packages));
                    }
                projects.Add(new(Text(project, "path"), frameworks));
            }
        return new(projects, problems, sources);
    }

    private static void Add(JsonElement framework, string property, bool transitive, List<ListedPackage> packages)
    {
        if (!framework.TryGetProperty(property, out var array) || array.ValueKind != JsonValueKind.Array) return;
        foreach (var package in array.EnumerateArray())
        {
            var id = Text(package, "id");
            if (id.Length == 0) continue;
            var latest = Text(package, "latestVersion");
            IReadOnlyList<PackageAdvisory>? advisories = package.TryGetProperty("vulnerabilities", out var vulnerabilities) && vulnerabilities.ValueKind == JsonValueKind.Array
                ? vulnerabilities.EnumerateArray().Select(v => new PackageAdvisory(Text(v, "severity"), Text(v, "advisoryurl"))).ToArray() : null;
            IReadOnlyList<string>? reasons = package.TryGetProperty("deprecationReasons", out var deprecation) && deprecation.ValueKind == JsonValueKind.Array
                ? deprecation.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray() : null;
            var alternative = package.TryGetProperty("alternativePackage", out var alt) && alt.ValueKind == JsonValueKind.Object && Text(alt, "id") is { Length: > 0 } altId
                ? new PackageAlternative(altId, Text(alt, "versionRange")) : null;
            packages.Add(new(id, transitive ? null : Text(package, "requestedVersion"), Text(package, "resolvedVersion"), transitive,
                package.TryGetProperty("autoReferenced", out var auto) && auto.ValueKind == JsonValueKind.True,
                PackageVersions.IsExact(latest) ? latest : null, advisories, reasons, alternative));
        }
    }

    /// <summary>SDKs before 7.0.200 reject <c>--format</c> as an unknown option; SDK 7.0.100 calls it unrecognized.</summary>
    private static bool MentionsUnknownFormatOption(string text) => text.Contains("--format", StringComparison.Ordinal)
        && (text.Contains("Unrecognized", StringComparison.OrdinalIgnoreCase) || text.Contains("Unknown option", StringComparison.OrdinalIgnoreCase)
            || text.Contains("not a valid option", StringComparison.OrdinalIgnoreCase));

    private static string Tail(string text, string fallback)
    {
        text = text.Trim();
        return text.Length == 0 ? fallback : text.Length > 1200 ? text[^1200..].Trim() : text;
    }

    private static string Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    [GeneratedRegex(@"^\s*\{", RegexOptions.Multiline)]
    private static partial Regex JsonLineRegex();
}
