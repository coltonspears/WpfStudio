using System.Text.Json;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.Workspace.EfMigrations;

/// <summary>A version of the tool to install: <paramref name="Version"/> as <c>dotnet tool install --version</c> takes it, or null for the newest.</summary>
public sealed record EfMigrationsToolVersion(string? Version, string Text);

/// <summary>
/// What the window knows about EF Core in the solution without running anything: which projects use it (from the package
/// references the workspace already evaluated), which major version, and whether a tool manifest lists <c>dotnet-ef</c>.
/// </summary>
public static class EfMigrationsTool
{
    /// <summary>The core package; providers and the design package bring it in too.</summary>
    public const string CorePackage = "Microsoft.EntityFrameworkCore";
    public const string DesignPackage = "Microsoft.EntityFrameworkCore.Design";
    public const string ToolsPackage = "Microsoft.EntityFrameworkCore.Tools";

    /// <summary>
    /// True when the project references EF Core itself or a provider (Microsoft.EntityFrameworkCore.SqlServer,
    /// Npgsql.EntityFrameworkCore.PostgreSQL…). A project that only references the design or tools package, as a startup
    /// project does for the tool's sake, does not hold a context and is left out.
    /// </summary>
    public static bool ReferencesEfCore(WorkspaceProject project) => EfPackages(project).Any(package => !IsToolingOnly(package.Name));

    /// <summary>The major version of EF Core the project uses, read from the core package, else another EF Core package; null when none gives one.</summary>
    public static int? EfCoreMajor(WorkspaceProject project)
    {
        var packages = EfPackages(project).ToArray();
        return packages.Where(package => package.Name.Equals(CorePackage, StringComparison.OrdinalIgnoreCase))
            .Concat(packages.Where(package => package.Name.StartsWith(CorePackage + ".", StringComparison.OrdinalIgnoreCase)))
            .Concat(packages)
            .Select(package => EfMigrationsOutput.MajorVersion(package.Version?.TrimStart('[', '(')))
            .FirstOrDefault(major => major is not null);
    }

    /// <summary>The versions Install offers: the one matching the project's EF Core first when it is known, then the newest.</summary>
    public static IReadOnlyList<EfMigrationsToolVersion> InstallChoices(int? efCoreMajor, string? projectName = null) => efCoreMajor is { } major
        ? [new($"{major}.*", $"{major}.* (matches EF Core {major}" + (projectName is null ? ")" : $" in {projectName})")), new(null, "Newest version")]
        : [new(null, "Newest version")];

    /// <summary>
    /// The tool manifest <c>dotnet</c> uses from <paramref name="directory"/>: <c>.config/dotnet-tools.json</c> or
    /// <c>dotnet-tools.json</c> in it or the nearest folder above; null when there is none.
    /// </summary>
    public static string? FindManifest(string directory)
    {
        for (var folder = new DirectoryInfo(Path.GetFullPath(directory)); folder is not null; folder = folder.Parent)
        {
            foreach (var candidate in new[] { Path.Combine(folder.FullName, ".config", "dotnet-tools.json"), Path.Combine(folder.FullName, "dotnet-tools.json") })
                if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>The version of <c>dotnet-ef</c> a manifest lists; null when it does not list it or cannot be read.</summary>
    public static string? LocalVersion(string manifestPath)
    {
        try
        {
            using var json = JsonDocument.Parse(SharedFile.ReadAllText(manifestPath), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("tools", out var tools) || tools.ValueKind != JsonValueKind.Object) return null;
            foreach (var tool in tools.EnumerateObject())
                if (tool.Name.Equals(EfMigrationsCommandLine.ToolPackage, StringComparison.OrdinalIgnoreCase))
                    return tool.Value.ValueKind == JsonValueKind.Object && tool.Value.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String ? version.GetString() ?? "" : "";
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>The core package, its own packages and those built on it (providers, Identity stores), which all carry its name after a dot.</summary>
    private static IEnumerable<ProjectDependency> EfPackages(WorkspaceProject project) => (project.Dependencies ?? []).Where(dependency =>
        dependency.Kind == "Package" && dependency.Name.Contains(".EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));

    private static bool IsToolingOnly(string package) => package.Equals(DesignPackage, StringComparison.OrdinalIgnoreCase) || package.Equals(ToolsPackage, StringComparison.OrdinalIgnoreCase);
}
