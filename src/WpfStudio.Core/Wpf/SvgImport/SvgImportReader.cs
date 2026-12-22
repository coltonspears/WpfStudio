using System.Globalization;
using System.Text;
using System.Xml;

namespace WpfStudio.Core.Wpf.SvgImport;

/// <summary>
/// Reads SVG text into a <see cref="SvgImportPicture"/>: a safe XML read (no DTD, no external entity, nothing fetched), the
/// style cascade (attribute, then <c>&lt;style&gt;</c> rule, then <c>style="…"</c>, inherited through groups), shapes as
/// paths, <c>use</c> instances, gradients with <c>href</c> inheritance and clip paths. What WPF cannot draw is counted.
/// </summary>
public sealed class SvgImportReader
{
    public const int MaxInputLength = 5 * 1024 * 1024;
    public const int MaxDepth = 256;
    public const int MaxSegments = 200_000;

    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string XlinkNamespace = "http://www.w3.org/1999/xlink";

    /// <summary>Elements WPF has nothing for, counted by name; their content is not looked at.</summary>
    private static readonly HashSet<string> SkippedElements = ["text", "image", "filter", "mask", "pattern", "marker", "foreignObject", "script",
        "animate", "animateTransform", "animateMotion", "animateColor", "set"];

    /// <summary>Elements that draw nothing themselves and are read where they are referenced, or not at all.</summary>
    private static readonly HashSet<string> SilentElements = ["defs", "symbol", "clipPath", "linearGradient", "radialGradient", "stop", "style",
        "title", "desc", "metadata", "font-face", "view", "cursor"];

    private static readonly HashSet<string> ContainerElements = ["svg", "g", "a", "switch"];

    private static readonly HashSet<string> StyleProperties = ["fill", "fill-rule", "fill-opacity", "stroke", "stroke-width", "stroke-linecap",
        "stroke-linejoin", "stroke-miterlimit", "stroke-dasharray", "stroke-dashoffset", "stroke-opacity", "opacity", "display", "visibility",
        "transform", "clip-path", "clip-rule", "color", "stop-color", "stop-opacity"];

    private readonly Dictionary<string, Element> _ids = new(StringComparer.Ordinal);
    private readonly SvgImportStyleSheet _styles = new();
    private readonly SvgImportReport _report = new();
    private readonly Dictionary<string, SvgImportGradient?> _gradients = new(StringComparer.Ordinal);
    private readonly HashSet<string> _usedGradients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SvgImportClip?> _clips = new(StringComparer.Ordinal);
    private readonly HashSet<Element> _building = [];
    private readonly CancellationToken _token;
    private double _viewportWidth = 300, _viewportHeight = 150;
    private int _segments;

    private SvgImportReader(CancellationToken token) => _token = token;

    /// <summary>Reads <paramref name="svg"/>; throws <see cref="InvalidDataException"/> with a message for the user when it cannot.</summary>
    public static SvgImportPicture Read(string svg, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(svg);
        if (svg.Length > MaxInputLength) throw new InvalidDataException("The SVG is larger than 5 MB, which is more than the importer reads. Simplify it in a vector editor first.");
        try
        {
            return new SvgImportReader(token).ReadPicture(svg);
        }
        catch (SvgImportException ex)
        {
            throw new InvalidDataException(ex.Message);
        }
        catch (XmlException ex) when (ex.Message.Contains("undeclared entity", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The SVG uses an entity from its DOCTYPE, which the importer never expands (line {ex.LineNumber}). Save it again as plain SVG, or replace the entity with its text.");
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException("The SVG is not well-formed XML: " + ex.Message);
        }
    }

    private SvgImportPicture ReadPicture(string svg)
    {
        var root = Parse(svg);
        if (root.Name != "svg") throw new SvgImportException($"This is not SVG: the root element is <{root.Name}>, not <svg>.");
        Index(root);
        ReadViewport(root, out var minX, out var minY);
        var built = Build(root, Style.Initial, 0) as SvgImportGroup ?? new SvgImportGroup();
        foreach (var _ in _usedGradients) _report.Converted("gradient");
        var picture = new SvgImportPicture
        {
            MinX = minX, MinY = minY, Width = _viewportWidth, Height = _viewportHeight, Root = built, Report = _report,
        };
        return Analyze(picture);
    }

    // ------------------------------------------------------------------ XML

    private sealed class Element(string name, Element? parent)
    {
        public string Name { get; } = name;
        public Element? Parent { get; } = parent;
        public Dictionary<string, string> Attributes { get; } = new(StringComparer.Ordinal);
        public List<Element> Children { get; } = [];
        public StringBuilder? Text { get; set; }
        public string? Attribute(string name) => Attributes.GetValueOrDefault(name);
        public string? Id => Attribute("id");
        public string? Href => Attribute("href") ?? Attribute("xlink:href");
    }

    private Element Parse(string svg)
    {
        var settings = new XmlReaderSettings
        {
            // Never fetch or expand a DTD or an external entity: SVG files often start with a DOCTYPE.
            DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true,
            MaxCharactersFromEntities = 1024, MaxCharactersInDocument = MaxInputLength + 1024,
        };
        using var reader = XmlReader.Create(new StringReader(svg), settings);
        Element? root = null;
        var stack = new Stack<Element?>();
        int nodes = 0;
        while (reader.Read())
        {
            if (++nodes % 4096 == 0) _token.ThrowIfCancellationRequested();
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                {
                    if (reader.Depth >= MaxDepth) throw new SvgImportException($"The SVG nests elements more than {MaxDepth} levels deep, which the importer does not read.");
                    var parent = stack.Count > 0 ? stack.Peek() : null;
                    // Inkscape's and Illustrator's own elements live in other namespaces and draw nothing.
                    bool svgElement = reader.NamespaceURI is "" or SvgNamespace && (stack.Count == 0 || parent is not null);
                    Element? element = null;
                    if (svgElement)
                    {
                        element = new Element(reader.LocalName, parent);
                        if (reader.MoveToFirstAttribute())
                        {
                            do
                            {
                                if (reader.NamespaceURI == "") element.Attributes[reader.LocalName] = reader.Value;
                                else if (reader.NamespaceURI == XlinkNamespace) element.Attributes["xlink:" + reader.LocalName] = reader.Value;
                            }
                            while (reader.MoveToNextAttribute());
                            reader.MoveToElement();
                        }
                        if (parent is null) root = element;
                        else parent.Children.Add(element);
                    }
                    if (!reader.IsEmptyElement) stack.Push(element);
                    break;
                }
                case XmlNodeType.EndElement:
                    stack.Pop();
                    break;
                case XmlNodeType.Text:
                case XmlNodeType.CDATA:
                    if (stack.Count > 0 && stack.Peek() is { Name: "style" } style) (style.Text ??= new()).Append(reader.Value);
                    break;
            }
        }
        return root ?? throw new SvgImportException("This is not SVG: there is no <svg> element.");
    }

    /// <summary>Ids, style sheets and the elements WPF cannot draw, from the whole document (definitions included).</summary>
    private void Index(Element element)
    {
        if (element.Id is { Length: > 0 } id) _ids.TryAdd(id, element);
        if (element.Name == "style" && element.Text is { } css && element.Attribute("type") is null or "text/css") _styles.Add(css.ToString());
        if (SkippedElements.Contains(element.Name))
        {
            _report.Skipped(element.Name.StartsWith("animate", StringComparison.Ordinal) || element.Name == "set" ? "animation" : element.Name);
            return;
        }
        if (!ContainerElements.Contains(element.Name) && !SilentElements.Contains(element.Name) && !IsShape(element.Name) && element.Name != "use")
        {
            _report.Skipped(element.Name);
            return;
        }
        foreach (var child in element.Children) Index(child);
    }

    private static bool IsShape(string name) => name is "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon";

    private void ReadViewport(Element root, out double minX, out double minY)
    {
        minX = minY = 0;
        var numbers = (root.Attribute("viewBox") ?? "").Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : double.NaN).ToArray();
        if (numbers.Length == 4 && numbers.All(double.IsFinite) && numbers[2] > 0 && numbers[3] > 0)
        {
            (minX, minY, _viewportWidth, _viewportHeight) = (numbers[0], numbers[1], numbers[2], numbers[3]);
        }
        else
        {
            if (root.Attribute("viewBox") is not null) _report.Note("The viewBox could not be read, so the picture uses its width and height.");
            var width = Length(root.Attribute("width"), Axis.None);
            var height = Length(root.Attribute("height"), Axis.None);
            if (width is > 0 && height is > 0) (_viewportWidth, _viewportHeight) = (width.Value, height.Value);
            else _report.Note("The SVG has no viewBox, width or height, so the picture is 300 by 150, as browsers draw it.");
        }
        if (root.Attribute("preserveAspectRatio") is not null) _report.Note("preserveAspectRatio is ignored: the picture scales as the element that shows it says.");
    }

    // ------------------------------------------------------------------ Styles

    /// <summary>The inherited presentation properties, as computed for one element.</summary>
    private sealed record Style(string Fill, string FillRule, double FillOpacity, string Stroke, string StrokeWidth, string LineCap, string LineJoin,
        double MiterLimit, string DashArray, string DashOffset, double StrokeOpacity, bool Visible, string? Color, string ClipRule)
    {
        public static Style Initial { get; } = new("black", "nonzero", 1, "none", "1", "butt", "miter", 4, "none", "0", 1, true, null, "nonzero");
    }

    /// <summary>Every property given for <paramref name="element"/>: presentation attributes, then matching rules, then its style attribute.</summary>
    private Dictionary<string, string> Specified(Element element)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in element.Attributes)
            if (StyleProperties.Contains(name)) result[name] = value.Trim();
        foreach (var (name, value) in _styles.Matching(element.Name, element.Id, element.Attribute("class"))) result[name] = value;
        foreach (var (name, value) in SvgImportStyleSheet.ParseDeclarations(element.Attribute("style"))) result[name] = value;
        return result;
    }

    private Style Inherit(Style parent, Dictionary<string, string> specified)
    {
        string Text(string name, string inherited) => specified.TryGetValue(name, out var value) && value != "inherit" ? value : inherited;
        double Number(string name, double inherited) => specified.TryGetValue(name, out var value) && value != "inherit" ? Fraction(value) ?? inherited : inherited;
        return new Style(
            Text("fill", parent.Fill), Text("fill-rule", parent.FillRule), Number("fill-opacity", parent.FillOpacity),
            Text("stroke", parent.Stroke), Text("stroke-width", parent.StrokeWidth), Text("stroke-linecap", parent.LineCap),
            Text("stroke-linejoin", parent.LineJoin),
            specified.TryGetValue("stroke-miterlimit", out var miter) && double.TryParse(miter, NumberStyles.Float, CultureInfo.InvariantCulture, out var limit) && limit >= 1 ? limit : parent.MiterLimit,
            Text("stroke-dasharray", parent.DashArray), Text("stroke-dashoffset", parent.DashOffset), Number("stroke-opacity", parent.StrokeOpacity),
            specified.TryGetValue("visibility", out var visibility) && visibility != "inherit" ? visibility is not ("hidden" or "collapse") : parent.Visible,
            specified.TryGetValue("color", out var color) && color != "inherit" ? color : parent.Color,
            Text("clip-rule", parent.ClipRule));
    }

    /// <summary>A number or a percentage as a fraction from 0 to 1, as the opacity properties take them.</summary>
    private static double? Fraction(string text)
    {
        text = text.Trim();
        bool percent = text.EndsWith('%');
        if (!double.TryParse(percent ? text[..^1] : text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value)) return null;
        return Math.Clamp(percent ? value / 100 : value, 0, 1);
    }

    private enum Axis { None, X, Y, Diagonal }

    /// <summary>A length in user units (96 per inch); percentages are of the viewport. Font-relative units are refused with a note.</summary>
    private double? Length(string? text, Axis axis)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        int end = text.Length;
        while (end > 0 && (char.IsAsciiLetter(text[end - 1]) || text[end - 1] == '%')) end--;
        // An exponent such as 1e3 ends in a digit, so only a trailing unit is cut off.
        var unit = text[end..].ToLowerInvariant();
        if (!double.TryParse(text.AsSpan(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value)) return null;
        double? factor = unit switch
        {
            "" or "px" => 1, "pt" => 96.0 / 72, "pc" => 16, "in" => 96, "cm" => 96 / 2.54, "mm" => 96 / 25.4, "q" => 96 / 101.6,
            "%" => axis switch
            {
                Axis.X => _viewportWidth / 100, Axis.Y => _viewportHeight / 100,
                Axis.Diagonal => Math.Sqrt((_viewportWidth * _viewportWidth + _viewportHeight * _viewportHeight) / 2) / 100,
                _ => null,
            },
            _ => null,
        };
        if (factor is null && unit == "%") return null; // a percentage of nothing, such as the root's width="100%"
        if (factor is null)
        {
            _report.Note(unit is "em" or "ex" or "rem" or "ch"
                ? $"Lengths in {unit} depend on a font and were left out; give them in px."
                : $"The length \"{text}\" could not be read and was left out.");
            return null;
        }
        return value * factor.Value;
    }

    // ------------------------------------------------------------------ Elements

    private SvgImportNode? Build(Element element, Style parentStyle, int depth)
    {
        _token.ThrowIfCancellationRequested();
        if (depth >= MaxDepth) throw new SvgImportException($"The SVG nests elements more than {MaxDepth} levels deep (counting what <use> repeats), which the importer does not read.");
        var specified = Specified(element);
        if (specified.GetValueOrDefault("display") == "none") return null;
        if (!ContainerElements.Contains(element.Name) && !IsShape(element.Name) && element.Name != "use") return null;
        // Opacity and the clip are settled first: an element they hide is not built, so it is not counted as converted.
        double opacity = specified.TryGetValue("opacity", out var opacityText) ? Fraction(opacityText) ?? 1 : 1;
        if (opacity <= 0) return null;
        SvgImportClip? clip = null;
        if (specified.TryGetValue("clip-path", out var clipText) && clipText != "none")
        {
            if (Reference(clipText) is not { } clipId) _report.Note($"The clip-path \"{Shorten(clipText)}\" could not be read and was left out.");
            else
            {
                clip = ResolveClip(clipId);
                if (clip is { Parts.Count: 0 }) return null; // an empty clip path hides the element
            }
        }
        var style = Inherit(parentStyle, specified);
        SvgImportNode? node;
        _building.Add(element);
        try
        {
            node = element.Name switch
            {
                "use" => BuildUse(element, style, depth),
                _ when ContainerElements.Contains(element.Name) => BuildGroup(element, element.Children, style, depth),
                _ => BuildShape(element, style),
            };
        }
        finally
        {
            _building.Remove(element);
        }
        if (node is null) return null;
        if (specified.TryGetValue("transform", out var transformText))
        {
            if (SvgImportMatrix.Parse(transformText) is { } transform) node.Transform = transform.Then(node.Transform);
            else _report.Note($"The transform \"{Shorten(transformText)}\" could not be read and was left out.");
        }
        node.Opacity = opacity;
        node.Clip = clip;
        return node;
    }

    private SvgImportGroup? BuildGroup(Element element, List<Element> children, Style style, int depth)
    {
        var group = new SvgImportGroup();
        if (element.Name == "svg" && element.Parent is not null)
        {
            // A nested svg places its content at x, y; its own viewport scaling is not reproduced.
            group.Transform = SvgImportMatrix.Translation(Length(element.Attribute("x"), Axis.X) ?? 0, Length(element.Attribute("y"), Axis.Y) ?? 0);
            if (element.Attribute("viewBox") is not null) _report.Note("The viewBox of a nested <svg> is ignored: its content is placed unscaled.");
        }
        foreach (var child in children)
            if (Build(child, style, depth + 1) is { } built) group.Children.Add(built);
        return group.Children.Count == 0 ? null : group;
    }

    private SvgImportNode? BuildUse(Element use, Style style, int depth)
    {
        var href = use.Href;
        if (string.IsNullOrWhiteSpace(href)) return null;
        if (!href.StartsWith('#'))
        {
            _report.Note($"<use> points outside the file ({Shorten(href)}); only references inside it are followed.");
            return null;
        }
        if (!_ids.TryGetValue(href[1..], out var target))
        {
            _report.Note($"<use> points to {href}, which is not in the file.");
            return null;
        }
        if (_building.Contains(target))
        {
            _report.Note($"<use> of {href} refers back to itself; the cycle was not followed.");
            return null;
        }
        Count(1);
        SvgImportNode? content;
        if (target.Name == "symbol")
        {
            if (target.Attribute("viewBox") is not null) _report.Note("The viewBox of a <symbol> is ignored: its content is placed unscaled.");
            _building.Add(target);
            try
            {
                content = BuildGroup(target, target.Children, Inherit(style, Specified(target)), depth + 1);
            }
            finally
            {
                _building.Remove(target);
            }
        }
        else content = Build(target, style, depth + 1);
        if (content is null) return null;
        var x = Length(use.Attribute("x"), Axis.X) ?? 0;
        var y = Length(use.Attribute("y"), Axis.Y) ?? 0;
        var group = new SvgImportGroup { Transform = SvgImportMatrix.Translation(x, y) };
        group.Children.Add(content);
        return group;
    }

    private SvgImportShape? BuildShape(Element element, Style style)
    {
        if (!style.Visible) return null;
        var kind = SvgImportShapeKind.Path;
        (double X, double Y, double Width, double Height, double RadiusX, double RadiusY) box = default;
        List<SvgImportSegment>? segments = ShapeSegments(element, ref kind, ref box);
        if (segments is null || segments.Count == 0) return null;
        var fill = element.Name == "line" ? null : ResolvePaint(style.Fill, style.FillOpacity, style);
        var stroke = ResolveStroke(style);
        if (fill is null && stroke is null) return null;
        Count(segments.Count);
        _report.Converted(element.Name);
        return new SvgImportShape
        {
            Element = element.Name, Kind = kind, Segments = segments, Box = box, Fill = fill, Stroke = stroke,
            EvenOdd = style.FillRule.Trim() == "evenodd",
        };
    }

    /// <summary>The outline of a shape element, or null when it draws nothing (a zero size, missing data).</summary>
    private List<SvgImportSegment>? ShapeSegments(Element element, ref SvgImportShapeKind kind, ref (double X, double Y, double Width, double Height, double RadiusX, double RadiusY) box)
    {
        switch (element.Name)
        {
            case "path":
            {
                var segments = SvgImportPathData.Parse(element.Attribute("d"), out var error);
                if (error is not null) _report.Note($"The path data of {Describe(element)} {error}; the part before it was kept.");
                return segments;
            }
            case "rect":
            {
                double x = Length(element.Attribute("x"), Axis.X) ?? 0, y = Length(element.Attribute("y"), Axis.Y) ?? 0;
                double width = Length(element.Attribute("width"), Axis.X) ?? 0, height = Length(element.Attribute("height"), Axis.Y) ?? 0;
                if (width <= 0 || height <= 0) return null;
                double? rx = Length(element.Attribute("rx"), Axis.X), ry = Length(element.Attribute("ry"), Axis.Y);
                if (rx is < 0) rx = null;
                if (ry is < 0) ry = null;
                double radiusX = Math.Min(rx ?? ry ?? 0, width / 2), radiusY = Math.Min(ry ?? rx ?? 0, height / 2);
                kind = SvgImportShapeKind.Rectangle;
                box = (x, y, width, height, radiusX, radiusY);
                return SvgImportPathData.Rectangle(x, y, width, height, radiusX, radiusY);
            }
            case "circle":
            case "ellipse":
            {
                double cx = Length(element.Attribute("cx"), Axis.X) ?? 0, cy = Length(element.Attribute("cy"), Axis.Y) ?? 0;
                double rx, ry;
                if (element.Name == "circle") rx = ry = Length(element.Attribute("r"), Axis.Diagonal) ?? 0;
                else
                {
                    double? x = Length(element.Attribute("rx"), Axis.X), y = Length(element.Attribute("ry"), Axis.Y);
                    rx = x ?? y ?? 0;
                    ry = y ?? x ?? 0;
                }
                if (rx <= 0 || ry <= 0) return null;
                kind = SvgImportShapeKind.Ellipse;
                box = (cx - rx, cy - ry, 2 * rx, 2 * ry, rx, ry);
                return SvgImportPathData.Ellipse(cx, cy, rx, ry);
            }
            case "line":
                kind = SvgImportShapeKind.Line;
                return SvgImportPathData.Line(Length(element.Attribute("x1"), Axis.X) ?? 0, Length(element.Attribute("y1"), Axis.Y) ?? 0,
                    Length(element.Attribute("x2"), Axis.X) ?? 0, Length(element.Attribute("y2"), Axis.Y) ?? 0);
            default:
            {
                var segments = SvgImportPathData.Polyline(element.Attribute("points"), element.Name == "polygon", out var odd);
                if (odd) _report.Note($"The points of {Describe(element)} have an odd count; the last number was dropped.");
                return segments.Count(segment => segment.Command != 'Z') < 2 ? null : segments;
            }
        }
    }

    private void Count(int segments)
    {
        _segments += Math.Max(1, segments);
        if (_segments > MaxSegments)
            throw new SvgImportException($"The SVG has more than 200,000 path segments (counting what <use> repeats), which is more than the importer converts. Simplify it in a vector editor first.");
    }

    // ------------------------------------------------------------------ Paint

    private SvgImportPaint? ResolvePaint(string value, double opacity, Style style)
    {
        value = value.Trim();
        if (value is "none" or "") return null;
        if (value.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            int close = value.IndexOf(')');
            var fallback = close > 0 ? value[(close + 1)..].Trim() : "";
            if (Reference(value) is { } id && _ids.TryGetValue(id, out var target) && target.Name is "linearGradient" or "radialGradient")
            {
                var gradient = ResolveGradient(id);
                if (gradient is null || gradient.Stops.Count == 0) return null;
                if (gradient.Stops.Count == 1 || gradient.Stops.All(stop => stop.Color == gradient.Stops[0].Color))
                    return new SvgImportPaint(gradient.Stops[0].Color.WithOpacity(opacity));
                _usedGradients.Add(id);
                return new SvgImportPaint(SvgImportColor.Black, gradient, opacity);
            }
            if (fallback.Length > 0 && fallback != "none") return ResolvePaint(fallback, opacity, style);
            if (Reference(value) is { } missing && !_ids.ContainsKey(missing)) _report.Note($"The paint {Shorten(value)} points to an element that is not in the file; it was drawn as none.");
            return null;
        }
        if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
        {
            if (style.Color is { } colorText && !colorText.Equals("currentColor", StringComparison.OrdinalIgnoreCase) && SvgImportColor.Parse(colorText) is { } current)
                return new SvgImportPaint(current.WithOpacity(opacity));
            _report.Note("currentColor is drawn black: the picture does not say what the current colour is. Take the colour from Foreground instead where it applies.");
            return new SvgImportPaint(SvgImportColor.Black.WithOpacity(opacity));
        }
        // An ICC colour after the sRGB fallback (#fff icc-color(…)) is ignored.
        var colorPart = value.Contains("icc-color", StringComparison.OrdinalIgnoreCase) ? value.Split(' ', 2)[0] : value;
        if (SvgImportColor.Parse(colorPart) is { } color) return new SvgImportPaint(color.WithOpacity(opacity));
        _report.Note($"The colour \"{Shorten(value)}\" could not be read and was drawn as none.");
        return null;
    }

    private SvgImportStroke? ResolveStroke(Style style)
    {
        if (ResolvePaint(style.Stroke, style.StrokeOpacity, style) is not { } paint) return null;
        var width = Length(style.StrokeWidth, Axis.Diagonal) ?? 1;
        if (width <= 0) return null;
        var cap = style.LineCap.Trim() switch { "round" => "Round", "square" => "Square", _ => "Flat" };
        var join = style.LineJoin.Trim() switch { "round" => "Round", "bevel" => "Bevel", _ => "Miter" };
        double[] dashes = [];
        if (style.DashArray.Trim() is not ("none" or ""))
        {
            var parts = style.DashArray.Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(part => Length(part, Axis.Diagonal)).ToList();
            if (parts.All(part => part is >= 0) && parts.Sum(part => part!.Value) > 0)
            {
                dashes = [.. parts.Select(part => part!.Value)];
                if (dashes.Length % 2 == 1) dashes = [.. dashes, .. dashes]; // SVG repeats an odd list to make it even
            }
        }
        var offset = dashes.Length > 0 ? Length(style.DashOffset, Axis.Diagonal) ?? 0 : 0;
        return new SvgImportStroke(paint, width, cap, join, style.MiterLimit, dashes, offset);
    }

    private SvgImportGradient? ResolveGradient(string id)
    {
        if (_gradients.TryGetValue(id, out var cached)) return cached;
        _gradients[id] = null; // a gradient that reaches itself through href resolves to nothing
        var element = _ids[id];
        // The chain of href references, nearest first; attributes and stops come from the first gradient that has them.
        var chain = new List<Element>();
        for (var current = element; current is not null && current.Name is "linearGradient" or "radialGradient" && !chain.Contains(current);)
        {
            chain.Add(current);
            current = current.Href is { Length: > 1 } href && href[0] == '#' ? _ids.GetValueOrDefault(href[1..]) : null;
        }
        string? Attribute(string name) => chain.Select(item => item.Attribute(name)).FirstOrDefault(value => value is not null);
        bool radial = element.Name == "radialGradient";
        bool userSpace = Attribute("gradientUnits")?.Trim() == "userSpaceOnUse";
        double Coordinate(string name, Axis axis, double fallback)
        {
            var text = Attribute(name)?.Trim();
            if (string.IsNullOrEmpty(text)) return fallback;
            if (userSpace) return Length(text, axis) ?? fallback;
            bool percent = text.EndsWith('%');
            return double.TryParse(percent ? text[..^1] : text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
                ? percent ? value / 100 : value
                : fallback;
        }
        double Percent(double fraction, Axis axis) => userSpace ? fraction * axis switch { Axis.X => _viewportWidth, Axis.Y => _viewportHeight, _ => Math.Sqrt((_viewportWidth * _viewportWidth + _viewportHeight * _viewportHeight) / 2) } : fraction;
        var transform = SvgImportMatrix.Identity;
        if (Attribute("gradientTransform") is { } transformText)
        {
            if (SvgImportMatrix.Parse(transformText) is { } parsed) transform = parsed;
            else _report.Note($"The gradientTransform of #{id} could not be read and was left out.");
        }
        var spread = Attribute("spreadMethod")?.Trim() switch { "reflect" => "Reflect", "repeat" => "Repeat", _ => "Pad" };
        var stopsOwner = chain.FirstOrDefault(item => item.Children.Any(child => child.Name == "stop"));
        var stops = new List<SvgImportStop>();
        double last = 0;
        foreach (var stop in stopsOwner?.Children.Where(child => child.Name == "stop") ?? [])
        {
            var specified = Specified(stop);
            var offsetText = stop.Attribute("offset") ?? "0";
            var offset = Math.Clamp(Fraction(offsetText) ?? 0, 0, 1);
            // Offsets never go back (SVG 1.1 13.2.4).
            last = Math.Max(last, offset);
            var colorText = specified.GetValueOrDefault("stop-color", "black");
            var color = colorText.Equals("currentColor", StringComparison.OrdinalIgnoreCase)
                ? SvgImportColor.Parse(specified.GetValueOrDefault("color")) ?? SvgImportColor.Black
                : SvgImportColor.Parse(colorText) ?? SvgImportColor.Black;
            stops.Add(new SvgImportStop(last, color.WithOpacity(Fraction(specified.GetValueOrDefault("stop-opacity", "1")) ?? 1)));
        }
        var gradient = new SvgImportGradient(id, radial, userSpace, transform, spread, stops);
        if (radial)
        {
            var cx = Coordinate("cx", Axis.X, Percent(0.5, Axis.X));
            var cy = Coordinate("cy", Axis.Y, Percent(0.5, Axis.Y));
            gradient = gradient with { Cx = cx, Cy = cy, R = Coordinate("r", Axis.Diagonal, Percent(0.5, Axis.Diagonal)), Fx = Coordinate("fx", Axis.X, cx), Fy = Coordinate("fy", Axis.Y, cy) };
        }
        else
            gradient = gradient with
            {
                X1 = Coordinate("x1", Axis.X, 0), Y1 = Coordinate("y1", Axis.Y, 0),
                X2 = Coordinate("x2", Axis.X, Percent(1, Axis.X)), Y2 = Coordinate("y2", Axis.Y, 0),
            };
        _gradients[id] = gradient;
        return gradient;
    }

    private SvgImportClip? ResolveClip(string id)
    {
        if (_clips.TryGetValue(id, out var cached)) return cached;
        _clips[id] = null;
        if (!_ids.TryGetValue(id, out var clipPath) || clipPath.Name != "clipPath")
        {
            _report.Note($"The clip path #{id} is not in the file; the element is drawn unclipped.");
            return null;
        }
        if (clipPath.Attribute("clipPathUnits")?.Trim() == "objectBoundingBox")
        {
            _report.Note($"The clip path #{id} is sized to the bounding box (clipPathUnits=\"objectBoundingBox\"), which is not converted; the element is drawn unclipped.");
            return null;
        }
        var clipTransform = SvgImportMatrix.Parse(clipPath.Attribute("transform")) ?? SvgImportMatrix.Identity;
        var parts = new List<SvgImportClipPart>();
        var inheritedRule = Specified(clipPath).GetValueOrDefault("clip-rule") ?? "nonzero";
        foreach (var child in clipPath.Children)
        {
            var element = child;
            var rule = Specified(child).GetValueOrDefault("clip-rule") ?? inheritedRule;
            var transform = clipTransform.Then(SvgImportMatrix.Parse(child.Attribute("transform")) ?? SvgImportMatrix.Identity);
            if (child.Name == "use" && child.Href is { Length: > 1 } href && href[0] == '#' && _ids.TryGetValue(href[1..], out var target) && IsShape(target.Name))
            {
                transform = transform.Then(SvgImportMatrix.Translation(Length(child.Attribute("x"), Axis.X) ?? 0, Length(child.Attribute("y"), Axis.Y) ?? 0))
                    .Then(SvgImportMatrix.Parse(target.Attribute("transform")) ?? SvgImportMatrix.Identity);
                element = target;
            }
            if (!IsShape(element.Name))
            {
                if (!SilentElements.Contains(element.Name)) _report.Note($"The clip path #{id} holds a <{element.Name}>, which was left out of the clip.");
                continue;
            }
            var specified = Specified(element);
            if (specified.GetValueOrDefault("display") == "none" || specified.GetValueOrDefault("visibility") is "hidden" or "collapse") continue;
            var kind = SvgImportShapeKind.Path;
            (double, double, double, double, double, double) box = default;
            if (ShapeSegments(element, ref kind, ref box) is not { Count: > 0 } outline) continue;
            Count(outline.Count);
            // Each child keeps its own rule: SVG unions the children's regions, it does not fill their outlines together.
            rule = ReferenceEquals(element, child) ? rule : specified.GetValueOrDefault("clip-rule") ?? rule;
            parts.Add(new SvgImportClipPart(SvgImportPathData.Transform(outline, transform), rule.Trim() == "evenodd"));
        }
        var clip = new SvgImportClip(parts);
        if (parts.Count > 0) _report.Converted("clipPath");
        _clips[id] = clip;
        return clip;
    }

    /// <summary>The id in <c>url(#id)</c> or <c>url("#id")</c>.</summary>
    private static string? Reference(string value)
    {
        int open = value.IndexOf('('), close = value.IndexOf(')');
        if (open < 0 || close < open) return null;
        var inner = value[(open + 1)..close].Trim().Trim('"', '\'');
        return inner.Length > 1 && inner[0] == '#' ? inner[1..] : null;
    }

    private static string Describe(Element element) => element.Id is { Length: > 0 } id ? $"<{element.Name} id=\"{Shorten(id)}\">" : $"a <{element.Name}>";

    private static string Shorten(string text) => text.Length <= 60 ? text : text[..57] + "…";

    // ------------------------------------------------------------------ What the writers may offer

    /// <summary>
    /// True when two of the boxes may share area. SVG fills each element on its own, but one geometry fills its figures
    /// together: where two overlap, even-odd leaves a hole and nonzero can cancel two outlines wound opposite ways (a mirror
    /// reverses the winding). Shapes whose boxes are apart draw the same either way. Past a budget of comparisons the
    /// answer is yes, which only withholds the path data.
    /// </summary>
    private static bool MayOverlap(List<SvgImportBounds> boxes)
    {
        if (boxes.Count < 2) return false;
        boxes.Sort((a, b) => a.MinX.CompareTo(b.MinX));
        var budget = 10_000_000;
        for (int i = 0; i < boxes.Count; i++)
            for (int j = i + 1; j < boxes.Count && boxes[j].MinX < boxes[i].MaxX; j++)
            {
                if (--budget < 0 || boxes[i].Overlaps(boxes[j])) return true;
            }
        return false;
    }

    private static SvgImportPicture Analyze(SvgImportPicture picture)
    {
        var colors = new HashSet<SvgImportColor>();
        SvgImportColor? first = null;
        var fillColors = new HashSet<SvgImportColor>();
        bool gradients = false, strokes = false, effects = false, any = false;
        var rules = new HashSet<bool>();
        var boxes = new List<SvgImportBounds>();
        void Walk(SvgImportNode node, SvgImportMatrix outer)
        {
            var matrix = outer.Then(node.Transform);
            // Transforms are applied to the numbers of a combined geometry; opacity and clips cannot be.
            effects |= node.Opacity < 1 || node.Clip is not null;
            if (node is SvgImportGroup group)
            {
                foreach (var child in group.Children) Walk(child, matrix);
                return;
            }
            var shape = (SvgImportShape)node;
            any = true;
            foreach (var paint in new[] { shape.Fill, shape.Stroke?.Paint })
            {
                if (paint is null) continue;
                if (paint.Gradient is not null) gradients = true;
                else if (colors.Add(paint.Color)) first ??= paint.Color;
            }
            if (shape.Stroke is not null) strokes = true;
            if (shape.Fill is { Gradient: null } fill)
            {
                fillColors.Add(fill.Color);
                rules.Add(shape.EvenOdd);
                if (SvgImportPathData.Bounds(shape.Segments, matrix) is { } box) boxes.Add(box);
            }
        }
        Walk(picture.Root, SvgImportMatrix.Identity);
        string? pathData = !any ? "the picture draws nothing"
            : strokes ? "it has strokes"
            : gradients ? "it has gradients"
            : fillColors.Count > 1 ? $"it has {fillColors.Count} fill colours"
            : effects ? "parts of it are clipped or partly transparent"
            : rules.Count > 1 ? "its parts use different fill rules"
            : MayOverlap(boxes) ? "two of its shapes may overlap"
            : null;
        string? foreground = !any ? "the picture draws nothing"
            : gradients ? "it has gradients"
            : colors.Count > 1 ? $"it has {colors.Count} colours"
            : first!.Value.A != 255 ? "its colour is partly transparent"
            : null;
        return new SvgImportPicture
        {
            MinX = picture.MinX, MinY = picture.MinY, Width = picture.Width, Height = picture.Height, Root = picture.Root, Report = picture.Report,
            PathDataUnavailableReason = pathData, ForegroundUnavailableReason = foreground,
            SingleColor = foreground is null ? first : null,
        };
    }
}
