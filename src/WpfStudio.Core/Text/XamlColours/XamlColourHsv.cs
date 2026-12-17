namespace WpfStudio.Core.Text.XamlColours;

/// <summary>
/// A colour as the picker shows it: hue in degrees [0, 360), saturation and value in [0, 1], and alpha as a byte. The picker keeps
/// hue and saturation of its own while the colour is grey or black, where the bytes alone would lose them.
/// </summary>
public readonly record struct XamlColourHsv(double Hue, double Saturation, double Value, byte Alpha = 255)
{
    public static XamlColourHsv From(XamlColour colour)
    {
        double r = colour.R / 255.0, g = colour.G / 255.0, b = colour.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
        double hue = 0;
        if (delta > 0)
        {
            if (max == r) hue = 60 * ((g - b) / delta % 6);
            else if (max == g) hue = 60 * ((b - r) / delta + 2);
            else hue = 60 * ((r - g) / delta + 4);
            if (hue < 0) hue += 360;
        }
        return new(hue, max == 0 ? 0 : delta / max, max, colour.A);
    }

    public XamlColour ToColour()
    {
        double hue = (Hue % 360 + 360) % 360, saturation = Math.Clamp(Saturation, 0, 1), value = Math.Clamp(Value, 0, 1);
        double chroma = value * saturation, x = chroma * (1 - Math.Abs(hue / 60 % 2 - 1)), m = value - chroma;
        var (r, g, b) = (int)(hue / 60) switch
        {
            0 => (chroma, x, 0d), 1 => (x, chroma, 0d), 2 => (0d, chroma, x),
            3 => (0d, x, chroma), 4 => (x, 0d, chroma), _ => (chroma, 0d, x),
        };
        static byte Byte(double channel) => (byte)Math.Clamp(Math.Round(channel * 255, MidpointRounding.AwayFromZero), 0, 255);
        return new(Alpha, Byte(r + m), Byte(g + m), Byte(b + m));
    }
}
