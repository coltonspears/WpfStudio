using System.Globalization;

namespace WpfStudio.Core.Text.XamlColours;

/// <summary>A colour as WPF stores it: four bytes in the sRGB space.</summary>
public readonly record struct XamlColour(byte A, byte R, byte G, byte B)
{
    public bool IsOpaque => A == 255;

    /// <summary>#AARRGGBB in upper case, the form WPF itself prints.</summary>
    public string ToHex8() => string.Create(CultureInfo.InvariantCulture, $"#{A:X2}{R:X2}{G:X2}{B:X2}");

    /// <summary>#RRGGBB for an opaque colour, #AARRGGBB otherwise: the shortest exact form for a reader.</summary>
    public string Describe() => IsOpaque ? string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}") : ToHex8();

    public static XamlColour FromArgb(uint argb) => new((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
}

/// <summary>How a colour was written, so a changed colour is written back the same way.</summary>
public enum XamlColourForm { Hex3, Hex4, Hex6, Hex8, ScRgb, Named }

/// <summary>A colour literal as written in XAML: its value, its form and whether its hex digits were lower case.</summary>
public sealed record XamlColourLiteral(XamlColour Colour, XamlColourForm Form, bool LowerCase = false);

/// <summary>Reads and writes the colour forms XAML accepts: #RGB, #ARGB, #RRGGBB, #AARRGGBB, sc#a,r,g,b and the named colours.</summary>
public static class XamlColourFormat
{
    /// <summary>Reads a literal the way WPF's colour converter does, ignoring surrounding white space. Markup extensions are not literals.</summary>
    public static bool TryParse(string? text, out XamlColourLiteral literal)
    {
        literal = null!;
        if (text is null) return false;
        var value = text.AsSpan().Trim();
        if (value.Length == 0 || value.Length > 128) return false;
        if (value[0] == '#') return TryParseHex(value[1..], out literal);
        if (value.Length > 3 && value[..3].Equals("sc#", StringComparison.OrdinalIgnoreCase)) return TryParseScRgb(value[3..], out literal);
        if (XamlColourNames.TryGet(value.ToString(), out var named))
        {
            literal = new(named, XamlColourForm.Named);
            return true;
        }
        return false;
    }

    private static bool TryParseHex(ReadOnlySpan<char> digits, out XamlColourLiteral literal)
    {
        literal = null!;
        if (digits.Length is not (3 or 4 or 6 or 8)) return false;
        bool lower = false, upper = false;
        var nibbles = new byte[8];
        for (int index = 0; index < digits.Length; index++)
        {
            char c = digits[index];
            if (!char.IsAsciiHexDigit(c)) return false;
            if (c is >= 'a' and <= 'f') lower = true;
            if (c is >= 'A' and <= 'F') upper = true;
            nibbles[index] = (byte)(c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10);
        }
        byte Pair(int first) => (byte)(nibbles[first] << 4 | nibbles[first + 1]);
        byte Double(int at) => (byte)(nibbles[at] << 4 | nibbles[at]);
        var (colour, form) = digits.Length switch
        {
            3 => (new XamlColour(255, Double(0), Double(1), Double(2)), XamlColourForm.Hex3),
            4 => (new XamlColour(Double(0), Double(1), Double(2), Double(3)), XamlColourForm.Hex4),
            6 => (new XamlColour(255, Pair(0), Pair(2), Pair(4)), XamlColourForm.Hex6),
            _ => (new XamlColour(Pair(0), Pair(2), Pair(4), Pair(6)), XamlColourForm.Hex8),
        };
        literal = new(colour, form, lower && !upper);
        return true;
    }

    // WPF reads sc# as three (red, green, blue) or four (alpha first) numbers in linear light, separated by commas or spaces.
    private static bool TryParseScRgb(ReadOnlySpan<char> body, out XamlColourLiteral literal)
    {
        literal = null!;
        var parts = body.ToString().Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is not (3 or 4)) return false;
        var values = new float[parts.Length];
        for (int index = 0; index < parts.Length; index++)
            if (!float.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out values[index]) || !float.IsFinite(values[index])) return false;
        float a = parts.Length == 4 ? values[0] : 1f;
        int first = parts.Length - 3;
        byte alpha = a < 0 ? (byte)0 : a > 1 ? (byte)255 : (byte)(a * 255f);
        literal = new(new XamlColour(alpha, ScToByte(values[first]), ScToByte(values[first + 1]), ScToByte(values[first + 2])), XamlColourForm.ScRgb);
        return true;
    }

    /// <summary>Linear light to an sRGB byte, as <c>Color.FromScRgb</c> converts it.</summary>
    private static byte ScToByte(float value)
    {
        if (!(value > 0f)) return 0;
        if (value <= 0.0031308f) return (byte)(255f * value * 12.92f + 0.5f);
        if (value < 1f) return (byte)(255f * (1.055f * (float)Math.Pow(value, 1.0 / 2.4) - 0.055f) + 0.5f);
        return 255;
    }

    private static double ByteToSc(byte value)
    {
        double v = value / 255.0;
        return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    /// <summary>
    /// Writes <paramref name="colour"/> in the form of <paramref name="original"/>: as many hex digits as the original when the colour can
    /// be written so (#RGB and #ARGB need each channel's two digits to be equal, and the forms without alpha need an opaque colour), the
    /// next longer form when not, in the original's case. A named colour becomes hex; sc# stays sc#.
    /// </summary>
    public static string Format(XamlColour colour, XamlColourLiteral original)
    {
        bool doubled = Doubled(colour.R) && Doubled(colour.G) && Doubled(colour.B);
        var form = original.Form switch
        {
            XamlColourForm.Hex3 => doubled && colour.IsOpaque ? XamlColourForm.Hex3 : doubled && Doubled(colour.A) ? XamlColourForm.Hex4 : colour.IsOpaque ? XamlColourForm.Hex6 : XamlColourForm.Hex8,
            XamlColourForm.Hex4 => doubled && Doubled(colour.A) ? XamlColourForm.Hex4 : XamlColourForm.Hex8,
            XamlColourForm.Hex6 or XamlColourForm.Named => colour.IsOpaque ? XamlColourForm.Hex6 : XamlColourForm.Hex8,
            XamlColourForm.ScRgb => XamlColourForm.ScRgb,
            _ => XamlColourForm.Hex8,
        };
        if (form == XamlColourForm.ScRgb)
            return string.Create(CultureInfo.InvariantCulture, $"sc#{colour.A / 255.0:0.####}, {ByteToSc(colour.R):0.####}, {ByteToSc(colour.G):0.####}, {ByteToSc(colour.B):0.####}");
        string hex = form switch
        {
            XamlColourForm.Hex3 => Nibbles(colour.R, colour.G, colour.B),
            XamlColourForm.Hex4 => Nibbles(colour.A, colour.R, colour.G, colour.B),
            XamlColourForm.Hex6 => string.Create(CultureInfo.InvariantCulture, $"{colour.R:X2}{colour.G:X2}{colour.B:X2}"),
            _ => colour.ToHex8()[1..],
        };
        return "#" + (original.LowerCase ? hex.ToLowerInvariant() : hex);
    }

    private static bool Doubled(byte value) => (value >> 4) == (value & 0xF);

    private static string Nibbles(params ReadOnlySpan<byte> values)
    {
        var text = new char[values.Length];
        for (int index = 0; index < values.Length; index++) text[index] = "0123456789ABCDEF"[values[index] & 0xF];
        return new string(text);
    }
}
