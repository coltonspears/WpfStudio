using System.Globalization;
using System.Text.Json;

namespace WpfStudio.Api.Export;

/// <summary>
/// Whether a JSON body can be written into a snippet as the language's own values and still go out as the same data.
/// A body that cannot is put into the snippet as its text, which is what WpfStudio sends.
/// </summary>
internal static class JsonAsCode
{
    /// <param name="value">The body, or a part of it.</param>
    /// <param name="integersAreExact">Python keeps a whole number of any size. JavaScript holds every number as a double.</param>
    /// <param name="specialName">A property name that the language's literal does not treat as data, such as JavaScript's <c>__proto__</c>.</param>
    public static bool Survives(JsonElement value, bool integersAreExact, string? specialName = null)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in value.EnumerateObject())
                {
                    // An object or dict holds one value per name: a name written twice would keep only its last value.
                    if (!names.Add(property.Name) || property.Name == specialName) return false;
                    if (!Survives(property.Value, integersAreExact, specialName)) return false;
                }
                return true;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                    if (!Survives(item, integersAreExact, specialName)) return false;
                return true;
            case JsonValueKind.Number:
                var text = value.GetRawText();
                if (integersAreExact && !text.AsSpan().ContainsAny('.', 'e', 'E')) return true;
                // Both languages write a double back as its shortest text. The number survives when that is still the same number.
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
                    && Digits(text) is { } written && written == Digits(number.ToString("R", CultureInfo.InvariantCulture));
            default:
                return true;
        }
    }

    /// <summary>
    /// A number's digits without the zeros at either end, and the power of ten of its last digit: 1500, 1.5e3 and
    /// 15E+2 are all ("15", 2). Null for text that is not a number, or whose exponent is beyond counting.
    /// </summary>
    private static (string Digits, int Exponent)? Digits(string text)
    {
        var span = text.AsSpan().TrimStart('-');
        var exponent = 0;
        if (span.IndexOfAny('e', 'E') is >= 0 and var mark)
        {
            if (!int.TryParse(span[(mark + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent)) return null;
            span = span[..mark];
        }
        var point = span.IndexOf('.');
        var digits = point < 0 ? span.ToString() : string.Concat(span[..point], span[(point + 1)..]);
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit)) return null;
        if (point >= 0) exponent -= span.Length - point - 1;
        var kept = digits.TrimEnd('0');
        exponent += digits.Length - kept.Length;
        kept = kept.TrimStart('0');
        return kept.Length == 0 ? ("", 0) : (kept, exponent);
    }
}
