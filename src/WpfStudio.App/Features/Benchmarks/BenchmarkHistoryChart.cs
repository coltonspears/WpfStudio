using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WpfStudio.Core.Benchmarks;

namespace WpfStudio.App.Features.Benchmarks;

/// <summary>
/// One benchmark's mean across the runs of the history, oldest on the left: a line through the means over a shaded band of mean ± error,
/// a dot on each run, a ring on the selected run and a square on the pinned baseline, with the highest and lowest times written on the
/// left. At most the twenty runs the history keeps, drawn when they change.
/// </summary>
public sealed class BenchmarkHistoryChart : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points), typeof(IReadOnlyList<BenchmarkChartPoint>), typeof(BenchmarkHistoryChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(nameof(LineBrush), typeof(Brush), typeof(BenchmarkHistoryChart),
        new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BandBrushProperty = DependencyProperty.Register(nameof(BandBrush), typeof(Brush), typeof(BenchmarkHistoryChart),
        new FrameworkPropertyMetadata(Brushes.LightSteelBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(nameof(TextBrush), typeof(Brush), typeof(BenchmarkHistoryChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(BenchmarkHistoryChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<BenchmarkChartPoint>? Points
    {
        get => (IReadOnlyList<BenchmarkChartPoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public Brush LineBrush
    {
        get => (Brush)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public Brush BandBrush
    {
        get => (Brush)GetValue(BandBrushProperty);
        set => SetValue(BandBrushProperty, value);
    }

    public Brush TextBrush
    {
        get => (Brush)GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    private const double LabelWidth = 72, Pad = 6, Dot = 3;

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width < LabelWidth + 20 || height < 30) return;
        var grid = new Pen(GridBrush, 1);
        grid.Freeze();
        double left = LabelWidth, right = width - Pad, top = Pad, bottom = height - 16;
        drawingContext.DrawLine(grid, new Point(left, Math.Floor(bottom) + 0.5), new Point(right, Math.Floor(bottom) + 0.5));
        if (Points is not { Count: > 0 } points) return;

        double low = points.Min(point => point.MeanNs - point.ErrorNs), high = points.Max(point => point.MeanNs + point.ErrorNs);
        if (!double.IsFinite(low) || !double.IsFinite(high)) return;
        // A flat history, even one of zeros (an empty method can measure 0 ns), still gets a scale to draw on.
        if (high - low <= Math.Abs(high) * 0.02)
        {
            low -= Math.Abs(high) * 0.01 + 0.5;
            high += Math.Abs(high) * 0.01 + 0.5;
        }
        low = Math.Max(0, low);
        double X(int index) => points.Count == 1 ? (left + right) / 2 : left + (right - left) * index / (points.Count - 1);
        double Y(double value) => bottom - (bottom - top) * (value - low) / (high - low);

        // The error band: up along the upper edge, back along the lower one.
        var band = new StreamGeometry();
        using (var context = band.Open())
        {
            context.BeginFigure(new Point(X(0), Y(points[0].MeanNs + points[0].ErrorNs)), isFilled: true, isClosed: true);
            for (var i = 1; i < points.Count; i++) context.LineTo(new Point(X(i), Y(points[i].MeanNs + points[i].ErrorNs)), isStroked: false, isSmoothJoin: false);
            for (var i = points.Count - 1; i >= 0; i--) context.LineTo(new Point(X(i), Y(Math.Max(low, points[i].MeanNs - points[i].ErrorNs))), isStroked: false, isSmoothJoin: false);
        }
        band.Freeze();
        drawingContext.DrawGeometry(BandBrush, null, band);

        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            context.BeginFigure(new Point(X(0), Y(points[0].MeanNs)), isFilled: false, isClosed: false);
            for (var i = 1; i < points.Count; i++) context.LineTo(new Point(X(i), Y(points[i].MeanNs)), isStroked: true, isSmoothJoin: true);
        }
        line.Freeze();
        var pen = new Pen(LineBrush, 1.5) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        drawingContext.DrawGeometry(null, pen, line);

        for (var i = 0; i < points.Count; i++)
        {
            var center = new Point(X(i), Y(points[i].MeanNs));
            if (points[i].IsBaseline) drawingContext.DrawRectangle(LineBrush, null, new Rect(center.X - Dot - 1, center.Y - Dot - 1, 2 * Dot + 2, 2 * Dot + 2));
            else drawingContext.DrawEllipse(LineBrush, null, center, Dot, Dot);
            if (points[i].IsSelected) drawingContext.DrawEllipse(null, pen, center, Dot + 3, Dot + 3);
        }

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Text(drawingContext, BenchmarkFormat.Time(high), new Point(0, top - 2), dpi);
        Text(drawingContext, BenchmarkFormat.Time(low), new Point(0, bottom - 14), dpi);
        Text(drawingContext, points[0].Label, new Point(left, bottom + 1), dpi);
        if (points.Count > 1)
        {
            var last = Format(points[^1].Label, dpi);
            drawingContext.DrawText(last, new Point(right - last.Width, bottom + 1));
        }
    }

    private void Text(DrawingContext drawingContext, string text, Point at, double dpi) => drawingContext.DrawText(Format(text, dpi), at);

    private FormattedText Format(string text, double dpi) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, TextBrush, dpi);
}
