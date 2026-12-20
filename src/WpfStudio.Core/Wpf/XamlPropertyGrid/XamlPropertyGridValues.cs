using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Wpf.XamlPropertyGrid;

/// <summary>A resource a value can refer to: <c>{StaticResource Key}</c> or <c>{DynamicResource Key}</c>.</summary>
public sealed record XamlPropertyGridResourceReference(string Key, bool IsDynamic)
{
    public string Markup => "{" + (IsDynamic ? "DynamicResource " : "StaticResource ") + Key + "}";
}

/// <summary>
/// Reading, checking and writing the values the typed editors offer, in the exact text XAML reads. Numbers use the invariant culture
/// whatever the machine's, since XAML does; each check returns the text to write or the reason it is refused.
/// </summary>
public static class XamlPropertyGridValues
{
    /// <summary>A markup extension such as <c>{Binding …}</c>; <c>{}</c> starts an escaped literal instead.</summary>
    public static bool IsMarkup(string? value) => value is not null && value.TrimStart().StartsWith('{') && !value.TrimStart().StartsWith("{}", StringComparison.Ordinal);

    public static bool TryNumber(string input, bool allowsAuto, out string value, out string? error)
    {
        value = "";
        error = null;
        var text = input.Trim();
        if (allowsAuto && text.Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            value = "Auto";
            return true;
        }
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
        {
            error = allowsAuto ? "Type a number such as 12 or 0.5, or Auto." : "Type a number such as 12 or 0.5.";
            return false;
        }
        value = Format(number);
        return true;
    }

    public static bool TryInteger(string input, int minimum, int maximum, out string value, out string? error)
    {
        value = "";
        error = null;
        if (!int.TryParse(input.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            error = $"Type a whole number from {minimum} to {maximum}.";
            return false;
        }
        if (number < minimum || number > maximum)
        {
            error = $"Use a whole number from {minimum} to {maximum}.";
            return false;
        }
        value = number.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>The left, top, right and bottom of a thickness written as one, two or four numbers, separated by commas or spaces.</summary>
    public static double[]? ParseThickness(string? text)
    {
        var parts = Numbers(text);
        return parts?.Length switch
        {
            1 => [parts[0], parts[0], parts[0], parts[0]],
            2 => [parts[0], parts[1], parts[0], parts[1]],
            4 => parts,
            _ => null,
        };
    }

    /// <summary>The shortest text that reads back as these four sides: "4", "4,2" or "1,2,3,4".</summary>
    public static string FormatThickness(double left, double top, double right, double bottom)
    {
        if (left == top && top == right && right == bottom) return Format(left);
        if (left == right && top == bottom) return Format(left) + "," + Format(top);
        return string.Join(",", Format(left), Format(top), Format(right), Format(bottom));
    }

    /// <summary>Top-left, top-right, bottom-right and bottom-left of a corner radius written as one or four numbers.</summary>
    public static double[]? ParseCornerRadius(string? text)
    {
        var parts = Numbers(text);
        return parts?.Length switch { 1 => [parts[0], parts[0], parts[0], parts[0]], 4 => parts, _ => null };
    }

    public static string FormatCornerRadius(double topLeft, double topRight, double bottomRight, double bottomLeft)
        => topLeft == topRight && topRight == bottomRight && bottomRight == bottomLeft ? Format(topLeft)
            : string.Join(",", Format(topLeft), Format(topRight), Format(bottomRight), Format(bottomLeft));

    /// <summary>
    /// A colour as a brush or colour attribute takes it: a hex value of 3, 4, 6 or 8 digits after '#', or a name from <c>Colors</c>
    /// (written with the name's own capitals).
    /// </summary>
    public static bool TryColor(string input, out string value, out string? error)
    {
        value = "";
        error = null;
        var text = input.Trim();
        if (text.StartsWith('#'))
        {
            var digits = text[1..];
            if (digits.Length is 3 or 4 or 6 or 8 && digits.All(Uri.IsHexDigit))
            {
                value = "#" + digits.ToUpperInvariant();
                return true;
            }
        }
        else if (PropertyValueChoices.ColorNames.FirstOrDefault(name => name.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } name)
        {
            value = name;
            return true;
        }
        error = "Type a colour as #RRGGBB, #AARRGGBB or a name such as Red.";
        return false;
    }

    /// <summary>The 32-bit ARGB a hex colour means, for a swatch; null for a name or anything else.</summary>
    public static uint? HexArgb(string? value)
    {
        if (value is null || !value.StartsWith('#')) return null;
        var digits = value[1..];
        if (!digits.All(Uri.IsHexDigit)) return null;
        string Doubled(string part) => string.Concat(part.Select(c => new string(c, 2)));
        var full = digits.Length switch { 3 => "FF" + Doubled(digits), 4 => Doubled(digits), 6 => "FF" + digits, 8 => digits, _ => null };
        return full is null ? null : uint.Parse(full, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    /// <summary><c>{StaticResource Key}</c>, <c>{DynamicResource Key}</c> or the same with <c>ResourceKey=</c>; null for anything else.</summary>
    public static XamlPropertyGridResourceReference? ResourceReference(string? value)
    {
        if (value is null) return null;
        var text = value.Trim();
        if (!text.StartsWith('{') || !text.EndsWith('}')) return null;
        var inner = text[1..^1].Trim();
        bool dynamic;
        if (inner.StartsWith("StaticResource ", StringComparison.Ordinal)) dynamic = false;
        else if (inner.StartsWith("DynamicResource ", StringComparison.Ordinal)) dynamic = true;
        else return null;
        var key = inner[(inner.IndexOf(' ') + 1)..].Trim();
        if (key.StartsWith("ResourceKey", StringComparison.Ordinal) && key.IndexOf('=') is var equals and > 0 && key[11..equals].Trim().Length == 0) key = key[(equals + 1)..].Trim();
        return key.Length == 0 || key.Any(c => char.IsWhiteSpace(c) || c is '{' or '}' or ',' or '=') ? null : new(key, dynamic);
    }

    /// <summary>The value as attribute text between <paramref name="quote"/> characters: markup characters and line breaks become entities.</summary>
    public static string Escape(string value, char quote)
    {
        var result = new StringBuilder(value.Length);
        foreach (var c in value)
            result.Append(c switch
            {
                '&' => "&amp;", '<' => "&lt;", '\r' => "&#xD;", '\n' => "&#xA;", '\t' => "&#x9;",
                '"' when quote == '"' => "&quot;", '\'' when quote == '\'' => "&apos;", _ => c.ToString(),
            });
        return result.ToString();
    }

    /// <summary>The shortest invariant text that reads back as <paramref name="value"/>.</summary>
    public static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static double[]? Numbers(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || IsMarkup(text)) return null;
        var parts = text.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var numbers = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]) || !double.IsFinite(numbers[i])) return null;
        return numbers;
    }
}
