namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Reads flags that older interfaces pass as plain numbers.
/// </summary>
internal static class FlagsEx
{
    /// <summary>
    /// Whether a number contains a flag.
    /// </summary>
    /// <param name="value">The number.</param>
    /// <param name="flag">The flag.</param>
    /// <returns>True when every bit of the flag is set.</returns>
    public static bool HasFlag(this uint value, Enum flag)
    {
        var bits = unchecked((uint)Convert.ToInt64(flag, System.Globalization.CultureInfo.InvariantCulture));

        return bits != 0 && (value & bits) == bits;
    }
}
