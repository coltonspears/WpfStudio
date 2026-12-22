using System.Globalization;

namespace WpfStudio.Core.Accessibility;

/// <summary>An sRGB colour with its alpha, as XAML writes one.</summary>
public readonly record struct XamlColor(byte A, byte R, byte G, byte B)
{
    public bool IsOpaque => A == 255;
    public override string ToString() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}

/// <summary>
/// The contrast ratio of WCAG 2: how far apart two colours are in relative luminance, from 1:1 (the same) to 21:1 (black on
/// white). Text needs 4.5:1, large text 3:1. WPF measures fonts in device-independent pixels, where WCAG's 18 point is 24 and
/// its 14 point bold is 18.66.
/// </summary>
public static class WcagContrast
{
    public const double TextMinimum = 4.5, LargeTextMinimum = 3.0;

    public static double RelativeLuminance(XamlColor color) => 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

    public static double Ratio(XamlColor first, XamlColor second)
    {
        double a = RelativeLuminance(first), b = RelativeLuminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    public static bool IsLargeText(double fontSize, bool bold) => fontSize >= 24 || bold && fontSize >= 18.66;

    public static double Minimum(double fontSize, bool bold) => IsLargeText(fontSize, bold) ? LargeTextMinimum : TextMinimum;

    /// <summary>The ratio as people write it, cut to two decimals rather than rounded, so 4.499 never reads as the 4.5 it misses.</summary>
    public static string Format(double ratio) => (Math.Floor(ratio * 100) / 100).ToString("0.##", CultureInfo.InvariantCulture) + ":1";

    /// <summary>
    /// Reads a colour as a XAML attribute writes it: #RGB, #ARGB, #RRGGBB, #AARRGGBB, or one of the named colours of
    /// System.Windows.Media.Colors. Anything else (sc#, a markup extension) is not a known colour.
    /// </summary>
    public static bool TryParse(string? value, out XamlColor color)
    {
        color = default;
        if (value is null) return false;
        var text = value.Trim();
        if (text.Length == 0) return false;
        if (text[0] != '#') return Named.TryGetValue(text, out color);
        var hex = text.AsSpan(1);
        foreach (var c in hex) if (!char.IsAsciiHexDigit(c)) return false;
        static byte Pair(ReadOnlySpan<char> digits) => byte.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        static byte Single(char digit)
        {
            var v = byte.Parse(digit.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return (byte)(v * 17);
        }
        switch (hex.Length)
        {
            case 3:
                color = new(255, Single(hex[0]), Single(hex[1]), Single(hex[2]));
                return true;
            case 4:
                color = new(Single(hex[0]), Single(hex[1]), Single(hex[2]), Single(hex[3]));
                return true;
            case 6:
                color = new(255, Pair(hex[..2]), Pair(hex[2..4]), Pair(hex[4..6]));
                return true;
            case 8:
                color = new(Pair(hex[..2]), Pair(hex[2..4]), Pair(hex[4..6]), Pair(hex[6..8]));
                return true;
            default:
                return false;
        }
    }

    private static double Linear(byte channel)
    {
        double value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static readonly Dictionary<string, XamlColor> Named = CreateNamed();

    private static Dictionary<string, XamlColor> CreateNamed()
    {
        const string table = "AliceBlue F0F8FF AntiqueWhite FAEBD7 Aqua 00FFFF Aquamarine 7FFFD4 Azure F0FFFF Beige F5F5DC Bisque FFE4C4 Black 000000 "
            + "BlanchedAlmond FFEBCD Blue 0000FF BlueViolet 8A2BE2 Brown A52A2A BurlyWood DEB887 CadetBlue 5F9EA0 Chartreuse 7FFF00 Chocolate D2691E "
            + "Coral FF7F50 CornflowerBlue 6495ED Cornsilk FFF8DC Crimson DC143C Cyan 00FFFF DarkBlue 00008B DarkCyan 008B8B DarkGoldenrod B8860B "
            + "DarkGray A9A9A9 DarkGreen 006400 DarkKhaki BDB76B DarkMagenta 8B008B DarkOliveGreen 556B2F DarkOrange FF8C00 DarkOrchid 9932CC DarkRed 8B0000 "
            + "DarkSalmon E9967A DarkSeaGreen 8FBC8F DarkSlateBlue 483D8B DarkSlateGray 2F4F4F DarkTurquoise 00CED1 DarkViolet 9400D3 DeepPink FF1493 "
            + "DeepSkyBlue 00BFFF DimGray 696969 DodgerBlue 1E90FF Firebrick B22222 FloralWhite FFFAF0 ForestGreen 228B22 Fuchsia FF00FF Gainsboro DCDCDC "
            + "GhostWhite F8F8FF Gold FFD700 Goldenrod DAA520 Gray 808080 Green 008000 GreenYellow ADFF2F Honeydew F0FFF0 HotPink FF69B4 IndianRed CD5C5C "
            + "Indigo 4B0082 Ivory FFFFF0 Khaki F0E68C Lavender E6E6FA LavenderBlush FFF0F5 LawnGreen 7CFC00 LemonChiffon FFFACD LightBlue ADD8E6 "
            + "LightCoral F08080 LightCyan E0FFFF LightGoldenrodYellow FAFAD2 LightGray D3D3D3 LightGreen 90EE90 LightPink FFB6C1 LightSalmon FFA07A "
            + "LightSeaGreen 20B2AA LightSkyBlue 87CEFA LightSlateGray 778899 LightSteelBlue B0C4DE LightYellow FFFFE0 Lime 00FF00 LimeGreen 32CD32 Linen FAF0E6 "
            + "Magenta FF00FF Maroon 800000 MediumAquamarine 66CDAA MediumBlue 0000CD MediumOrchid BA55D3 MediumPurple 9370DB MediumSeaGreen 3CB371 "
            + "MediumSlateBlue 7B68EE MediumSpringGreen 00FA9A MediumTurquoise 48D1CC MediumVioletRed C71585 MidnightBlue 191970 MintCream F5FFFA MistyRose FFE4E1 "
            + "Moccasin FFE4B5 NavajoWhite FFDEAD Navy 000080 OldLace FDF5E6 Olive 808000 OliveDrab 6B8E23 Orange FFA500 OrangeRed FF4500 Orchid DA70D6 "
            + "PaleGoldenrod EEE8AA PaleGreen 98FB98 PaleTurquoise AFEEEE PaleVioletRed DB7093 PapayaWhip FFEFD5 PeachPuff FFDAB9 Peru CD853F Pink FFC0CB "
            + "Plum DDA0DD PowderBlue B0E0E6 Purple 800080 Red FF0000 RosyBrown BC8F8F RoyalBlue 4169E1 SaddleBrown 8B4513 Salmon FA8072 SandyBrown F4A460 "
            + "SeaGreen 2E8B57 SeaShell FFF5EE Sienna A0522D Silver C0C0C0 SkyBlue 87CEEB SlateBlue 6A5ACD SlateGray 708090 Snow FFFAFA SpringGreen 00FF7F "
            + "SteelBlue 4682B4 Tan D2B48C Teal 008080 Thistle D8BFD8 Tomato FF6347 Turquoise 40E0D0 Violet EE82EE Wheat F5DEB3 White FFFFFF "
            + "WhiteSmoke F5F5F5 Yellow FFFF00 YellowGreen 9ACD32";
        var parts = table.Split(' ');
        var named = new Dictionary<string, XamlColor>(parts.Length / 2 + 1, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            var rgb = int.Parse(parts[i + 1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            named[parts[i]] = new(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }
        named["Transparent"] = new(0, 255, 255, 255);
        return named;
    }
}
