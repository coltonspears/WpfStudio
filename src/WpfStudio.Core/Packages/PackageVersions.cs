using System.Numerics;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Packages;

/// <summary>
/// NuGet's reading of SemVer 2.0: one to four numeric parts (1.0 equals 1.0.0.0), then an optional prerelease label whose dot-separated
/// parts compare numerically when both are numbers and case-insensitively otherwise, with numbers before words and a release after every
/// prerelease of it. Build metadata after '+' never changes the order. Written here because no project the IDE ships references
/// NuGet.Versioning, and a package of its own for one comparison is not worth it.
/// </summary>
public static partial class PackageVersions
{
    /// <summary>Orders version text oldest first. Text that is not an exact version sorts before every version, by ordinal text.</summary>
    public static IComparer<string> Comparer { get; } = Comparer<string>.Create(Compare);

    /// <summary>An exact version such as 8.4.2 or 9.0.0-preview.1, as opposed to a range ([1.0,2.0)), a float (1.*) or a property ($(V)).</summary>
    public static bool IsExact(string? version) => version is not null && ExactRegex().IsMatch(version);

    public static bool IsPrerelease(string version) => IsExact(version) && version.Split('+')[0].Contains('-', StringComparison.Ordinal);

    /// <summary>Negative when <paramref name="x"/> is older than <paramref name="y"/>, zero when NuGet treats them as the same version.</summary>
    public static int Compare(string? x, string? y)
    {
        bool exactX = IsExact(x), exactY = IsExact(y);
        if (!exactX || !exactY) return exactX ? 1 : exactY ? -1 : string.CompareOrdinal(x, y);
        var left = x!.Split('+')[0].Split('-', 2);
        var right = y!.Split('+')[0].Split('-', 2);
        var a = left[0].Split('.');
        var b = right[0].Split('.');
        for (var i = 0; i < 4; i++)
        {
            var value = Part(a, i).CompareTo(Part(b, i));
            if (value != 0) return value;
        }
        // A release is newer than any of its prereleases.
        if (left.Length != right.Length) return left.Length == 1 ? 1 : -1;
        if (left.Length == 1) return 0;
        a = left[1].Split('.');
        b = right[1].Split('.');
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var numericA = BigInteger.TryParse(a[i], out var numberA);
            var numericB = BigInteger.TryParse(b[i], out var numberB);
            var value = numericA && numericB ? numberA.CompareTo(numberB) : numericA != numericB ? numericA ? -1 : 1 : StringComparer.OrdinalIgnoreCase.Compare(a[i], b[i]);
            if (value != 0) return value;
        }
        return a.Length.CompareTo(b.Length);
    }

    public static bool AreEqual(string? x, string? y) => Compare(x, y) == 0;

    /// <summary>The newest exact version, or null when there is none.</summary>
    public static string? Newest(IEnumerable<string?> versions) => versions.Where(IsExact).Select(version => version!).Max(Comparer);

    /// <summary>Exact versions newest first, without duplicates; prereleases only when asked for.</summary>
    public static IReadOnlyList<string> SortNewestFirst(IEnumerable<string> versions, bool includePrerelease) => versions
        .Where(version => IsExact(version) && (includePrerelease || !IsPrerelease(version)))
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(version => version, Comparer).ToArray();

    /// <summary>The SDK version text of <c>dotnet --version</c> (10.0.405, 7.0.100-rc.1...), compared as a version; false when unreadable.</summary>
    public static bool IsAtLeast(string? sdkVersion, string minimum) => IsExact(sdkVersion?.Trim()) && Compare(sdkVersion!.Trim(), minimum) >= 0;

    private static BigInteger Part(string[] parts, int index) => index < parts.Length ? BigInteger.Parse(parts[index], System.Globalization.CultureInfo.InvariantCulture) : BigInteger.Zero;

    [GeneratedRegex(@"^\d+(?:\.\d+){0,3}(?:-[A-Za-z0-9]+(?:[.-][A-Za-z0-9]+)*)?(?:\+[A-Za-z0-9.-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex ExactRegex();
}
