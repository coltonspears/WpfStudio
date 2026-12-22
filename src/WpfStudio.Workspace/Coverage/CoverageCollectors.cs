using System.Text.Json;
using System.Text.RegularExpressions;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Workspace.Coverage;

/// <summary>Which collector a test project gets, or why it gets none: then its tests still run, without coverage.</summary>
public sealed record CoverageChoice(CoverageCollector? Collector, string Problem = "")
{
    public string Description => Collector switch
    {
        CoverageCollector.Coverlet => "coverlet",
        CoverageCollector.Microsoft => "Microsoft code coverage",
        _ => "no collector"
    };
}

/// <summary>
/// Picks the collector for a test project. One that references coverlet.collector gets coverlet, which its authors chose; every other gets
/// the Microsoft collector that comes with Microsoft.NET.Test.Sdk, which writes Cobertura from version 17.3 on.
/// </summary>
public static partial class CoverageCollectors
{
    private static readonly Version CoberturaSince = new(17, 3);

    public static CoverageChoice Choose(string projectPath)
    {
        // A solution runs each of its test projects in one go, and only the collector that every one of them has can be asked for.
        if (!projectPath.EndsWith("proj", StringComparison.OrdinalIgnoreCase)) return new(CoverageCollector.Microsoft);
        var name = Path.GetFileNameWithoutExtension(projectPath);
        string text;
        try
        {
            text = File.ReadAllText(projectPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(CoverageCollector.Microsoft);
        }
        if (!IsSdkStyle(text)) return new(null, $"{name} is an older, non-SDK-style project, so its tests ran without coverage. Coverage needs an SDK-style test project.");
        var packages = ReadAssets(Path.Combine(Path.GetDirectoryName(projectPath)!, "obj", "project.assets.json")) ?? ReadReferences(text);
        if (packages.ContainsKey("coverlet.collector")) return new(CoverageCollector.Coverlet);
        var version = Parse(packages.GetValueOrDefault("Microsoft.CodeCoverage")) ?? Parse(packages.GetValueOrDefault("Microsoft.NET.Test.Sdk"));
        if (version is not null && version < CoberturaSince)
            return new(null, $"{name} uses Microsoft.NET.Test.Sdk {version.ToString(3)}, which cannot write this kind of coverage, so its tests ran without it. "
                + "Update Microsoft.NET.Test.Sdk to 17.3 or later, or add the coverlet.collector package.");
        return new(CoverageCollector.Microsoft);
    }

    /// <summary>The argument of <c>--collect</c> that asks for Cobertura from this collector.</summary>
    public static string CollectArgument(CoverageCollector collector) => collector == CoverageCollector.Coverlet ? "XPlat Code Coverage" : "Code Coverage;Format=cobertura";

    internal static bool IsSdkStyle(string projectText) => SdkStyle().IsMatch(projectText);

    /// <summary>The packages restore resolved, by name, with their versions; null when the project was not restored.</summary>
    internal static Dictionary<string, string?>? ReadAssets(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            using var assets = JsonDocument.Parse(stream);
            if (!assets.RootElement.TryGetProperty("libraries", out var libraries) || libraries.ValueKind != JsonValueKind.Object) return null;
            var packages = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var library in libraries.EnumerateObject())
            {
                int slash = library.Name.IndexOf('/');
                if (slash > 0) packages[library.Name[..slash]] = library.Name[(slash + 1)..];
            }
            return packages;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>What the project file itself references; a version kept centrally is not known from it.</summary>
    internal static Dictionary<string, string?> ReadReferences(string projectText)
    {
        var packages = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in PackageReference().Matches(projectText))
            packages[match.Groups["name"].Value] = match.Groups["version"].Success ? match.Groups["version"].Value : null;
        return packages;
    }

    private static Version? Parse(string? version)
    {
        if (version is null) return null;
        int end = version.IndexOfAny(['-', '+']);
        return Version.TryParse(end < 0 ? version : version[..end], out var parsed) ? parsed : null;
    }

    [GeneratedRegex("""<Project\b[^>]*\bSdk\s*=|<Sdk\s+Name\s*=|<Import\b[^>]*\bSdk\s*=""", RegexOptions.IgnoreCase)]
    private static partial Regex SdkStyle();

    [GeneratedRegex("""<PackageReference\s+(?:Include|Update)\s*=\s*"(?<name>[^"]+)"(?:\s+Version\s*=\s*"(?<version>[^"]*)")?""", RegexOptions.IgnoreCase)]
    private static partial Regex PackageReference();
}
