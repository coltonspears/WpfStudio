using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Scratchpad;

/// <summary>What <c>dotnet package search</c> found: package ids with their versions, and the sources' problems in words.</summary>
public sealed record ScratchpadPackageSearch(IReadOnlyList<(string Id, string Version)> Packages, string Problem)
{
    public static ScratchpadPackageSearch Empty { get; } = new([], "");
}

/// <summary>
/// Package ids and versions for the Add package form, through <c>dotnet package search</c>: it reads the same NuGet.Config sources
/// and credentials as the restore that <c>#:package</c> starts, so the versions offered are the ones the run can get.
/// </summary>
public static partial class ScratchpadPackages
{
    /// <summary>NuGet's own rule for a package id (NuGet.Packaging's PackageIdValidator): word characters in runs joined by single dots or dashes, at most 100.</summary>
    [GeneratedRegex(@"^\w+([.-]\w+)*$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex IdPattern();

    public const int MaxIdLength = 100;

    /// <summary>Why <paramref name="id"/> is not a valid package id, or null when it is. Empty text is not an error yet.</summary>
    public static string? IdError(string? id)
    {
        var text = (id ?? "").Trim();
        if (text.Length == 0) return null;
        if (text.Length > MaxIdLength) return $"A package id has at most {MaxIdLength} characters.";
        if (!IdPattern().IsMatch(text)) return "A package id is letters, digits and underscores, in parts joined by single dots or dashes (for example Humanizer.Core).";
        return null;
    }

    public static bool IsValidId(string? id) => !string.IsNullOrWhiteSpace(id) && IdError(id) is null;

    /// <summary>Reads <c>dotnet package search --format json</c>. Unreadable output gives no packages and says why.</summary>
    public static ScratchpadPackageSearch ReadSearch(string json)
    {
        var start = json.IndexOf('{', StringComparison.Ordinal);
        if (start < 0) return new([], FirstLine(json));
        try
        {
            using var document = JsonDocument.Parse(json[start..], new JsonDocumentOptions { AllowTrailingCommas = true });
            var root = document.RootElement;
            var packages = new List<(string, string)>();
            var problems = new List<string>();
            Problems(root, problems);
            if (root.TryGetProperty("searchResult", out var results) && results.ValueKind == JsonValueKind.Array)
                foreach (var source in results.EnumerateArray())
                {
                    Problems(source, problems);
                    if (!source.TryGetProperty("packages", out var list) || list.ValueKind != JsonValueKind.Array) continue;
                    foreach (var package in list.EnumerateArray())
                    {
                        var id = Text(package, "id");
                        var version = Text(package, "version") is { Length: > 0 } exact ? exact : Text(package, "latestVersion");
                        if (id.Length > 0) packages.Add((id, version));
                    }
                }
            return new(packages, string.Join(" ", problems.Distinct()));
        }
        catch (JsonException)
        {
            return new([], FirstLine(json));
        }
    }

    /// <summary>The versions of the search result, newest first, without duplicates; prereleases after every stable version when asked for.</summary>
    public static IReadOnlyList<string> Versions(ScratchpadPackageSearch search, string id, bool includePrerelease) =>
        Packages.PackageVersions.SortNewestFirst(search.Packages.Where(package => package.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase)).Select(package => package.Version), includePrerelease);

    /// <summary>The distinct ids of a search result, in the order the sources ranked them.</summary>
    public static IReadOnlyList<string> Ids(ScratchpadPackageSearch search) =>
        search.Packages.Select(package => package.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Every version of <paramref name="id"/> the configured sources have, through <c>dotnet package search --exact-match</c>.</summary>
    public static Task<ScratchpadPackageSearch> FindVersionsAsync(string id, string directory, CancellationToken cancellationToken) =>
        SearchAsync(directory, ["package", "search", id.Trim(), "--exact-match", "--prerelease", "--format", "json"], cancellationToken);

    /// <summary>Package ids that match <paramref name="text"/>, at most <paramref name="take"/>, as the sources' search ranks them.</summary>
    public static Task<ScratchpadPackageSearch> SuggestAsync(string text, string directory, int take, CancellationToken cancellationToken) =>
        SearchAsync(directory, ["package", "search", text.Trim(), "--take", take.ToString(System.Globalization.CultureInfo.InvariantCulture), "--format", "json"], cancellationToken);

    private static async Task<ScratchpadPackageSearch> SearchAsync(string directory, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        ScratchpadProcess.Prepare(start);
        try
        {
            var (_, output, error) = await ScratchpadProcess.CaptureAsync(start, cancellationToken).ConfigureAwait(false);
            var search = ReadSearch(output);
            return search.Packages.Count == 0 && search.Problem.Length == 0 && error.Trim().Length > 0 ? search with { Problem = FirstLine(error) } : search;
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            return new([], "Could not start dotnet: " + exception.Message);
        }
    }

    private static void Problems(JsonElement element, List<string> problems)
    {
        if (!element.TryGetProperty("problems", out var list) || list.ValueKind != JsonValueKind.Array) return;
        foreach (var problem in list.EnumerateArray())
            if (Text(problem, "text") is { Length: > 0 } text) problems.Add(text);
    }

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static string FirstLine(string text) => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
}
