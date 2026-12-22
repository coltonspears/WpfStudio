using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Wpf.SvgImport;

/// <summary>An axis-aligned box in user units.</summary>
public readonly record struct SvgImportBounds(double MinX, double MinY, double MaxX, double MaxY)
{
    /// <summary>
    /// True when the two boxes share some area. Boxes that only touch along an edge do not overlap; the slack keeps
    /// shapes that meet at the same number from overlapping through rounding.
    /// </summary>
    public bool Overlaps(SvgImportBounds other)
    {
        var slack = 1e-9 * Math.Max(1, Math.Max(Math.Max(Math.Abs(MinX), Math.Abs(MaxX)), Math.Max(Math.Abs(MinY), Math.Abs(MaxY))));
        return Math.Min(MaxX, other.MaxX) - Math.Max(MinX, other.MinX) > slack && Math.Min(MaxY, other.MaxY) - Math.Max(MinY, other.MinY) > slack;
    }
}

/// <summary>
/// One absolute path segment: <c>M</c> and <c>L</c> (x, y), <c>C</c> (x1, y1, x2, y2, x, y), <c>Q</c> (x1, y1, x, y),
/// <c>A</c> (rx, ry, rotation, large-arc 0/1, sweep 0/1, x, y) or <c>Z</c>. Every SVG command reduces to these.
/// </summary>
public readonly record struct SvgImportSegment(char Command, double[] Values)
{
    public static SvgImportSegment Close { get; } = new('Z', []);
}

/// <summary>
/// SVG path data: the parser for the full grammar (all commands, relative forms, implicit repeats, <c>1.5.5</c>,
/// <c>-.5</c>, <c>1e-3</c>, arc flags written without separators), the shapes' equivalent paths, transforms applied to the
/// numbers, and the writer of WPF path markup.
/// </summary>
public static class SvgImportPathData
{
    /// <summary>
    /// Parses <paramref name="data"/> into absolute segments. As SVG renders a path up to its first error, the segments
    /// before an error are kept and <paramref name="error"/> says where it stopped.
    /// </summary>
    public static List<SvgImportSegment> Parse(string? data, out string? error)
    {
        error = null;
        var segments = new List<SvgImportSegment>();
        if (string.IsNullOrWhiteSpace(data)) return segments;
        int position = 0;
        char command = '\0';
        double x = 0, y = 0, startX = 0, startY = 0;
        double? cubicX = null, cubicY = null, quadX = null, quadY = null; // the last control point, for S and T
        var numbers = new double[7];
        while (true)
        {
            SkipSeparators(data, ref position);
            if (position >= data.Length) return segments;
            char next = data[position];
            if (char.IsAsciiLetter(next))
            {
                if ("MmLlHhVvCcSsQqTtAaZz".IndexOf(next) < 0)
                {
                    error = Fail(position, $"'{next}' is not a path command");
                    return segments;
                }
                if (segments.Count == 0 && next is not ('M' or 'm'))
                {
                    error = Fail(position, "path data must start with M");
                    return segments;
                }
                command = next;
                position++;
                if (command is 'Z' or 'z')
                {
                    segments.Add(SvgImportSegment.Close);
                    x = startX;
                    y = startY;
                    cubicX = quadX = null;
                }
                else if (!StartsNumber(data, position))
                {
                    error = Fail(position, $"'{command}' needs numbers after it");
                    return segments;
                }
                continue;
            }
            if (command is '\0' or 'Z' or 'z')
            {
                error = Fail(position, "numbers must follow a command");
                return segments;
            }
            bool relative = char.IsLower(command);
            char upper = char.ToUpperInvariant(command);
            int count = upper switch { 'M' or 'L' or 'T' => 2, 'H' or 'V' => 1, 'C' => 6, 'S' or 'Q' => 4, _ => 7 };
            for (int i = 0; i < count; i++)
            {
                bool flag = upper == 'A' && i is 3 or 4;
                if (i > 0) SkipSeparators(data, ref position);
                if (flag ? !ReadFlag(data, ref position, out numbers[i]) : !ReadNumber(data, ref position, out numbers[i]))
                {
                    error = Fail(position, flag ? "an arc flag must be 0 or 1" : "a number is missing or malformed");
                    return segments;
                }
            }
            double dx = relative ? x : 0, dy = relative ? y : 0;
            switch (upper)
            {
                case 'M':
                    x = numbers[0] + dx;
                    y = numbers[1] + dy;
                    startX = x;
                    startY = y;
                    segments.Add(new('M', [x, y]));
                    command = relative ? 'l' : 'L'; // further pairs are lines
                    cubicX = quadX = null;
                    break;
                case 'L':
                case 'H':
                case 'V':
                    if (upper != 'V') x = numbers[0] + dx;
                    if (upper == 'V') y = numbers[0] + dy;
                    else if (upper == 'L') y = numbers[1] + dy;
                    segments.Add(new('L', [x, y]));
                    cubicX = quadX = null;
                    break;
                case 'C':
                case 'S':
                {
                    double x1, y1;
                    int at = 0;
                    if (upper == 'C')
                    {
                        x1 = numbers[0] + dx;
                        y1 = numbers[1] + dy;
                        at = 2;
                    }
                    else
                    {
                        x1 = cubicX is { } cx ? 2 * x - cx : x;
                        y1 = cubicY is { } cy ? 2 * y - cy : y;
                    }
                    double x2 = numbers[at] + dx, y2 = numbers[at + 1] + dy;
                    x = numbers[at + 2] + dx;
                    y = numbers[at + 3] + dy;
                    segments.Add(new('C', [x1, y1, x2, y2, x, y]));
                    cubicX = x2;
                    cubicY = y2;
                    quadX = null;
                    break;
                }
                case 'Q':
                case 'T':
                {
                    double x1, y1;
                    if (upper == 'Q')
                    {
                        x1 = numbers[0] + dx;
                        y1 = numbers[1] + dy;
                        x = numbers[2] + dx;
                        y = numbers[3] + dy;
                    }
                    else
                    {
                        x1 = quadX is { } qx ? 2 * x - qx : x;
                        y1 = quadY is { } qy ? 2 * y - qy : y;
                        x = numbers[0] + dx;
                        y = numbers[1] + dy;
                    }
                    segments.Add(new('Q', [x1, y1, x, y]));
                    quadX = x1;
                    quadY = y1;
                    cubicX = null;
                    break;
                }
                default:
                {
                    double endX = numbers[5] + dx, endY = numbers[6] + dy;
                    AddArc(segments, x, y, numbers[0], numbers[1], numbers[2], numbers[3] != 0, numbers[4] != 0, endX, endY);
                    x = endX;
                    y = endY;
                    cubicX = quadX = null;
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Adds an arc as SVG draws it: zero radii make a line, an arc to its own start draws nothing, and radii too small to
    /// reach the end point grow until they do (SVG 1.1 F.6.6), so WPF gets numbers it draws the same way.
    /// </summary>
    internal static void AddArc(List<SvgImportSegment> segments, double x1, double y1, double rx, double ry, double rotation, bool large, bool sweep, double x2, double y2)
    {
        if (x1 == x2 && y1 == y2) return;
        rx = Math.Abs(rx);
        ry = Math.Abs(ry);
        if (rx == 0 || ry == 0)
        {
            segments.Add(new('L', [x2, y2]));
            return;
        }
        var phi = rotation * Math.PI / 180;
        double cos = Math.Cos(phi), sin = Math.Sin(phi);
        double hx = (x1 - x2) / 2, hy = (y1 - y2) / 2;
        double px = cos * hx + sin * hy, py = -sin * hx + cos * hy;
        var lambda = px * px / (rx * rx) + py * py / (ry * ry);
        if (lambda > 1)
        {
            var grow = Math.Sqrt(lambda);
            rx *= grow;
            ry *= grow;
        }
        segments.Add(new('A', [rx, ry, rotation, large ? 1 : 0, sweep ? 1 : 0, x2, y2]));
    }

    // ------------------------------------------------------------------ Shapes as paths (clockwise, as SVG defines them)

    public static List<SvgImportSegment> Rectangle(double x, double y, double width, double height, double rx, double ry)
    {
        if (rx <= 0 || ry <= 0)
            return [new('M', [x, y]), new('L', [x + width, y]), new('L', [x + width, y + height]), new('L', [x, y + height]), SvgImportSegment.Close];
        return
        [
            new('M', [x + rx, y]), new('L', [x + width - rx, y]), new('A', [rx, ry, 0, 0, 1, x + width, y + ry]),
            new('L', [x + width, y + height - ry]), new('A', [rx, ry, 0, 0, 1, x + width - rx, y + height]),
            new('L', [x + rx, y + height]), new('A', [rx, ry, 0, 0, 1, x, y + height - ry]),
            new('L', [x, y + ry]), new('A', [rx, ry, 0, 0, 1, x + rx, y]), SvgImportSegment.Close,
        ];
    }

    public static List<SvgImportSegment> Ellipse(double cx, double cy, double rx, double ry) =>
    [
        new('M', [cx + rx, cy]), new('A', [rx, ry, 0, 0, 1, cx, cy + ry]), new('A', [rx, ry, 0, 0, 1, cx - rx, cy]),
        new('A', [rx, ry, 0, 0, 1, cx, cy - ry]), new('A', [rx, ry, 0, 0, 1, cx + rx, cy]), SvgImportSegment.Close,
    ];

    public static List<SvgImportSegment> Line(double x1, double y1, double x2, double y2) => [new('M', [x1, y1]), new('L', [x2, y2])];

    /// <summary>A polyline's or polygon's points; an odd number drops the last, as SVG does, and reports it.</summary>
    public static List<SvgImportSegment> Polyline(string? points, bool closed, out bool odd)
    {
        odd = false;
        var values = new List<double>();
        int position = 0;
        var text = points ?? "";
        while (true)
        {
            SkipSeparators(text, ref position);
            if (position >= text.Length || !ReadNumber(text, ref position, out var value)) break;
            values.Add(value);
        }
        if (values.Count % 2 == 1)
        {
            odd = true;
            values.RemoveAt(values.Count - 1);
        }
        var segments = new List<SvgImportSegment>();
        for (int i = 0; i + 1 < values.Count; i += 2) segments.Add(new(i == 0 ? 'M' : 'L', [values[i], values[i + 1]]));
        if (closed && segments.Count > 0) segments.Add(SvgImportSegment.Close);
        return segments;
    }

    // ------------------------------------------------------------------ Transforms applied to the numbers

    /// <summary>
    /// The path with <paramref name="matrix"/> applied to its numbers. Lines and curves map exactly. An arc stays an arc
    /// under rotation, uniform scale and mirroring; under a stretch or a skew it becomes the cubic curves that trace it.
    /// </summary>
    public static List<SvgImportSegment> Transform(IReadOnlyList<SvgImportSegment> segments, SvgImportMatrix matrix)
    {
        if (matrix.IsIdentity) return [.. segments];
        var result = new List<SvgImportSegment>(segments.Count);
        double x = 0, y = 0, startX = 0, startY = 0;
        bool similarity = matrix.IsSimilarity, mirrored = matrix.Determinant < 0;
        var angle = Math.Atan2(matrix.B, matrix.A) * 180 / Math.PI;
        foreach (var segment in segments)
        {
            var v = segment.Values;
            switch (segment.Command)
            {
                case 'M':
                case 'L':
                {
                    var (px, py) = matrix.Apply(v[0], v[1]);
                    result.Add(new(segment.Command, [px, py]));
                    x = v[0];
                    y = v[1];
                    if (segment.Command == 'M')
                    {
                        startX = x;
                        startY = y;
                    }
                    break;
                }
                case 'C':
                {
                    var (ax, ay) = matrix.Apply(v[0], v[1]);
                    var (bx, by) = matrix.Apply(v[2], v[3]);
                    var (cx, cy) = matrix.Apply(v[4], v[5]);
                    result.Add(new('C', [ax, ay, bx, by, cx, cy]));
                    x = v[4];
                    y = v[5];
                    break;
                }
                case 'Q':
                {
                    var (ax, ay) = matrix.Apply(v[0], v[1]);
                    var (bx, by) = matrix.Apply(v[2], v[3]);
                    result.Add(new('Q', [ax, ay, bx, by]));
                    x = v[2];
                    y = v[3];
                    break;
                }
                case 'A':
                {
                    var (ex, ey) = matrix.Apply(v[5], v[6]);
                    if (similarity)
                    {
                        var scale = matrix.Scale;
                        var rotation = mirrored ? angle - v[2] : angle + v[2];
                        var sweep = mirrored ? 1 - v[4] : v[4];
                        result.Add(new('A', [v[0] * scale, v[1] * scale, Normalize(rotation), v[3], sweep, ex, ey]));
                    }
                    else
                        foreach (var cubic in ArcToCubics(x, y, v[0], v[1], v[2], v[3] != 0, v[4] != 0, v[5], v[6]))
                        {
                            var (ax, ay) = matrix.Apply(cubic[0], cubic[1]);
                            var (bx, by) = matrix.Apply(cubic[2], cubic[3]);
                            var (cx, cy) = matrix.Apply(cubic[4], cubic[5]);
                            result.Add(new('C', [ax, ay, bx, by, cx, cy]));
                        }
                    x = v[5];
                    y = v[6];
                    break;
                }
                default:
                    result.Add(segment);
                    x = startX;
                    y = startY;
                    break;
            }
        }
        return result;
    }

    private static double Normalize(double degrees)
    {
        degrees %= 360;
        return degrees < 0 ? degrees + 360 : degrees;
    }

    /// <summary>
    /// A box that holds the path after <paramref name="matrix"/>, or null for a path without points. It is the box of every
    /// end and control point (arcs as their cubics), so it may be larger than the outline but never smaller.
    /// </summary>
    public static SvgImportBounds? Bounds(IReadOnlyList<SvgImportSegment> segments, SvgImportMatrix matrix)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        double x = 0, y = 0, startX = 0, startY = 0;
        void Add(double px, double py)
        {
            minX = Math.Min(minX, px);
            minY = Math.Min(minY, py);
            maxX = Math.Max(maxX, px);
            maxY = Math.Max(maxY, py);
        }
        foreach (var segment in segments)
        {
            var v = segment.Values;
            switch (segment.Command)
            {
                case 'M':
                    (x, y, startX, startY) = (v[0], v[1], v[0], v[1]);
                    Add(x, y);
                    break;
                case 'Z':
                    (x, y) = (startX, startY);
                    break;
                case 'A':
                    foreach (var cubic in ArcToCubics(x, y, v[0], v[1], v[2], v[3] != 0, v[4] != 0, v[5], v[6]))
                        for (int i = 0; i < 6; i += 2) Add(cubic[i], cubic[i + 1]);
                    (x, y) = (v[5], v[6]);
                    break;
                default: // L, C and Q: pairs of points, the last one the end
                    for (int i = 0; i + 1 < v.Length; i += 2) Add(v[i], v[i + 1]);
                    (x, y) = (v[^2], v[^1]);
                    break;
            }
        }
        if (minX > maxX) return null;
        var corners = new[] { matrix.Apply(minX, minY), matrix.Apply(maxX, minY), matrix.Apply(minX, maxY), matrix.Apply(maxX, maxY) };
        return new SvgImportBounds(corners.Min(c => c.X), corners.Min(c => c.Y), corners.Max(c => c.X), corners.Max(c => c.Y));
    }

    /// <summary>An elliptical arc as cubic Béziers of at most 90° each (SVG 1.1 F.6.5 centre parameterisation).</summary>
    public static List<double[]> ArcToCubics(double x1, double y1, double rx, double ry, double rotation, bool large, bool sweep, double x2, double y2)
    {
        var result = new List<double[]>();
        var phi = rotation * Math.PI / 180;
        double cos = Math.Cos(phi), sin = Math.Sin(phi);
        double hx = (x1 - x2) / 2, hy = (y1 - y2) / 2;
        double px = cos * hx + sin * hy, py = -sin * hx + cos * hy;
        rx = Math.Abs(rx);
        ry = Math.Abs(ry);
        var lambda = px * px / (rx * rx) + py * py / (ry * ry);
        if (lambda > 1)
        {
            var grow = Math.Sqrt(lambda);
            rx *= grow;
            ry *= grow;
        }
        double numerator = rx * rx * ry * ry - rx * rx * py * py - ry * ry * px * px, denominator = rx * rx * py * py + ry * ry * px * px;
        var factor = denominator == 0 ? 0 : Math.Sqrt(Math.Max(0, numerator / denominator)) * (large == sweep ? -1 : 1);
        double cxp = factor * rx * py / ry, cyp = -factor * ry * px / rx;
        double cx = cos * cxp - sin * cyp + (x1 + x2) / 2, cy = sin * cxp + cos * cyp + (y1 + y2) / 2;
        static double Angle(double ux, double uy, double vx, double vy)
        {
            var angle = Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
            return angle;
        }
        double theta = Angle(1, 0, (px - cxp) / rx, (py - cyp) / ry);
        double delta = Angle((px - cxp) / rx, (py - cyp) / ry, (-px - cxp) / rx, (-py - cyp) / ry);
        if (!sweep && delta > 0) delta -= 2 * Math.PI;
        else if (sweep && delta < 0) delta += 2 * Math.PI;
        int pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2) - 1e-9));
        var step = delta / pieces;
        var k = 4.0 / 3 * Math.Tan(step / 4);
        (double X, double Y) Point(double t) => (cx + rx * Math.Cos(t) * cos - ry * Math.Sin(t) * sin, cy + rx * Math.Cos(t) * sin + ry * Math.Sin(t) * cos);
        (double X, double Y) Derivative(double t) => (-rx * Math.Sin(t) * cos - ry * Math.Cos(t) * sin, -rx * Math.Sin(t) * sin + ry * Math.Cos(t) * cos);
        for (int i = 0; i < pieces; i++)
        {
            double a = theta + i * step, b = a + step;
            var (ax, ay) = Point(a);
            var (bx, by) = Point(b);
            var (dax, day) = Derivative(a);
            var (dbx, dby) = Derivative(b);
            if (i == 0)
            {
                ax = x1;
                ay = y1;
            }
            if (i == pieces - 1)
            {
                bx = x2;
                by = y2;
            }
            result.Add([ax + k * dax, ay + k * day, bx - k * dbx, by - k * dby, bx, by]);
        }
        return result;
    }

    // ------------------------------------------------------------------ Writing WPF path markup

    /// <summary>
    /// WPF path markup: absolute commands, numbers rounded to <paramref name="decimals"/> places, repeated commands written
    /// once. <c>F1</c> (nonzero, SVG's default) leads unless the SVG asked for evenodd, which is WPF's default.
    /// </summary>
    public static string Write(IReadOnlyList<SvgImportSegment> segments, int decimals, bool evenOdd)
    {
        var builder = new StringBuilder(segments.Count * 16);
        if (!evenOdd) builder.Append("F1");
        char previous = '\0';
        foreach (var segment in segments)
        {
            if (builder.Length > 0) builder.Append(' ');
            // M is never repeated implicitly: a second pair after M would mean a line.
            if (segment.Command != previous || segment.Command is 'M' or 'Z') builder.Append(segment.Command);
            previous = segment.Command;
            var v = segment.Values;
            switch (segment.Command)
            {
                case 'A':
                    Pair(builder, v[0], v[1], decimals).Append(' ').Append(SvgImportNumbers.Format(v[2], decimals)).Append(' ')
                        .Append(v[3] != 0 ? '1' : '0').Append(' ').Append(v[4] != 0 ? '1' : '0').Append(' ');
                    Pair(builder, v[5], v[6], decimals);
                    break;
                case 'Z':
                    break;
                default:
                    for (int i = 0; i < v.Length; i += 2)
                    {
                        if (i > 0) builder.Append(' ');
                        Pair(builder, v[i], v[i + 1], decimals);
                    }
                    break;
            }
        }
        return builder.ToString();
    }

    private static StringBuilder Pair(StringBuilder builder, double x, double y, int decimals) =>
        builder.Append(SvgImportNumbers.Format(x, decimals)).Append(',').Append(SvgImportNumbers.Format(y, decimals));

    // ------------------------------------------------------------------ The number grammar

    private static string Fail(int position, string reason) => $"stops at character {position + 1}: {reason}";

    private static void SkipSeparators(string text, ref int position)
    {
        while (position < text.Length && (text[position] is ' ' or '\t' or '\r' or '\n' or '\f' or ',')) position++;
    }

    private static bool StartsNumber(string text, int position)
    {
        while (position < text.Length && text[position] is ' ' or '\t' or '\r' or '\n' or '\f' or ',') position++;
        return position < text.Length && (char.IsAsciiDigit(text[position]) || text[position] is '+' or '-' or '.');
    }

    private static bool ReadFlag(string text, ref int position, out double value)
    {
        value = 0;
        if (position >= text.Length || text[position] is not ('0' or '1')) return false;
        value = text[position] - '0';
        position++;
        return true;
    }

    /// <summary>An SVG number: sign, digits, an optional fraction and exponent. "1.5.5" is 1.5 then .5; "1-2" is 1 then -2.</summary>
    internal static bool ReadNumber(string text, ref int position, out double value)
    {
        value = 0;
        int start = position, i = position;
        if (i < text.Length && text[i] is '+' or '-') i++;
        int digits = 0;
        while (i < text.Length && char.IsAsciiDigit(text[i]))
        {
            i++;
            digits++;
        }
        if (i < text.Length && text[i] == '.')
        {
            i++;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                i++;
                digits++;
            }
        }
        if (digits == 0) return false;
        if (i < text.Length && text[i] is 'e' or 'E')
        {
            int exponent = i + 1;
            if (exponent < text.Length && text[exponent] is '+' or '-') exponent++;
            if (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
            {
                i = exponent;
                while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
            }
        }
        if (!double.TryParse(text.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !double.IsFinite(value)) return false;
        position = i;
        return true;
    }
}

/// <summary>Numbers as the generated XAML writes them: invariant, rounded, no trailing zeros, never "-0".</summary>
public static class SvgImportNumbers
{
    private static readonly string[] Formats = ["0", "0.#", "0.##", "0.###", "0.####", "0.#####", "0.######"];

    public static string Format(double value, int decimals)
    {
        decimals = Math.Clamp(decimals, 0, 6);
        var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0) rounded = 0; // drops the sign of -0
        return rounded.ToString(Formats[decimals], CultureInfo.InvariantCulture);
    }
}
