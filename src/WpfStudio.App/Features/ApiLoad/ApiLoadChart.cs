using System.Windows;
using System.Windows.Media;
using WpfStudio.Api.Load;

namespace WpfStudio.App.Features.ApiLoad;

/// <summary>
/// Two lines over the seconds of a load run: requests a second, and the 95th percentile response time of each second,
/// each scaled to its own highest value so both read at a glance. Drawn directly, a few hundred points at most (the
/// run is at most ten minutes), and only when the series changes, which is twice a second while a run goes on.
/// </summary>
public sealed class ApiLoadChart : FrameworkElement
{
    public static readonly DependencyProperty SecondsProperty = DependencyProperty.Register(nameof(Seconds), typeof(IReadOnlyList<ApiLoadSecond>), typeof(ApiLoadChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RateBrushProperty = DependencyProperty.Register(nameof(RateBrush), typeof(Brush), typeof(ApiLoadChart),
        new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PercentileBrushProperty = DependencyProperty.Register(nameof(PercentileBrush), typeof(Brush), typeof(ApiLoadChart),
        new FrameworkPropertyMetadata(Brushes.DarkOrange, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(ApiLoadChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<ApiLoadSecond>? Seconds
    {
        get => (IReadOnlyList<ApiLoadSecond>?)GetValue(SecondsProperty);
        set => SetValue(SecondsProperty, value);
    }

    public Brush RateBrush
    {
        get => (Brush)GetValue(RateBrushProperty);
        set => SetValue(RateBrushProperty, value);
    }

    public Brush PercentileBrush
    {
        get => (Brush)GetValue(PercentileBrushProperty);
        set => SetValue(PercentileBrushProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 4 || height < 4) return;
        var grid = new Pen(GridBrush, 1);
        grid.Freeze();
        // A base line and a middle line, on whole pixels so they stay sharp.
        drawingContext.DrawLine(grid, new Point(0, Math.Floor(height) - 0.5), new Point(width, Math.Floor(height) - 0.5));
        drawingContext.DrawLine(grid, new Point(0, Math.Floor(height / 2) + 0.5), new Point(width, Math.Floor(height / 2) + 0.5));
        if (Seconds is not { Count: > 1 } seconds) return;
        Line(drawingContext, seconds, second => second.Requests, RateBrush, width, height);
        Line(drawingContext, seconds, second => second.Percentile95, PercentileBrush, width, height);
    }

    private static void Line(DrawingContext drawingContext, IReadOnlyList<ApiLoadSecond> seconds, Func<ApiLoadSecond, double> value, Brush brush, double width, double height)
    {
        var highest = seconds.Max(value);
        if (highest <= 0) return;
        var top = 2.0;
        var usable = height - top - 1;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (var i = 0; i < seconds.Count; i++)
            {
                var point = new Point(width * i / (seconds.Count - 1), top + usable * (1 - value(seconds[i]) / highest));
                if (i == 0) context.BeginFigure(point, isFilled: false, isClosed: false);
                else context.LineTo(point, isStroked: true, isSmoothJoin: true);
            }
        }
        geometry.Freeze();
        var pen = new Pen(brush, 1.5) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        drawingContext.DrawGeometry(null, pen, geometry);
    }
}
