using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// The graph beside one commit of the History tab: its lanes, the commit's dot, and the merge and fork curves. One element per
/// row draws everything in <see cref="OnRender"/>. The lines reach past the element's top and bottom by <see cref="Overhang"/>
/// so they meet the next rows' lines across the list's item padding. Lanes beyond twelve collapse into a "+n" marker.
/// </summary>
public sealed class GitGraphCell : FrameworkElement
{
    public static readonly DependencyProperty CommitProperty = DependencyProperty.Register(nameof(Commit), typeof(GitCommit), typeof(GitGraphCell),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GraphProperty = DependencyProperty.Register(nameof(Graph), typeof(GitGraphLayout), typeof(GitGraphCell),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OverhangProperty = DependencyProperty.Register(nameof(Overhang), typeof(double), typeof(GitGraphCell),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DotCenterProperty = DependencyProperty.Register(nameof(DotCenter), typeof(double), typeof(GitGraphCell),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double LaneWidth = 12, DotRadius = 4, MarkerWidth = 24, RightGap = 6;
    private static readonly Pen[] Pens;
    private static readonly Brush[] Fills;

    static GitGraphCell()
    {
        // Readable on the dark and the light theme alike; a lane keeps its colour for as long as it is open.
        string[] colors = ["#4C8DF6", "#F0883E", "#3FB950", "#A371F7", "#DB61A2", "#2BB5A8", "#D4A72C", "#F85149"];
        Fills = new Brush[colors.Length];
        Pens = new Pen[colors.Length];
        for (var index = 0; index < colors.Length; index++)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[index]));
            brush.Freeze();
            Fills[index] = brush;
            var pen = new Pen(brush, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            Pens[index] = pen;
        }
    }

    public GitCommit? Commit
    {
        get => (GitCommit?)GetValue(CommitProperty);
        set => SetValue(CommitProperty, value);
    }

    public GitGraphLayout? Graph
    {
        get => (GitGraphLayout?)GetValue(GraphProperty);
        set => SetValue(GraphProperty, value);
    }

    /// <summary>How far above and below the element the lines reach, to meet the neighbouring rows' lines.</summary>
    public double Overhang
    {
        get => (double)GetValue(OverhangProperty);
        set => SetValue(OverhangProperty, value);
    }

    /// <summary>The dot's distance from the element's top, level with the row's first line.</summary>
    public double DotCenter
    {
        get => (double)GetValue(DotCenterProperty);
        set => SetValue(DotCenterProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Graph is not { Columns: > 0 } graph || Commit is null) return new(0, 0);
        var lanes = Math.Min(graph.Columns, GitGraphLanes.MaximumLanes);
        return new(lanes * LaneWidth + (graph.Columns > GitGraphLanes.MaximumLanes ? MarkerWidth : 0) + RightGap, 0);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Graph is not { } graph || Commit is not { } commit || graph.RowOf(commit.Id) is not { } row) return;
        double top = -Overhang, bottom = ActualHeight + Overhang, dot = Math.Min(DotCenter, ActualHeight);
        foreach (var edge in row.Above) DrawEdge(drawingContext, edge, top, dot);
        foreach (var edge in row.Below) DrawEdge(drawingContext, edge, dot, bottom);
        drawingContext.DrawEllipse(Fills[row.Color % Fills.Length], null, new Point(X(row.Lane), dot), DotRadius, DotRadius);
        if (row.Overflow(GitGraphLanes.MaximumLanes) is > 0 and var hidden)
        {
            var text = new FormattedText($"+{hidden}", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10,
                TryFindResource("MutedBrush") as Brush ?? Brushes.Gray, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var x = GitGraphLanes.MaximumLanes * LaneWidth + 2;
            var background = TryFindResource("SurfaceBrush") as Brush;
            if (background is not null) drawingContext.DrawRectangle(background, null, new Rect(x - 1, dot - text.Height / 2, text.Width + 2, text.Height));
            drawingContext.DrawText(text, new Point(x, dot - text.Height / 2));
        }
    }

    private static double X(int lane) => LaneWidth / 2 + Math.Min(lane, GitGraphLanes.MaximumLanes) * LaneWidth;

    // A straight line within a lane; between lanes, a curve that leaves and arrives vertically.
    private static void DrawEdge(DrawingContext context, GitGraphEdge edge, double from, double to)
    {
        if (edge.From >= GitGraphLanes.MaximumLanes && edge.To >= GitGraphLanes.MaximumLanes) return; // Collapsed into the marker.
        var pen = Pens[edge.Color % Pens.Length];
        double x1 = X(edge.From), x2 = X(edge.To);
        if (Math.Abs(x1 - x2) < 0.5)
        {
            context.DrawLine(pen, new Point(x1, from), new Point(x2, to));
            return;
        }
        var middle = (from + to) / 2;
        var curve = new StreamGeometry();
        using (var figure = curve.Open())
        {
            figure.BeginFigure(new Point(x1, from), false, false);
            figure.BezierTo(new Point(x1, middle), new Point(x2, middle), new Point(x2, to), true, false);
        }
        curve.Freeze();
        context.DrawGeometry(null, pen, curve);
    }
}
