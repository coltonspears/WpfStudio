using System.Text.Json;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Packages;

/// <param name="Versions">Every version the source listed for the package, when its search gave them (a direct V3 search does); null otherwise.</param>
public sealed record PackageFeedHit(string Id, string Version, string Description = "", string Authors = "", long Downloads = 0, string? ProjectUrl = null,
    IReadOnlyList<string>? Versions = null);

/// <summary>What one source answered to <c>dotnet package search</c>: its packages and its own problems.</summary>
public sealed record PackageFeedSourceResult(string SourceName, IReadOnlyList<PackageFeedHit> Packages, IReadOnlyList<string> Problems);

/// <param name="Problems">Problems of the whole command (a bad option, an http source NuGet refuses), as opposed to those of one source.</param>
public sealed record PackageFeedSearchOutput(IReadOnlyList<PackageFeedSourceResult> Sources, IReadOnlyList<string> Problems)
{
    public IReadOnlyList<PackageFeedHit> Packages => [.. Sources.SelectMany(source => source.Packages)];
    public IReadOnlyList<string> AllProblems => [.. Problems.Concat(Sources.SelectMany(source => source.Problems)).Where(text => text.Length > 0)];
}

public enum PackageFeedProblemKind { SignIn, Unreachable, InsecureHttp, MissingFolder, UnknownSource, OldSdk, Other }

/// <param name="Sentence">What happened and what to do, for the pane.</param>
/// <param name="Detail">The SDK's own words, for a tooltip; null when the sentence is all there is.</param>
public sealed record PackageFeedProblem(PackageFeedProblemKind Kind, string Sentence, string? Detail = null)
{
    public bool NeedsSignIn => Kind == PackageFeedProblemKind.SignIn;
}

/// <summary>How to search a source: NuGet's V3 search service over HTTP, or <c>dotnet package search</c>; Probe when the service index has not been read yet.</summary>
public enum PackageFeedRoute { Direct, Sdk, Probe }

/// <summary>What reading a source's V3 service index showed.</summary>
public enum PackageFeedProbe { NotProbed, Searchable, NoSearchService, NotV3, NeedsSignIn, Failed }

/// <summary>
/// Searching package sources through the .NET SDK, which applies the nuget.config chain, stored credentials and credential providers that a
/// plain HTTP request cannot: argument lists, the reader for its JSON, the sentences for its problems, the choice between a direct V3 search
/// and the SDK, and the merge of several sources into one list.
/// </summary>
public static partial class PackageFeedSearch
{
    /// <summary><c>dotnet package search</c> first shipped in SDK 8.0.200.</summary>
    public const string MinimumSdk = "8.0.200";
    public const string OldSdkSentence = "Searching this source needs .NET SDK 8.0.200 or newer. Install a newer SDK, or allow one in global.json, then try again.";
    public const string SignInSentence = "This source needs you to sign in. Choose Sign in… to sign in through the .NET SDK in the terminal, then Try again.";
    /// <summary>How many packages one source returns for a search.</summary>
    public const int Take = 40;

    /// <summary>The command line for a search of one source. A term that starts with a hyphen would be read as an option, so the hyphens are dropped.</summary>
    public static IReadOnlyList<string> Arguments(string source, string term, bool prerelease, int take = Take, int skip = 0)
    {
        CheckSource(source);
        var args = new List<string> { "package", "search" };
        var text = term.Trim().TrimStart('-').Trim();
        if (text.Length > 0) args.Add(text);
        args.AddRange(["--source", source, "--format", "json", "--verbosity", "detailed",
            "--take", Math.Clamp(take, 1, 1000).ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--skip", Math.Max(0, skip).ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        if (prerelease) args.Add("--prerelease");
        return args;
    }

    /// <summary>The command line that lists every version of one package on one source.</summary>
    public static IReadOnlyList<string> VersionArguments(string source, string packageId, bool prerelease)
    {
        CheckSource(source);
        if (string.IsNullOrWhiteSpace(packageId) || packageId.TrimStart().StartsWith('-')) throw new ArgumentException("Enter a valid NuGet package ID.");
        List<string> args = ["package", "search", packageId.Trim(), "--exact-match", "--source", source, "--format", "json"];
        if (prerelease) args.Add("--prerelease");
        return args;
    }

    private static void CheckSource(string source)
    {
        if (string.IsNullOrWhiteSpace(source) || source.TrimStart().StartsWith('-')) throw new ArgumentException("Choose a package source.");
    }

    /// <summary>Direct for an HTTP source whose service index offers search; the SDK for a folder, a V2 feed, one that needs sign-in or does not answer.</summary>
    public static PackageFeedRoute Choose(string address, PackageFeedProbe probe)
    {
        if (!IsHttp(address)) return PackageFeedRoute.Sdk;
        return probe switch { PackageFeedProbe.NotProbed => PackageFeedRoute.Probe, PackageFeedProbe.Searchable => PackageFeedRoute.Direct, _ => PackageFeedRoute.Sdk };
    }

    public static bool IsHttp(string address) => Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    /// <summary>False only for an SDK known to be older than 8.0.200; an unknown version is tried.</summary>
    public static bool SupportsSdkSearch(string? sdkVersion) =>
        sdkVersion is null || !PackageVersions.IsExact(sdkVersion.Trim()) || PackageVersions.IsAtLeast(sdkVersion, MinimumSdk);

    /// <summary>An SDK without the command says it cannot find <c>dotnet-package</c> or does not know the word.</summary>
    public static bool IsMissingCommand(string text) =>
        text.Contains("dotnet-package", StringComparison.OrdinalIgnoreCase)
        || text.Contains("Could not execute because the specified command or file was not found", StringComparison.OrdinalIgnoreCase)
        || UnknownPackageCommandRegex().IsMatch(text);

    /// <summary>
    /// Reads the JSON of <c>dotnet package search --format json</c>: a <c>searchResult</c> per source holding <c>packages</c> and
    /// <c>problems</c>, and a <c>problems</c> list for the command. Names differ between SDK versions, so they are matched loosely and
    /// anything missing reads as empty. Null when the output holds no JSON object at all.
    /// </summary>
    public static PackageFeedSearchOutput? Parse(string output)
    {
        var start = JsonLineRegex().Match(output);
        if (!start.Success) return null;
        try
        {
            using var json = JsonDocument.Parse(output[start.Index..], new JsonDocumentOptions { AllowTrailingCommas = true });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var sources = new List<PackageFeedSourceResult>();
            if (Property(root, "searchResult", "searchResults", "results") is { ValueKind: JsonValueKind.Array } results)
                foreach (var result in results.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object))
                {
                    var packages = Property(result, "packages") is { ValueKind: JsonValueKind.Array } list
                        ? list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).Select(ReadHit).Where(hit => hit.Id.Length > 0).ToArray() : [];
                    sources.Add(new(Text(result, "sourceName", "source", "name"), packages, Problems(result)));
                }
            return new(sources, Problems(root));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The versions an exact-match search found, newest first.</summary>
    public static IReadOnlyList<string> Versions(PackageFeedSearchOutput output, string packageId, bool prerelease) =>
        PackageVersions.SortNewestFirst(output.Packages.Where(hit => hit.Id.Equals(packageId.Trim(), StringComparison.OrdinalIgnoreCase)).Select(hit => hit.Version), prerelease);

    private static PackageFeedHit ReadHit(JsonElement item)
    {
        var authors = Property(item, "authors", "owners") is { } names
            ? names.ValueKind == JsonValueKind.Array ? string.Join(", ", names.EnumerateArray().Where(name => name.ValueKind == JsonValueKind.String).Select(name => name.GetString())) : names.ValueKind == JsonValueKind.String ? names.GetString() ?? "" : ""
            : "";
        long downloads = Property(item, "totalDownloads", "downloads", "downloadCount") is { ValueKind: JsonValueKind.Number } count && count.TryGetInt64(out var number) ? number : 0;
        var url = Text(item, "projectUrl");
        return new(Text(item, "id", "packageId"), Text(item, "latestVersion", "version"), Text(item, "description", "summary"), authors, downloads, url.Length == 0 ? null : url);
    }

    private static IReadOnlyList<string> Problems(JsonElement element) => Property(element, "problems", "errors") is { ValueKind: JsonValueKind.Array } problems
        ? [.. problems.EnumerateArray().Select(problem => problem.ValueKind == JsonValueKind.String ? problem.GetString() ?? "" : Text(problem, "text", "message")).Where(text => text.Length > 0)]
        : [];

    private static JsonElement? Property(JsonElement element, params string[] names)
    {
        foreach (var property in element.EnumerateObject())
            if (names.Any(name => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return property.Value;
        return null;
    }

    private static string Text(JsonElement element, params string[] names) =>
        Property(element, names) is { ValueKind: JsonValueKind.String } value ? value.GetString()?.Trim() ?? "" : "";

    /// <summary>
    /// A sentence for a problem the SDK reported. "Unable to load the service index" says only that the request failed; it means sign-in
    /// when reading the service index directly was answered with 401 or 403 (<paramref name="sawSignInChallenge"/>).
    /// </summary>
    public static PackageFeedProblem Describe(string text, bool sawSignInChallenge = false)
    {
        var detail = text.Trim();
        bool Has(string part) => detail.Contains(part, StringComparison.OrdinalIgnoreCase);
        // The status words, not the numbers: a port or a path in the quoted address can hold 401.
        if (Has("Unauthorized") || Has("Forbidden") || Has("credential") || Has("authenticat"))
            return new(PackageFeedProblemKind.SignIn, SignInSentence, detail);
        if (Has("NuGet requires HTTPS") || Has("allowInsecureConnections"))
            return new(PackageFeedProblemKind.InsecureHttp, "NuGet refuses this source because its address uses http. Change it to https, or set allowInsecureConnections for it in nuget.config.", detail);
        if (Has("Unable to load the service index"))
            return sawSignInChallenge ? new(PackageFeedProblemKind.SignIn, SignInSentence, detail)
                : new(PackageFeedProblemKind.Unreachable, "This source could not be reached. Check its address and your connection, then try again.", detail);
        if (Has("Failed to retrieve metadata") || Has("timed out") || Has("No such host") || Has("connection"))
            return new(PackageFeedProblemKind.Unreachable, "This source did not answer the search. Try again later, or search another source.", detail);
        if (Has("could not be resolved") || Has("does not exist"))
            return new(PackageFeedProblemKind.MissingFolder, "This source's folder does not exist or cannot be opened. Check its path in Package sources.", detail);
        if (Has("Provide a valid source") || Has("is invalid"))
            return new(PackageFeedProblemKind.UnknownSource, "The SDK does not know this source here. Refresh the source list, then try again.", detail);
        return new(PackageFeedProblemKind.Other, "The search failed: " + (detail.Length > 300 ? detail[..300].TrimEnd() + "…" : detail), detail);
    }

    /// <summary>
    /// Joins the answers of several sources: one row per package ID, the highest version wins (and with it the description), and the row
    /// names every source that has the package. Rows keep the order the sources ranked them in (the best rank any source gave a package,
    /// then the order of the sources), and at most <paramref name="limit"/> are returned.
    /// </summary>
    public static IReadOnlyList<PackageFeedMerged> Merge(IEnumerable<(string Source, IReadOnlyList<PackageFeedHit> Hits)> answers, int limit = 200)
    {
        var rows = new Dictionary<string, (PackageFeedHit Best, List<string> Sources, HashSet<string> Versions, int Rank, int Order, long Downloads)>(StringComparer.OrdinalIgnoreCase);
        var order = 0;
        foreach (var (source, hits) in answers)
        {
            for (var rank = 0; rank < hits.Count; rank++)
            {
                var hit = hits[rank];
                if (hit.Id.Length == 0) continue;
                if (!rows.TryGetValue(hit.Id, out var row))
                {
                    row = (hit, [], new(StringComparer.OrdinalIgnoreCase), rank, order++, 0);
                }
                else
                {
                    if (PackageVersions.Compare(hit.Version, row.Best.Version) > 0)
                        row.Best = hit with { Id = row.Best.Id, Description = hit.Description.Length > 0 ? hit.Description : row.Best.Description, Authors = hit.Authors.Length > 0 ? hit.Authors : row.Best.Authors };
                    row.Rank = Math.Min(row.Rank, rank);
                }
                if (!row.Sources.Contains(source, StringComparer.OrdinalIgnoreCase)) row.Sources.Add(source);
                row.Versions.Add(hit.Version);
                foreach (var version in hit.Versions ?? []) row.Versions.Add(version);
                row.Downloads = Math.Max(row.Downloads, hit.Downloads);
                rows[hit.Id] = row;
            }
        }
        return [.. rows.Values.OrderBy(row => row.Rank).ThenBy(row => row.Order).Take(Math.Max(0, limit))
            .Select(row => new PackageFeedMerged(row.Best with { Downloads = row.Downloads }, row.Sources, PackageVersions.SortNewestFirst(row.Versions, includePrerelease: true)))];
    }

    [GeneratedRegex(@"^\s*\{", RegexOptions.Multiline)]
    private static partial Regex JsonLineRegex();

    [GeneratedRegex(@"(Unrecognized command or argument|is not a valid command|Unknown command)\W+'?package'?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnknownPackageCommandRegex();
}

/// <summary>One package across several sources: the best hit, the sources that have it (in the order they were searched) and every version seen, newest first.</summary>
public sealed record PackageFeedMerged(PackageFeedHit Hit, IReadOnlyList<string> Sources, IReadOnlyList<string> Versions)
{
    public string SourcesText => Sources.Count == 0 ? "" : "From " + string.Join(", ", Sources);
}
