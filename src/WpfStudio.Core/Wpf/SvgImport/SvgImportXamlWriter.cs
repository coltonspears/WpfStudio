using System.Text;

namespace WpfStudio.Core.Wpf.SvgImport;

/// <summary>
/// Writes a <see cref="SvgImportPicture"/> as XAML text in one of three forms. Transforms are kept as one
/// <c>MatrixTransform</c> per element or group (written as its six numbers), so strokes and gradients scale exactly as SVG
/// scales them; only the single combined geometry of the path-data form has its transforms applied to the numbers.
/// The output is deterministic, indented by two spaces, and well-formed XML once the <c>x</c> prefix is declared, as it
/// is in every XAML file.
/// </summary>
public static class SvgImportXamlWriter
{
    public const string ForegroundBinding = "{Binding Foreground, RelativeSource={RelativeSource AncestorType=Control}}";
    private const string MarkupCompatibilityNamespace = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private const string PresentationOptionsNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation/options";

    public static string Write(SvgImportPicture picture, SvgImportSettings settings, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(settings);
        var context = new Context(Math.Clamp(settings.Decimals, 0, 4), token);
        var root = settings.Output switch
        {
            SvgImportOutput.Viewbox => WriteViewbox(picture, settings, context),
            SvgImportOutput.PathData => WritePathData(picture, settings, context),
            _ => WriteDrawingImage(picture, settings, context),
        };
        var builder = new StringBuilder();
        root.Write(builder, 0);
        return builder.ToString();
    }

    private sealed class Context(int decimals, CancellationToken token)
    {
        private int _nodes;
        public int Decimals { get; } = decimals;
        public string Number(double value) => SvgImportNumbers.Format(value, Decimals);
        /// <summary>Ratios (opacity, offsets, matrix factors, bounding-box fractions) need more places than coordinates.</summary>
        public string Ratio(double value) => SvgImportNumbers.Format(value, Math.Clamp(Decimals + 2, 3, 6));
        /// <summary>Thickness and dashes: two places at least, so a hairline never rounds to nothing.</summary>
        public string Measure(double value) => SvgImportNumbers.Format(value, Math.Max(Decimals, 2));
        public string Point(double x, double y) => Number(x) + "," + Number(y);
        public string Matrix(SvgImportMatrix m) => string.Join(",", Ratio(m.A), Ratio(m.B), Ratio(m.C), Ratio(m.D), Number(m.E), Number(m.F));

        public void Tick()
        {
            if (++_nodes % 256 == 0) token.ThrowIfCancellationRequested();
        }
    }

    // ------------------------------------------------------------------ DrawingImage

    private static Node WriteDrawingImage(SvgImportPicture picture, SvgImportSettings settings, Context context)
    {
        var image = new Node("DrawingImage").Set("x:Key", settings.ResourceKey);
        if (settings.Freeze)
            image.Set("xmlns:mc", MarkupCompatibilityNamespace).Set("xmlns:PresentationOptions", PresentationOptionsNamespace)
                .Set("mc:Ignorable", "PresentationOptions").Set("PresentationOptions:Freeze", "True");
        var frame = Frame(picture, context);
        // The clip keeps drawing inside the viewBox, as SVG does; the transparent rectangle keeps the viewBox's empty margins
        // in the image's size, so an icon with padding lines up with its neighbours.
        var group = new Node("DrawingGroup").Set("ClipGeometry", frame);
        if (picture.MinX != 0 || picture.MinY != 0) group.Set("Transform", context.Matrix(SvgImportMatrix.Translation(-picture.MinX, -picture.MinY)));
        group.Add(new Node("GeometryDrawing").Set("Brush", "Transparent").Set("Geometry", frame));
        Drawing(picture.Root, group, context);
        return image.Add(new Node("DrawingImage.Drawing").Add(group));
    }

    private static string Frame(SvgImportPicture picture, Context context) =>
        SvgImportPathData.Write(SvgImportPathData.Rectangle(picture.MinX, picture.MinY, picture.Width, picture.Height, 0, 0), context.Decimals, evenOdd: true);

    private static void Drawing(SvgImportNode node, Node parent, Context context)
    {
        context.Tick();
        var target = parent;
        if (node.HasEffects)
        {
            target = new Node("DrawingGroup");
            if (node.Opacity < 1) target.Set("Opacity", context.Ratio(node.Opacity));
            if (!node.Transform.IsIdentity) target.Set("Transform", context.Matrix(node.Transform));
            if (node.Clip is { } clip) Clip(target, "ClipGeometry", clip, context);
        }
        if (node is SvgImportGroup group)
            foreach (var child in group.Children) Drawing(child, target, context);
        else
        {
            var shape = (SvgImportShape)node;
            var drawing = new Node("GeometryDrawing");
            if (shape.Fill is { } fill) Paint(drawing, "Brush", fill, context);
            drawing.Set("Geometry", SvgImportPathData.Write(shape.Segments, context.Decimals, shape.EvenOdd));
            if (shape.Stroke is { } stroke)
            {
                var pen = new Node("Pen");
                Paint(pen, "Brush", stroke.Paint, context);
                pen.Set("Thickness", context.Measure(stroke.Width));
                if (stroke.Cap != "Flat") pen.Set("StartLineCap", stroke.Cap).Set("EndLineCap", stroke.Cap);
                // WPF draws dash ends square unless told otherwise; SVG gives them the line cap.
                if (stroke.Dashes.Length > 0 && stroke.Cap != "Square") pen.Set("DashCap", stroke.Cap);
                if (stroke.Join != "Miter") pen.Set("LineJoin", stroke.Join);
                else if (stroke.MiterLimit != 10) pen.Set("MiterLimit", context.Measure(stroke.MiterLimit));
                if (stroke.Dashes.Length > 0)
                {
                    var dash = new Node("DashStyle").Set("Dashes", Dashes(stroke, context));
                    if (stroke.DashOffset != 0) dash.Set("Offset", context.Measure(stroke.DashOffset / stroke.Width));
                    pen.Add(new Node("Pen.DashStyle").Add(dash));
                }
                drawing.Add(new Node("GeometryDrawing.Pen").Add(pen));
            }
            target.Add(drawing);
        }
        if (!ReferenceEquals(target, parent) && target.HasChildren) parent.Add(target);
    }

    /// <summary>WPF dash lengths are multiples of the stroke's thickness; SVG's are lengths.</summary>
    private static string Dashes(SvgImportStroke stroke, Context context) => string.Join(" ", stroke.Dashes.Select(dash => context.Measure(dash / stroke.Width)));

    /// <summary>A solid colour as an attribute, a gradient as a property element.</summary>
    private static void Paint(Node element, string property, SvgImportPaint paint, Context context, string? solidOverride = null)
    {
        if (paint.Gradient is not { } gradient)
        {
            element.Set(property, solidOverride ?? paint.Color.ToXaml());
            return;
        }
        string Coordinate(double value) => gradient.UserSpace ? context.Number(value) : context.Ratio(value);
        string Pair(double x, double y) => Coordinate(x) + "," + Coordinate(y);
        var brush = new Node(gradient.Radial ? "RadialGradientBrush" : "LinearGradientBrush");
        if (gradient.Radial)
        {
            brush.Set("Center", Pair(gradient.Cx, gradient.Cy));
            // Always written: WPF's default origin is 0.5,0.5, which is the centre only in bounding-box units.
            brush.Set("GradientOrigin", Pair(gradient.Fx, gradient.Fy));
            brush.Set("RadiusX", Coordinate(gradient.R)).Set("RadiusY", Coordinate(gradient.R));
        }
        else brush.Set("StartPoint", Pair(gradient.X1, gradient.Y1)).Set("EndPoint", Pair(gradient.X2, gradient.Y2));
        if (gradient.UserSpace) brush.Set("MappingMode", "Absolute");
        if (gradient.Spread != "Pad") brush.Set("SpreadMethod", gradient.Spread);
        if (paint.Opacity < 1) brush.Set("Opacity", context.Ratio(paint.Opacity));
        // In bounding-box units SVG's gradientTransform works in the box's 0..1 space, which is WPF's RelativeTransform.
        if (!gradient.Transform.IsIdentity)
            brush.Set(gradient.UserSpace ? "Transform" : "RelativeTransform", gradient.UserSpace ? context.Matrix(gradient.Transform)
                : string.Join(",", context.Ratio(gradient.Transform.A), context.Ratio(gradient.Transform.B), context.Ratio(gradient.Transform.C),
                    context.Ratio(gradient.Transform.D), context.Ratio(gradient.Transform.E), context.Ratio(gradient.Transform.F)));
        foreach (var stop in gradient.Stops)
            brush.Add(new Node("GradientStop").Set("Color", stop.Color.ToXaml()).Set("Offset", context.Ratio(stop.Offset)));
        element.Add(new Node(element.Name + "." + property).Add(brush));
    }

    // ------------------------------------------------------------------ Viewbox

    private static Node WriteViewbox(SvgImportPicture picture, SvgImportSettings settings, Context context)
    {
        var canvas = new Node("Canvas").Set("Width", context.Number(picture.Width)).Set("Height", context.Number(picture.Height)).Set("ClipToBounds", "True");
        var content = canvas;
        if (picture.MinX != 0 || picture.MinY != 0)
        {
            content = new Node("Canvas").Set("RenderTransform", context.Matrix(SvgImportMatrix.Translation(-picture.MinX, -picture.MinY)));
            canvas.Add(content);
        }
        var foreground = settings.UseForeground && picture.ForegroundUnavailableReason is null ? picture.SingleColor : null;
        Element(picture.Root, content, context, foreground);
        return new Node("Viewbox").Add(canvas);
    }

    private static void Element(SvgImportNode node, Node parent, Context context, SvgImportColor? foreground)
    {
        context.Tick();
        if (node is SvgImportGroup group)
        {
            var target = parent;
            if (group.HasEffects)
            {
                target = new Node("Canvas");
                Effects(target, group, context);
            }
            foreach (var child in group.Children) Element(child, target, context, foreground);
            if (!ReferenceEquals(target, parent) && target.HasChildren) parent.Add(target);
            return;
        }
        var shape = (SvgImportShape)node;
        // Rectangle, Ellipse and Line sit at their own layout position, so a transform, a clip or a gradient in user space
        // would be offset; those shapes are written as a Path, whose coordinates are the canvas's.
        bool native = shape.Kind != SvgImportShapeKind.Path && !shape.HasEffects && shape.Fill?.Gradient is not { UserSpace: true }
            && shape.Stroke?.Paint.Gradient is not { UserSpace: true };
        var stroke = shape.Stroke;
        var inset = native && stroke is not null ? stroke.Width / 2 : 0; // WPF draws a Rectangle's or Ellipse's stroke inside its bounds
        Node element;
        if (native && shape.Kind == SvgImportShapeKind.Line)
        {
            var (start, end) = (shape.Segments[0].Values, shape.Segments[1].Values);
            element = new Node("Line").Set("X1", context.Number(start[0])).Set("Y1", context.Number(start[1])).Set("X2", context.Number(end[0])).Set("Y2", context.Number(end[1]));
        }
        else if (native)
        {
            var box = shape.Box;
            element = new Node(shape.Kind == SvgImportShapeKind.Rectangle ? "Rectangle" : "Ellipse")
                .Set("Canvas.Left", context.Number(box.X - inset)).Set("Canvas.Top", context.Number(box.Y - inset))
                .Set("Width", context.Number(box.Width + 2 * inset)).Set("Height", context.Number(box.Height + 2 * inset));
            if (shape.Kind == SvgImportShapeKind.Rectangle && box.RadiusX > 0 && box.RadiusY > 0)
                element.Set("RadiusX", context.Number(box.RadiusX)).Set("RadiusY", context.Number(box.RadiusY));
        }
        else element = new Node("Path").Set("Data", SvgImportPathData.Write(shape.Segments, context.Decimals, shape.EvenOdd));
        if (shape.Fill is { } fill) Paint(element, "Fill", fill, context, Bound(fill, foreground));
        if (stroke is not null)
        {
            Paint(element, "Stroke", stroke.Paint, context, Bound(stroke.Paint, foreground));
            element.Set("StrokeThickness", context.Measure(stroke.Width));
            if (stroke.Cap != "Flat") element.Set("StrokeStartLineCap", stroke.Cap).Set("StrokeEndLineCap", stroke.Cap);
            if (stroke.Dashes.Length > 0 && stroke.Cap != "Square") element.Set("StrokeDashCap", stroke.Cap);
            if (stroke.Join != "Miter") element.Set("StrokeLineJoin", stroke.Join);
            else if (stroke.MiterLimit != 10) element.Set("StrokeMiterLimit", context.Measure(stroke.MiterLimit));
            if (stroke.Dashes.Length > 0)
            {
                element.Set("StrokeDashArray", Dashes(stroke, context));
                if (stroke.DashOffset != 0) element.Set("StrokeDashOffset", context.Measure(stroke.DashOffset / stroke.Width));
            }
        }
        Effects(element, shape, context);
        parent.Add(element);
    }

    private static string? Bound(SvgImportPaint paint, SvgImportColor? foreground) =>
        foreground is { } color && paint.Gradient is null && paint.Color == color ? ForegroundBinding : null;

    private static void Effects(Node element, SvgImportNode node, Context context)
    {
        if (node.Opacity < 1) element.Set("Opacity", context.Ratio(node.Opacity));
        if (!node.Transform.IsIdentity) element.Set("RenderTransform", context.Matrix(node.Transform));
        if (node.Clip is { } clip) Clip(element, "Clip", clip, context);
    }

    /// <summary>
    /// A clip path as path markup when one geometry draws it exactly: a single part, or parts with one rule whose boxes are
    /// apart. Otherwise a union of CombinedGeometry, each part with its own rule (parts that overlap would cancel under
    /// even-odd, or under nonzero when wound opposite ways, if filled together).
    /// </summary>
    private static void Clip(Node element, string property, SvgImportClip clip, Context context)
    {
        var parts = clip.Parts;
        bool oneRule = parts.All(part => part.EvenOdd == parts[0].EvenOdd);
        if (parts.Count == 1 || oneRule && !Overlap(parts))
        {
            element.Set(property, SvgImportPathData.Write([.. parts.SelectMany(part => part.Segments)], context.Decimals, parts[0].EvenOdd));
            return;
        }
        object Union(int start, int count)
        {
            if (count == 1) return SvgImportPathData.Write(parts[start].Segments, context.Decimals, parts[start].EvenOdd);
            var half = count / 2;
            var union = new Node("CombinedGeometry").Set("GeometryCombineMode", "Union");
            foreach (var (name, operand) in new[] { ("Geometry1", Union(start, half)), ("Geometry2", Union(start + half, count - half)) })
            {
                if (operand is string markup) union.Set(name, markup);
                else union.Add(new Node("CombinedGeometry." + name).Add((Node)operand));
            }
            return union;
        }
        element.Add(new Node(element.Name + "." + property).Add((Node)Union(0, parts.Count)));
    }

    private static bool Overlap(IReadOnlyList<SvgImportClipPart> parts)
    {
        var boxes = parts.Select(part => SvgImportPathData.Bounds(part.Segments, SvgImportMatrix.Identity)).OfType<SvgImportBounds>().ToList();
        for (int i = 0; i < boxes.Count; i++)
            for (int j = i + 1; j < boxes.Count; j++)
                if (boxes[i].Overlaps(boxes[j])) return true;
        return false;
    }

    // ------------------------------------------------------------------ Path data

    private static Node WritePathData(SvgImportPicture picture, SvgImportSettings settings, Context context)
    {
        if (picture.PathDataUnavailableReason is { } reason) throw new InvalidOperationException("Path data only is not available: " + reason + ".");
        var segments = new List<SvgImportSegment>();
        bool evenOdd = false;
        void Collect(SvgImportNode node, SvgImportMatrix outer)
        {
            context.Tick();
            var matrix = outer.Then(node.Transform);
            if (node is SvgImportGroup group)
            {
                foreach (var child in group.Children) Collect(child, matrix);
                return;
            }
            var shape = (SvgImportShape)node;
            evenOdd = shape.EvenOdd;
            segments.AddRange(SvgImportPathData.Transform(shape.Segments, matrix));
        }
        Collect(picture.Root, SvgImportMatrix.Translation(-picture.MinX, -picture.MinY));
        return new Node("Geometry").Set("x:Key", settings.ResourceKey).Text(SvgImportPathData.Write(segments, context.Decimals, evenOdd));
    }

    // ------------------------------------------------------------------ A minimal XML writer

    /// <summary>An element with attributes in the order they were set, written indented by two spaces.</summary>
    private sealed class Node(string name)
    {
        private readonly List<KeyValuePair<string, string>> _attributes = [];
        private readonly List<Node> _children = [];
        private string? _text;

        public string Name { get; } = name;
        public bool HasChildren => _children.Count > 0;

        public Node Set(string attribute, string? value)
        {
            if (!string.IsNullOrEmpty(value)) _attributes.Add(new(attribute, value)); // never an empty attribute
            return this;
        }

        public Node Add(Node child)
        {
            _children.Add(child);
            return this;
        }

        public Node Text(string text)
        {
            _text = text;
            return this;
        }

        public void Write(StringBuilder builder, int depth)
        {
            builder.Append(' ', depth * 2).Append('<').Append(Name);
            foreach (var (attribute, value) in _attributes) Escape(builder.Append(' ').Append(attribute).Append("=\""), value, attribute: true).Append('"');
            if (_children.Count == 0 && _text is null)
            {
                builder.Append(" />");
                return;
            }
            builder.Append('>');
            if (_text is not null) Escape(builder, _text, attribute: false);
            else
            {
                foreach (var child in _children)
                {
                    builder.Append('\n');
                    child.Write(builder, depth + 1);
                }
                builder.Append('\n').Append(' ', depth * 2);
            }
            builder.Append("</").Append(Name).Append('>');
        }

        private static StringBuilder Escape(StringBuilder builder, string text, bool attribute)
        {
            foreach (var c in text)
            {
                switch (c)
                {
                    case '&':
                        builder.Append("&amp;");
                        break;
                    case '<':
                        builder.Append("&lt;");
                        break;
                    case '>':
                        builder.Append("&gt;");
                        break;
                    case '"' when attribute:
                        builder.Append("&quot;");
                        break;
                    case '\n' when attribute:
                        builder.Append("&#xA;");
                        break;
                    case '\r' when attribute:
                        builder.Append("&#xD;");
                        break;
                    case '\t' when attribute:
                        builder.Append("&#x9;");
                        break;
                    case '\n' or '\r' or '\t':
                        builder.Append(c);
                        break;
                    default:
                        if (!char.IsControl(c)) builder.Append(c);
                        break; // XML 1.0 has no other control characters
                }
            }
            return builder;
        }
    }
}
