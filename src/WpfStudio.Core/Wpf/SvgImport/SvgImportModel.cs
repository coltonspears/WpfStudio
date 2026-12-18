namespace WpfStudio.Core.Wpf.SvgImport;

/// <summary>The three forms the importer writes.</summary>
public enum SvgImportOutput
{
    /// <summary>A keyed <c>DrawingImage</c> holding a <c>DrawingGroup</c> of <c>GeometryDrawing</c>s.</summary>
    DrawingImage,
    /// <summary>A <c>Viewbox</c> holding a <c>Canvas</c> of <c>Path</c>, <c>Rectangle</c>, <c>Ellipse</c> and <c>Line</c> elements.</summary>
    Viewbox,
    /// <summary>One keyed <c>Geometry</c> combining every shape, for single-colour pictures without strokes.</summary>
    PathData,
}

/// <summary>What the user chose in the importer.</summary>
public sealed record SvgImportSettings(
    SvgImportOutput Output = SvgImportOutput.DrawingImage,
    string ResourceKey = "Icon",
    int Decimals = 2,
    bool UseForeground = false,
    bool Freeze = false);

/// <summary>A picture read from SVG, ready for any of the writers. Coordinates are SVG user units.</summary>
public sealed class SvgImportPicture
{
    public double MinX { get; init; }
    public double MinY { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public required SvgImportGroup Root { get; init; }
    public required SvgImportReport Report { get; init; }
    /// <summary>Why the picture cannot be written as one geometry, or null when it can.</summary>
    public string? PathDataUnavailableReason { get; init; }
    /// <summary>Why the picture cannot take its colour from Foreground, or null when it can.</summary>
    public string? ForegroundUnavailableReason { get; init; }
    /// <summary>The single colour of a single-colour picture.</summary>
    public SvgImportColor? SingleColor { get; init; }
}

public abstract class SvgImportNode
{
    public SvgImportMatrix Transform { get; set; } = SvgImportMatrix.Identity;
    public double Opacity { get; set; } = 1;
    public SvgImportClip? Clip { get; set; }
    /// <summary>True when a wrapper (a group or an element property) must carry the transform, opacity or clip.</summary>
    public bool HasEffects => !Transform.IsIdentity || Opacity < 1 || Clip is not null;
}

public sealed class SvgImportGroup : SvgImportNode
{
    public List<SvgImportNode> Children { get; } = [];
}

public enum SvgImportShapeKind { Path, Rectangle, Ellipse, Line }

/// <summary>A drawn shape. <see cref="Segments"/> is always its outline; rectangles, ellipses and lines also keep their own numbers.</summary>
public sealed class SvgImportShape : SvgImportNode
{
    public required string Element { get; init; }
    public required SvgImportShapeKind Kind { get; init; }
    public required List<SvgImportSegment> Segments { get; init; }
    public bool EvenOdd { get; init; }
    public SvgImportPaint? Fill { get; init; }
    public SvgImportStroke? Stroke { get; init; }
    /// <summary>A rectangle's or an ellipse's box (an ellipse's is its bounds) and corner radii.</summary>
    public (double X, double Y, double Width, double Height, double RadiusX, double RadiusY) Box { get; init; }
}

/// <summary>A solid colour (its opacity folded into the colour) or a gradient with an opacity of its own.</summary>
public sealed record SvgImportPaint(SvgImportColor Color, SvgImportGradient? Gradient = null, double Opacity = 1);

public sealed record SvgImportStroke(SvgImportPaint Paint, double Width, string Cap, string Join, double MiterLimit, double[] Dashes, double DashOffset);

public readonly record struct SvgImportStop(double Offset, SvgImportColor Color);

/// <summary>
/// A gradient after <c>href</c> inheritance. Linear gradients use X1..Y2, radial ones Cx, Cy, R, Fx, Fy. In
/// <see cref="UserSpace"/> units the numbers are user units; otherwise fractions of the shape's bounding box.
/// </summary>
public sealed record SvgImportGradient(string Id, bool Radial, bool UserSpace, SvgImportMatrix Transform, string Spread, IReadOnlyList<SvgImportStop> Stops)
{
    public double X1 { get; init; }
    public double Y1 { get; init; }
    public double X2 { get; init; }
    public double Y2 { get; init; }
    public double Cx { get; init; }
    public double Cy { get; init; }
    public double R { get; init; }
    public double Fx { get; init; }
    public double Fy { get; init; }
}

/// <summary>
/// A clip path in the user space of the element it clips: the union of its parts, each the outline of one child element
/// filled by that child's own clip-rule.
/// </summary>
public sealed record SvgImportClip(IReadOnlyList<SvgImportClipPart> Parts);

public sealed record SvgImportClipPart(List<SvgImportSegment> Segments, bool EvenOdd);

/// <summary>What was converted and what was left out, in the words the importer shows.</summary>
public sealed class SvgImportReport
{
    private static readonly string[] ConvertedOrder = ["path", "rect", "circle", "ellipse", "line", "polyline", "polygon", "gradient", "clipPath"];
    private readonly Dictionary<string, int> _converted = new(StringComparer.Ordinal);
    private readonly List<KeyValuePair<string, int>> _skipped = [];
    private readonly List<string> _notes = [];

    public void Converted(string element) => _converted[element] = _converted.GetValueOrDefault(element) + 1;

    public void Skipped(string element)
    {
        int index = _skipped.FindIndex(pair => pair.Key == element);
        if (index < 0) _skipped.Add(new(element, 1));
        else _skipped[index] = new(element, _skipped[index].Value + 1);
    }

    public void Note(string note)
    {
        if (!_notes.Contains(note)) _notes.Add(note);
    }

    public int ConvertedCount(string element) => _converted.GetValueOrDefault(element);
    public int SkippedCount(string element) => _skipped.FirstOrDefault(pair => pair.Key == element).Value;
    public IReadOnlyList<string> Notes => _notes;

    /// <summary>"12 paths, 2 gradients; skipped: 1 text element, 1 filter".</summary>
    public string Summary
    {
        get
        {
            var converted = ConvertedOrder.Where(_converted.ContainsKey).Select(name => Count(_converted[name], name)).ToList();
            var text = converted.Count == 0 ? "Nothing to draw" : string.Join(", ", converted);
            return _skipped.Count == 0 ? text : text + "; skipped: " + string.Join(", ", _skipped.Select(pair => Count(pair.Value, pair.Key)));
        }
    }

    private static string Count(int count, string element)
    {
        var (one, many) = element switch
        {
            "rect" => ("rectangle", "rectangles"),
            "ellipse" => ("ellipse", "ellipses"),
            "polyline" => ("polyline", "polylines"),
            "clipPath" => ("clip path", "clip paths"),
            "text" => ("text element", "text elements"),
            "image" => ("image", "images"),
            "foreignObject" => ("foreign object", "foreign objects"),
            "animation" => ("animation", "animations"),
            "path" or "circle" or "line" or "polygon" or "gradient" or "filter" or "mask" or "pattern" or "marker" or "script" => (element, element + "s"),
            _ => ("<" + element + "> element", "<" + element + "> elements"),
        };
        return count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + (count == 1 ? one : many);
    }
}

/// <summary>The input broke a limit or was not SVG; the message says which and what to do.</summary>
internal sealed class SvgImportException(string message) : Exception(message);
