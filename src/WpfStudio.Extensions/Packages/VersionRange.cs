namespace WpfStudio.Extensions.Packages;

/// <summary>
/// A range of versions as manifests write it: <c>[17.0,18.0)</c>, <c>[17.0,)</c> or a single version.
/// </summary>
/// <param name="Lowest">The lowest version, or null when there is none.</param>
/// <param name="IsLowestIncluded">Whether the lowest version itself belongs to the range.</param>
/// <param name="Highest">The highest version, or null when there is none.</param>
/// <param name="IsHighestIncluded">Whether the highest version itself belongs to the range.</param>
public sealed record VersionRange(Version? Lowest, bool IsLowestIncluded, Version? Highest, bool IsHighestIncluded)
{
    /// <summary>
    /// The range that holds every version.
    /// </summary>
    public static VersionRange All { get; } = new(null, false, null, false);

    /// <summary>
    /// Reads a range. What can't be read counts as <see cref="All"/>, because a manifest's mistake is no reason to refuse it.
    /// </summary>
    public static VersionRange Parse(string? text)
    {
        var value = text?.Trim() ?? "";
        if (value.Length == 0)
        {
            return All;
        }

        if (value[0] is not ('[' or '('))
        {
            return ReadVersion(value) is { } only ? new VersionRange(only, true, only, true) : All;
        }

        var isClosed = value.EndsWith(']');
        var bounds = value.Trim('[', '(', ']', ')').Split(',');
        var lowest = ReadVersion(bounds.First());
        var highest = bounds.Length > 1 ? ReadVersion(bounds.Last()) : lowest;

        return new VersionRange(lowest, value[0] == '[', highest, isClosed);
    }

    /// <summary>
    /// Whether the range holds this version.
    /// </summary>
    public bool Contains(Version version)
    {
        if (Lowest is not null && (version < Lowest || (version == Lowest && !IsLowestIncluded)))
        {
            return false;
        }

        return Highest is null || version < Highest || (version == Highest && IsHighestIncluded);
    }

    /// <summary>
    /// Whether the range starts at or below this version. Visual Studio 2026 looks only at this side, so that extensions for
    /// Visual Studio 2022 install unchanged.
    /// </summary>
    public bool StartsBy(Version version) =>
        Lowest is null || Lowest < version || (Lowest == version && IsLowestIncluded);

    /// <inheritdoc/>
    public override string ToString() =>
        $"{(IsLowestIncluded ? '[' : '(')}{Lowest},{Highest}{(IsHighestIncluded ? ']' : ')')}";

    private static Version? ReadVersion(string text)
    {
        var trimmed = text.Trim();
        var complete = trimmed.Contains('.') ? trimmed : trimmed + ".0";

        return Version.TryParse(complete, out var version) ? version : null;
    }
}
