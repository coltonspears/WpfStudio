using System.Globalization;
using System.Text;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// Writes equal XAML values the same way, so that <c>#abc</c>, <c>#FFAABBCC</c> and a named colour of that value, or <c>8</c>,
/// <c>8,8</c> and <c>8 8 8 8</c>, fall into one group. It reads text only; a value it cannot read the way WPF would is not normalised
/// (null), and so never grouped with anything.
/// </summary>
public static class XamlValueNormalizer
{
    /// <summary>What a property takes, as far as grouping and the resource it can use go.</summary>
    public enum ValueType { None, Brush, Color, Thickness, CornerRadius, Double, FontFamily, Duration }

    /// <summary>The usual WPF properties whose values are worth sharing, with the kind they are reported as.</summary>
    private static readonly Dictionary<string, (ValueType Type, string Kind)> Properties = new(StringComparer.Ordinal)
    {
        ["Background"] = (ValueType.Brush, XamlRepeatedValueKinds.Color), ["Foreground"] = (ValueType.Brush, XamlRepeatedValueKinds.Color),
        ["BorderBrush"] = (ValueType.Brush, XamlRepeatedValueKinds.Color), ["Fill"] = (ValueType.Brush, XamlRepeatedValueKinds.Color),
        ["Stroke"] = (ValueType.Brush, XamlRepeatedValueKinds.Color), ["CaretBrush"] = (ValueType.Brush, XamlRepeatedValueKinds.Color),
        ["SelectionBrush"] = (ValueType.Brush, XamlRepeatedValueKinds.Color), ["Color"] = (ValueType.Color, XamlRepeatedValueKinds.Color),
        ["Margin"] = (ValueType.Thickness, XamlRepeatedValueKinds.Thickness), ["Padding"] = (ValueType.Thickness, XamlRepeatedValueKinds.Thickness),
        ["BorderThickness"] = (ValueType.Thickness, XamlRepeatedValueKinds.Thickness),
        ["CornerRadius"] = (ValueType.CornerRadius, XamlRepeatedValueKinds.CornerRadius),
        ["FontSize"] = (ValueType.Double, XamlRepeatedValueKinds.FontSize), ["FontFamily"] = (ValueType.FontFamily, XamlRepeatedValueKinds.FontFamily),
        ["Duration"] = (ValueType.Duration, XamlRepeatedValueKinds.Duration),
        ["Width"] = (ValueType.Double, XamlRepeatedValueKinds.Size), ["Height"] = (ValueType.Double, XamlRepeatedValueKinds.Size),
        ["MinWidth"] = (ValueType.Double, XamlRepeatedValueKinds.Size), ["MinHeight"] = (ValueType.Double, XamlRepeatedValueKinds.Size),
        ["MaxWidth"] = (ValueType.Double, XamlRepeatedValueKinds.Size), ["MaxHeight"] = (ValueType.Double, XamlRepeatedValueKinds.Size),
    };

    /// <summary>The type and report kind of a property by its name, or None for a property this search does not look at.</summary>
    public static (ValueType Type, string Kind) PropertyKind(string property) =>
        Properties.TryGetValue(property, out var kind) ? kind : (ValueType.None, "");

    /// <summary>The resource type a value of <paramref name="type"/> is compared with: a brush and a colour compare as colours.</summary>
    public static ValueType Comparable(ValueType type) => type == ValueType.Brush ? ValueType.Color : type;

    /// <summary>
    /// The normal form of <paramref name="text"/> for a property of <paramref name="type"/>, or null when it is not a literal of that
    /// type. Colours become <c>#AARRGGBB</c>; thicknesses four numbers; corner radii four numbers; numbers the shortest round-trip
    /// spelling; font families their names without case; durations <c>hh:mm:ss.fffffff</c>.
    /// </summary>
    public static string? Normalize(ValueType type, string? text)
    {
        if (text is null) return null;
        var value = text.Trim();
        if (value.Length == 0 || value.StartsWith('{')) return null;
        return type switch
        {
            ValueType.Brush or ValueType.Color => Color(value),
            ValueType.Thickness => Numbers(value, [1, 2, 4]) is { } thickness ? Join(thickness.Length switch
            {
                1 => [thickness[0], thickness[0], thickness[0], thickness[0]],
                2 => [thickness[0], thickness[1], thickness[0], thickness[1]],
                _ => thickness
            }) : null,
            ValueType.CornerRadius => Numbers(value, [1, 4]) is { } radius ? Join(radius.Length == 1 ? [radius[0], radius[0], radius[0], radius[0]] : radius) : null,
            ValueType.Double => Number(value) is { } number && double.IsFinite(number) ? Format(number) : null,
            ValueType.FontFamily => FontFamily(value),
            ValueType.Duration => Duration(value),
            _ => null
        };
    }

    /// <summary>Whether a normalised value is one nobody shares as a resource: zero, or a fully transparent colour.</summary>
    public static bool IsTrivial(ValueType type, string normalized) => type switch
    {
        ValueType.Brush or ValueType.Color => normalized.StartsWith("#00", StringComparison.Ordinal),
        ValueType.Thickness or ValueType.CornerRadius => normalized == "0,0,0,0",
        ValueType.Double => normalized == "0",
        ValueType.Duration => normalized == "00:00:00",
        _ => false
    };

    /// <summary>
    /// How a group shows its value: a colour as <c>#RRGGBB</c> when opaque, a thickness or radius in its shortest spelling, a duration
    /// in seconds or milliseconds. <paramref name="sample"/> is one spelling from the file, shown for font families.
    /// </summary>
    public static string Display(ValueType type, string normalized, string sample) => type switch
    {
        ValueType.Brush or ValueType.Color => normalized.StartsWith("#FF", StringComparison.Ordinal) ? "#" + normalized[3..] : normalized,
        ValueType.Thickness or ValueType.CornerRadius => Shortest(normalized),
        ValueType.FontFamily => sample.Trim(),
        ValueType.Duration => TimeSpan.TryParse(normalized, CultureInfo.InvariantCulture, out var span)
            ? span.TotalSeconds >= 1 ? Format(span.TotalSeconds) + " s" : Format(span.TotalMilliseconds) + " ms" : normalized,
        _ => normalized
    };

    /// <summary>
    /// A resource key made from the property and the value, such as <c>Background2D2D30Brush</c>, <c>Margin8_4</c>, <c>FontSize13</c>
    /// or <c>Duration200ms</c>. It holds only what a key may: letters, digits, '_', '.' and '-'.
    /// </summary>
    public static string SuggestKey(string kind, ValueType type, string property, string normalized, string sample)
    {
        string value = Display(type, normalized, sample);
        string Clean(string text) => new([.. text.Where(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '-')]);
        var key = kind switch
        {
            XamlRepeatedValueKinds.Color => (IsNamedColor(sample) ? Clean(Capitalize(sample.Trim())) : property + Clean(value))
                + (type == ValueType.Color ? "Color" : "Brush"),
            XamlRepeatedValueKinds.Thickness or XamlRepeatedValueKinds.CornerRadius => property + Clean(value.Replace(',', '_')),
            XamlRepeatedValueKinds.FontFamily => Clean(value.Split(',')[0]) is { Length: > 0 } family ? family + "Font" : "FontFamily",
            XamlRepeatedValueKinds.Duration => "Duration" + Clean(value),
            _ => property + Clean(value)
        };
        return key.Length > 0 && (char.IsLetter(key[0]) || key[0] == '_') ? key : "Value" + key;
    }

    // ------------------------------------------------------------------ Colours

    private static string? Color(string value)
    {
        if (value.StartsWith('#'))
        {
            var hex = value[1..];
            if (!hex.All(char.IsAsciiHexDigit)) return null;
            hex = hex.ToUpperInvariant();
            return hex.Length switch
            {
                3 => "#FF" + Twice(hex),
                4 => "#" + Twice(hex),
                6 => "#FF" + hex,
                8 => "#" + hex,
                _ => null
            };
        }
        if (!value.All(char.IsAsciiLetter) || !IsNamedColor(value)) return null;
        var known = System.Drawing.Color.FromName(value);
        return $"#{known.A:X2}{known.R:X2}{known.G:X2}{known.B:X2}";
    }

    private static string Twice(string hex)
    {
        var builder = new StringBuilder(hex.Length * 2);
        foreach (var c in hex) builder.Append(c).Append(c);
        return builder.ToString();
    }

    /// <summary>WPF's named colours are the web colours and Transparent; the system colours of Windows Forms are not among them.</summary>
    public static bool IsNamedColor(string name) => name.Trim() is { Length: > 0 } trimmed && trimmed.All(char.IsAsciiLetter)
        && System.Drawing.Color.FromName(trimmed) is { IsKnownColor: true, IsSystemColor: false };

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // ------------------------------------------------------------------ Numbers

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>The numbers of a list separated by commas or spaces, when it has one of the allowed lengths.</summary>
    private static double[]? Numbers(string value, int[] lengths)
    {
        var parts = value.Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (!lengths.Contains(parts.Length)) return null;
        var numbers = new double[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (Number(parts[i]) is not { } number || !double.IsFinite(number)) return null;
            numbers[i] = number;
        }
        return numbers;
    }

    private static string Format(double number) => (number == 0 ? 0 : number).ToString("R", CultureInfo.InvariantCulture);
    private static string Join(double[] numbers) => string.Join(",", numbers.Select(Format));

    /// <summary>Four numbers in their shortest spelling: one when all are equal, two when the sides pair up.</summary>
    private static string Shortest(string normalized)
    {
        var parts = normalized.Split(',');
        if (parts.Length != 4) return normalized;
        if (parts.All(part => part == parts[0])) return parts[0];
        return parts[0] == parts[2] && parts[1] == parts[3] ? parts[0] + "," + parts[1] : normalized;
    }

    // ------------------------------------------------------------------ Fonts and durations

    /// <summary>Family names compare without case; a fallback list keeps its order.</summary>
    private static string? FontFamily(string value)
    {
        var names = value.Split(',').Select(name => string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries))).ToArray();
        if (names.Any(name => name.Length == 0)) return null;
        return string.Join(", ", names).ToLowerInvariant();
    }

    /// <summary>A duration as WPF reads it (a TimeSpan; "Automatic" and "Forever" are not literals worth sharing).</summary>
    private static string? Duration(string value)
    {
        if (value is "Automatic" or "Forever" || !value.Contains(':')) return null;
        return TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var span) && span >= TimeSpan.Zero ? span.ToString("c", CultureInfo.InvariantCulture) : null;
    }
}
