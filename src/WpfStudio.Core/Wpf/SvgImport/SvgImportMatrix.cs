using System.Globalization;

namespace WpfStudio.Core.Wpf.SvgImport;

/// <summary>
/// An affine transform in SVG's order, <c>matrix(a b c d e f)</c>: x' = a·x + c·y + e, y' = b·x + d·y + f. WPF's
/// <c>Matrix(M11, M12, M21, M22, OffsetX, OffsetY)</c> takes the same six numbers in the same order.
/// </summary>
public readonly record struct SvgImportMatrix(double A, double B, double C, double D, double E, double F)
{
    public static SvgImportMatrix Identity { get; } = new(1, 0, 0, 1, 0, 0);

    public bool IsIdentity => A == 1 && B == 0 && C == 0 && D == 1 && E == 0 && F == 0;

    /// <summary>Rotation and uniform scale (possibly mirrored) plus a shift: an arc stays an arc with simple new numbers.</summary>
    public bool IsSimilarity
    {
        get
        {
            var tolerance = 1e-9 * Math.Max(1, Math.Max(Math.Abs(A), Math.Abs(B)));
            return (Math.Abs(A - D) <= tolerance && Math.Abs(B + C) <= tolerance) || (Math.Abs(A + D) <= tolerance && Math.Abs(B - C) <= tolerance);
        }
    }

    public double Determinant => A * D - B * C;

    /// <summary>How much lengths grow: exact for a similarity, the geometric mean of the axes otherwise.</summary>
    public double Scale => Math.Sqrt(Math.Abs(Determinant));

    public static SvgImportMatrix Translation(double x, double y) => new(1, 0, 0, 1, x, y);

    /// <summary>This transform applied after <paramref name="inner"/>: the result maps a point through <paramref name="inner"/> first.</summary>
    public SvgImportMatrix Then(SvgImportMatrix inner) => new(
        A * inner.A + C * inner.B, B * inner.A + D * inner.B,
        A * inner.C + C * inner.D, B * inner.C + D * inner.D,
        A * inner.E + C * inner.F + E, B * inner.E + D * inner.F + F);

    public (double X, double Y) Apply(double x, double y) => (A * x + C * y + E, B * x + D * y + F);

    /// <summary>
    /// Parses an SVG transform list (<c>translate(10) rotate(45 5 5) scale(2,1)</c>), which applies right to left. CSS-style
    /// <c>px</c> and <c>deg</c> units are accepted. Returns null when the list is malformed, which SVG treats as no transform.
    /// </summary>
    public static SvgImportMatrix? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Identity;
        var result = Identity;
        int position = 0;
        while (true)
        {
            SkipSeparators(text, ref position);
            if (position >= text.Length) return result;
            int nameStart = position;
            while (position < text.Length && (char.IsLetter(text[position]))) position++;
            var name = text[nameStart..position];
            while (position < text.Length && char.IsWhiteSpace(text[position])) position++;
            if (name.Length == 0 || position >= text.Length || text[position] != '(') return null;
            int close = text.IndexOf(')', position);
            if (close < 0) return null;
            var arguments = new List<double>();
            foreach (var part in text[(position + 1)..close].Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var number = part.EndsWith("deg", StringComparison.OrdinalIgnoreCase) ? part[..^3] : part.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? part[..^2] : part;
                if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value)) return null;
                arguments.Add(value);
            }
            position = close + 1;
            if (Create(name, arguments) is not { } step) return null;
            result = result.Then(step);
        }
    }

    private static SvgImportMatrix? Create(string name, List<double> a)
    {
        switch (name)
        {
            case "matrix" when a.Count == 6:
                return new(a[0], a[1], a[2], a[3], a[4], a[5]);
            case "translate" when a.Count is 1 or 2:
                return Translation(a[0], a.Count == 2 ? a[1] : 0);
            case "scale" when a.Count is 1 or 2:
                return new(a[0], 0, 0, a.Count == 2 ? a[1] : a[0], 0, 0);
            case "rotate" when a.Count is 1 or 3:
            {
                var radians = a[0] * Math.PI / 180;
                double cos = Clean(Math.Cos(radians)), sin = Clean(Math.Sin(radians));
                var rotation = new SvgImportMatrix(cos, sin, -sin, cos, 0, 0);
                return a.Count == 1 ? rotation : Translation(a[1], a[2]).Then(rotation).Then(Translation(-a[1], -a[2]));
            }
            case "skewX" when a.Count == 1:
                return new(1, 0, Clean(Math.Tan(a[0] * Math.PI / 180)), 1, 0, 0);
            case "skewY" when a.Count == 1:
                return new(1, Clean(Math.Tan(a[0] * Math.PI / 180)), 0, 1, 0, 0);
            default:
                return null;
        }
    }

    /// <summary>cos(90°) is 6e-17, not 0; rounding it keeps right-angle rotations exact so they stay recognisable.</summary>
    private static double Clean(double value) => Math.Abs(value) < 1e-12 ? 0 : Math.Abs(Math.Abs(value) - 1) < 1e-12 ? Math.Sign(value) : value;

    private static void SkipSeparators(string text, ref int position)
    {
        while (position < text.Length && (char.IsWhiteSpace(text[position]) || text[position] == ',')) position++;
    }
}
