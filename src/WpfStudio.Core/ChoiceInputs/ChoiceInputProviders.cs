using System.Diagnostics.Tracing;
using System.Globalization;
using WpfStudio.Core.Inputs;

namespace WpfStudio.Core.ChoiceInputs;

/// <summary>
/// The performance profiler's "More providers" text checked as it is typed, entry by entry, with the rules the recorder
/// reads <c>Name[:Keywords[:Level[:key=value]]]</c> by, so a mistake is said beside the box rather than when recording starts.
/// </summary>
public static class ChoiceInputProviders
{
    /// <summary>What the recorder would refuse in the first entry it cannot read, as a sentence; null when every entry reads.</summary>
    public static string? Problem(string? text)
    {
        foreach (var entry in EventProviderChoices.Entries(text))
        {
            var parts = entry.Split(':', 4);
            var name = parts[0].Trim();
            if (name.Length == 0) return $"“{entry}” has no provider name before its first colon.";
            if (name.Contains('=', StringComparison.Ordinal))
                return $"“{name}” is not a provider name. Each entry is Name:Keywords:Level:key=value, and a comma, space or ; starts the next entry, so one argument fits per entry.";
            if (parts.Length > 1 && parts[1].Trim() is { Length: > 0 } flags)
            {
                var hex = flags.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? flags[2..] : flags;
                if (!ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
                    return $"“{flags}” in {name} is not a keyword mask. Write hexadecimal, such as 0x4, or leave it empty for every keyword.";
            }
            if (parts.Length > 2 && parts[2].Trim() is { Length: > 0 } level && !IsLevel(level))
                return $"“{level}” in {name} is not a level. Use 0 to 5, or LogAlways, Critical, Error, Warning, Informational or Verbose.";
            if (parts.Length > 3 && parts[3].Trim() is { Length: > 0 } argument && argument.IndexOf('=', StringComparison.Ordinal) <= 0)
                return $"“{argument}” in {name} is not key=value.";
        }
        return null;
    }

    private static bool IsLevel(string text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number is >= 0 and <= 5
        : !char.IsAsciiDigit(text[0]) && text[0] is not ('-' or '+') && Enum.TryParse<EventLevel>(text, ignoreCase: true, out _);
}
