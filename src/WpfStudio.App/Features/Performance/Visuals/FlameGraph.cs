using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfStudio.App.Features.Profiling.Visuals;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.App.Features.Performance.Visuals;

/// <summary>
/// An icicle flame graph: callers on top, callees below, width the share of the total. A box takes its hue from its
/// module; the user's own code is drawn strong and framework code washed out, so the eye lands on what can be changed.
/// Click selects a method, double-click redraws the graph from that box. Arrow keys move, Enter zooms.
/// </summary>
public sealed class FlameGraph : FrameworkElement
{
    public static readonly DependencyProperty GraphProperty = DependencyProperty.Register(nameof(Graph), typeof(TraceFlameGraph), typeof(FlameGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((FlameGraph)d).Reset()));

    public static readonly DependencyProperty SearchProperty = DependencyProperty.Register(nameof(Search), typeof(string), typeof(FlameGraph), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectedFrameIdProperty = DependencyProperty.Register(nameof(SelectedFrameId), typeof(int), typeof(FlameGraph), new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectCommandProperty = DependencyProperty.Register(nameof(SelectCommand), typeof(ICommand), typeof(FlameGraph));
    public static readonly DependencyProperty ZoomCommandProperty = DependencyProperty.Register(nameof(ZoomCommand), typeof(ICommand), typeof(FlameGraph));
    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(nameof(EmptyText), typeof(string), typeof(FlameGraph), new FrameworkPropertyMetadata("Nothing was measured here", FrameworkPropertyMetadataOptions.AffectsRender));

    public TraceFlameGraph? Graph
    {
        get => (TraceFlameGraph?)GetValue(GraphProperty);
        set => SetValue(GraphProperty, value);
    }

    /// <summary>Boxes whose method or module contains this text stay bright; the rest step back.</summary>
    public string? Search
    {
        get => (string?)GetValue(SearchProperty);
        set => SetValue(SearchProperty, value);
    }

    /// <summary>Every box of this method is outlined, wherever it is called from.</summary>
    public int SelectedFrameId
    {
        get => (int)GetValue(SelectedFrameIdProperty);
        set => SetValue(SelectedFrameIdProperty, value);
    }

    /// <summary>Run with the <see cref="TraceFlameNode"/> that was clicked.</summary>
    public ICommand? SelectCommand
    {
        get => (ICommand?)GetValue(SelectCommandProperty);
        set => SetValue(SelectCommandProperty, value);
    }

    /// <summary>Run with the <see cref="TraceFlameNode"/> that was double-clicked.</summary>
    public ICommand? ZoomCommand
    {
        get => (ICommand?)GetValue(ZoomCommandProperty);
        set => SetValue(ZoomCommandProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    private const double RowHeight = 20, MinLabelWidth = 34;
    private readonly Dictionary<int, FrameStyle> _styles = [];
    private List<Box>[] _rows = [];
    private double _laidOutFor = -1;
    private Box? _hover, _focus;

    private sealed record Box(TraceFlameNode Node, FrameStyle Style, int Depth, double X, double Width);
    private sealed record FrameStyle(TraceFrame Frame, string Label, Color Fill, Brush Brush, Brush Faded, Color Ink);

    public FlameGraph()
    {
        Focusable = true;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        ToolTipService.SetInitialShowDelay(this, 300);
        ToolTipService.SetBetweenShowDelay(this, 0);
    }

    private void Reset()
    {
        _laidOutFor = -1;
        _styles.Clear();
        _hover = null;
        _focus = null;
        ToolTip = null;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double natural = Math.Max(1, Graph?.MaxDepth ?? 0) * RowHeight + 2;
        return new(double.IsInfinity(availableSize.Width) ? 480 : 0, double.IsInfinity(availableSize.Height) ? natural : Math.Min(natural, availableSize.Height));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        _laidOutFor = -1;
    }

    private void Layout()
    {
        double width = ActualWidth;
        if (width == _laidOutFor) return;
        _laidOutFor = width;
        _hover = null;
        if (Graph is not { Total: > 0, Nodes.Count: > 0 } graph || width < 8)
        {
            _rows = [];
            return;
        }
        if (_styles.Count == 0)
        {
            var surface = ChartPalette.Resource(this, "SurfaceBrush", Colors.Black);
            foreach (var frame in graph.Frames) _styles[frame.FrameId] = StyleOf(frame, surface);
        }
        var rows = new List<Box>[Math.Max(1, graph.MaxDepth)];
        for (int i = 0; i < rows.Length; i++) rows[i] = [];
        double scale = width / graph.Total;
        int? focus = _focus?.Node.NodeId;
        _focus = null;
        foreach (var node in graph.Nodes)
        {
            double boxWidth = node.Value * scale;
            // Thinner than a third of a pixel cannot be seen or pointed at.
            if (boxWidth < 0.35 || node.Depth >= rows.Length || !_styles.TryGetValue(node.FrameId, out var style)) continue;
            var box = new Box(node, style, node.Depth, node.Start * scale, boxWidth);
            rows[node.Depth].Add(box);
            if (node.NodeId == focus) _focus = box;
        }
        _rows = rows;
    }

    private FrameStyle StyleOf(TraceFrame frame, Color surface)
    {
        string name = TraceFormat.Name(frame.Method).Short;
        int arguments = name.IndexOf('(');
        string label = arguments > 0 ? name[..arguments] : name;
        // Your code takes its hue from the type, so a class is one colour wherever it runs; everything else takes it from the module and is
        // washed out. The hue is the same on every run, and the frame nudges the shade so neighbours can be told apart.
        int member = label.TrimEnd('.').LastIndexOf('.');
        string family = frame.IsUserCode && member > 0 ? label[..member].TrimEnd('.') : frame.Module;
        uint hash = 2166136261;
        foreach (char c in family) hash = (hash ^ c) * 16777619;
        var hue = family.Length == 0 ? ChartPalette.Resource(this, "SubtleBrush", Colors.Gray) : ChartPalette.Series(this, (int)(hash % 8));
        double shade = (frame.IsUserCode ? 0.14 : 0.68) + frame.FrameId % 4 * 0.035;
        var fill = ChartPalette.Mix(hue, surface, shade);
        return new(frame, label, fill, ChartPalette.Frozen(fill), ChartPalette.Frozen(ChartPalette.Mix(fill, surface, 0.72)), ChartPalette.ReadableText(fill));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(ChartPalette.Brush(this, "SurfaceBrush"), null, bounds);
        Layout();
        var muted = ChartPalette.Resource(this, "MutedBrush", Colors.Gray);
        if (_rows.Length == 0 || _rows[0].Count == 0)
        {
            dc.DrawText(ChartPalette.Text(this, EmptyText, 12, muted, Math.Max(10, ActualWidth - 24)), new Point(12, 12));
            return;
        }
        string search = Search?.Trim() ?? "";
        var accent = ChartPalette.Pen(ChartPalette.Resource(this, "AccentBrush", Colors.SlateBlue), 2);
        var text = ChartPalette.Resource(this, "TextBrush", Colors.White);
        int selected = SelectedFrameId;
        List<Rect>? outlined = null;
        foreach (var row in _rows)
            foreach (var box in row)
            {
                var rect = Bounds(box);
                bool faded = search.Length > 0 && !Matches(box.Style.Frame, search);
                dc.DrawRectangle(faded ? box.Style.Faded : box.Style.Brush, null, rect);
                if (rect.Width >= MinLabelWidth)
                    dc.DrawText(ChartPalette.Text(this, box.Style.Label, 11, faded ? ChartPalette.WithAlpha(box.Style.Ink, 0.5) : box.Style.Ink, rect.Width - 8), new Point(rect.X + 4, rect.Y + 1.5));
                if (box.Node.FrameId == selected) (outlined ??= []).Add(rect);
            }
        if (outlined is not null) foreach (var rect in outlined) dc.DrawRectangle(null, accent, new Rect(rect.X + 1, rect.Y + 1, Math.Max(0, rect.Width - 2), Math.Max(0, rect.Height - 2)));
        if ((_hover ?? _focus) is { } marked) dc.DrawRectangle(null, ChartPalette.Pen(ChartPalette.WithAlpha(text, 0.9), 1.5), Bounds(marked));
        if (IsKeyboardFocused) dc.DrawRectangle(null, ChartPalette.Pen(ChartPalette.WithAlpha(muted, 0.5), 1), new Rect(0.5, 0.5, Math.Max(0, bounds.Width - 1), Math.Max(0, bounds.Height - 1)));
    }

    // A one-pixel gap to the right and below separates neighbours without an outline on every box.
    private static Rect Bounds(Box box) => new(box.X, box.Depth * RowHeight, Math.Max(0.35, box.Width - (box.Width > 3 ? 1 : 0)), RowHeight - 1);

    private static bool Matches(TraceFrame frame, string search) => frame.Method.Contains(search, StringComparison.OrdinalIgnoreCase) || frame.Module.Contains(search, StringComparison.OrdinalIgnoreCase);

    private Box? Hit(Point point)
    {
        Layout();
        int depth = (int)(point.Y / RowHeight);
        if (depth < 0 || depth >= _rows.Length) return null;
        var row = _rows[depth];
        // Boxes of one row are in order of their left edge.
        int low = 0, high = row.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (point.X < row[middle].X) high = middle - 1;
            else if (point.X >= row[middle].X + row[middle].Width) low = middle + 1;
            else return row[middle];
        }
        return null;
    }

    private string Describe(Box box)
    {
        var graph = Graph!;
        string self = box.Node.Self > 0 ? " · own " + TraceFormat.Value(box.Node.Self, graph.Unit) : "";
        return $"{box.Style.Frame.Method}\n{(box.Style.Frame.Module.Length == 0 ? "no module" : box.Style.Frame.Module)}\n{TraceFormat.Value(box.Node.Value, graph.Unit)} ({TraceFormat.Percent(box.Node.Value / graph.Total)}){self}";
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = Hit(e.GetPosition(this));
        if (ReferenceEquals(hit, _hover)) return;
        _hover = hit;
        ToolTip = hit is null ? null : Describe(hit) + "\nDouble-click to zoom in";
        Cursor = hit is null ? null : Cursors.Hand;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (Hit(e.GetPosition(this)) is not { } hit) return;
        _focus = hit;
        Run(e.ClickCount >= 2 ? ZoomCommand : SelectCommand, hit);
        e.Handled = true;
        InvalidateVisual();
    }

    private static void Run(ICommand? command, Box box)
    {
        if (command?.CanExecute(box.Node) == true) command.Execute(box.Node);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        Layout();
        if (_rows.Length == 0 || _rows[0].Count == 0) return;
        if (_focus is not { } current)
        {
            if (e.Key is Key.Down or Key.Right or Key.Left or Key.Up)
            {
                Move(_rows[0][0]);
                e.Handled = true;
            }
            return;
        }
        var row = _rows[current.Depth];
        int index = row.IndexOf(current);
        double middle = current.X + current.Width / 2;
        Box? next = e.Key switch
        {
            Key.Left => index > 0 ? row[index - 1] : null,
            Key.Right => index + 1 < row.Count ? row[index + 1] : null,
            Key.Up => current.Depth > 0 ? _rows[current.Depth - 1].LastOrDefault(box => box.X <= middle) : null,
            // The widest callee: the first one, since callees are placed heaviest first.
            Key.Down => current.Depth + 1 < _rows.Length ? _rows[current.Depth + 1].FirstOrDefault(box => box.X >= current.X - 0.01 && box.X < current.X + current.Width) : null,
            _ => null,
        };
        if (e.Key == Key.Enter)
        {
            Run(ZoomCommand, current);
            e.Handled = true;
        }
        else if (next is not null)
        {
            Move(next);
            e.Handled = true;
        }
    }

    private void Move(Box box)
    {
        _focus = box;
        Run(SelectCommand, box);
        BringIntoView(Bounds(box));
        InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FlamePeer(this);

    private sealed class FlamePeer(FlameGraph owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(FlameGraph);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
        protected override string GetNameCore() => "Flame graph";
        protected override string GetHelpTextCore() => "Callers above, callees below; width is the share of the total. Arrow keys move between methods, Enter zooms into the selected one. The call tree and hot spots list the same data as text.";
    }
}
