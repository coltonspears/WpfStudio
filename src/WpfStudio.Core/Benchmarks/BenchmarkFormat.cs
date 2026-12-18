using System.Globalization;

namespace WpfStudio.Core.Benchmarks;

/// <summary>
/// Numbers written the way BenchmarkDotNet's summary tables write them: times in the largest of ns, μs, ms and s that keeps the value
/// at 1 or more, with about four significant digits; sizes in B, KB, MB and GB of 1,024; garbage collections per 1,000 operations with
/// four decimals; a ratio with two. No allocation and no collection are written "-", as there. Unknown values are empty.
/// Always in the invariant culture, so a table pasted into a pull request reads the same everywhere.
/// </summary>
public static class BenchmarkFormat
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Time(double? nanoseconds)
    {
        if (nanoseconds is not { } value || !double.IsFinite(value)) return "";
        var (scaled, unit) = Math.Abs(value) switch
        {
            < 1_000 => (value, "ns"),
            < 1_000_000 => (value / 1_000, "\u03BCs"),
            < 1_000_000_000 => (value / 1_000_000, "ms"),
            _ => (value / 1_000_000_000, "s"),
        };
        return Significant(scaled) + " " + unit;
    }

    public static string Size(double? bytes)
    {
        if (bytes is not { } value || !double.IsFinite(value)) return "";
        if (value == 0) return "-";
        var magnitude = Math.Abs(value);
        return magnitude < 1024 ? value.ToString("N0", Invariant) + " B"
            : magnitude < 1024 * 1024 ? (value / 1024).ToString("N2", Invariant) + " KB"
            : magnitude < 1024d * 1024 * 1024 ? (value / (1024 * 1024)).ToString("N2", Invariant) + " MB"
            : (value / (1024d * 1024 * 1024)).ToString("N2", Invariant) + " GB";
    }

    /// <summary>Collections per 1,000 operations.</summary>
    public static string Collections(double? perThousand) => perThousand is not { } value || !double.IsFinite(value) ? "" : value == 0 ? "-" : value.ToString("0.0000", Invariant);

    public static string Ratio(double? ratio) => ratio is { } value && double.IsFinite(value) ? value.ToString("0.00", Invariant) : "";

    /// <summary>A relative change, signed, with one decimal: "+12.5%", "-3.0%".</summary>
    public static string Percent(double? fraction) => fraction is { } value && double.IsFinite(value)
        ? (value > 0 ? "+" : value < 0 ? "-" : "") + Math.Abs(value * 100).ToString("0.0", Invariant) + "%"
        : "";

    /// <summary>A change in bytes, signed and in the unit <see cref="Size"/> would choose.</summary>
    public static string SizeChange(double? bytes) => bytes is { } value && double.IsFinite(value) && value != 0 ? (value > 0 ? "+" : "-") + Size(Math.Abs(value)) : "";

    private static string Significant(double value)
    {
        var magnitude = Math.Abs(value);
        var decimals = magnitude < 1 ? 4 : magnitude < 10 ? 3 : magnitude < 100 ? 2 : magnitude < 1000 ? 1 : 0;
        return value.ToString("N" + decimals.ToString(Invariant), Invariant);
    }
}
