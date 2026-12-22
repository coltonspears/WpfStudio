using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfStudio.App.Features.Profiling.Visuals;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.App.Features.Performance.Visuals;

/// <summary>
/// The trace over time: a ruler, how many cores ran managed code, one row per kind of event, and one lane per thread
/// coloured by what the thread was doing. Dragging selects a time range, a lane's name limits the views to that
/// thread, an event opens it. Ctrl+wheel zooms around the pointer, Shift+wheel pans, the wheel scrolls the lanes.
/// </summary>
public sealed class ThreadTimeline : FrameworkElement
{
    public static readonly DependencyProperty TimelineProperty = DependencyProperty.Register(nameof(Timeline), typeof(TraceTimeline), typeof(ThreadTimeline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((ThreadTimeline)d).TimelineChanged()));

    public static readonly DependencyProperty RangeStartMsProperty = DependencyProperty.Register(nameof(RangeStartMs), typeof(double), typeof(ThreadTimeline), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty RangeEndMsProperty = DependencyProperty.Register(nameof(RangeEndMs), typeof(double), typeof(ThreadTimeline), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty ViewStartMsProperty = DependencyProperty.Register(nameof(ViewStartMs), typeof(double), typeof(ThreadTimeline), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty ViewEndMsProperty = DependencyProperty.Register(nameof(ViewEndMs), typeof(double), typeof(ThreadTimeline), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty DurationMsProperty = DependencyProperty.Register(nameof(DurationMs), typeof(double), typeof(ThreadTimeline), new FrameworkPropertyMetadata(0d));
    public static readonly DependencyProperty SelectedThreadIdProperty = DependencyProperty.Register(nameof(SelectedThreadId), typeof(int), typeof(ThreadTimeline), new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty MarkerCommandProperty = DependencyProperty.Register(nameof(MarkerCommand), typeof(ICommand), typeof(ThreadTimeline));

    public TraceTimeline? Timeline
    {
        get => (TraceTimeline?)GetValue(TimelineProperty);
        set => SetValue(TimelineProperty, value);
    }

    /// <summary>The selected range in ms from the start of the trace; both zero when nothing is selected.</summary>
    public double RangeStartMs
    {
        get => (double)GetValue(RangeStartMsProperty);
        set => SetValue(RangeStartMsProperty, value);
    }

    public double RangeEndMs
    {
        get => (double)GetValue(RangeEndMsProperty);
        set => SetValue(RangeEndMsProperty, value);
    }

    /// <summary>The part of the trace to draw, asked for by zooming; both zero is all of it.</summary>
    public double ViewStartMs
    {
        get => (double)GetValue(ViewStartMsProperty);
        set => SetValue(ViewStartMsProperty, value);
    }

    public double ViewEndMs
    {
        get => (double)GetValue(ViewEndMsProperty);
        set => SetValue(ViewEndMsProperty, value);
    }

    /// <summary>The length of the whole trace, which zooming out cannot exceed.</summary>
    public double DurationMs
    {
        get => (double)GetValue(DurationMsProperty);
        set => SetValue(DurationMsProperty, value);
    }

    public int SelectedThreadId
    {
        get => (int)GetValue(SelectedThreadIdProperty);
        set => SetValue(SelectedThreadIdProperty, value);
    }

    /// <summary>Run with the <see cref="TraceMarker"/> that was clicked.</summary>
    public ICommand? MarkerCommand
    {
        get => (ICommand?)GetValue(MarkerCommandProperty);
        set => SetValue(MarkerCommandProperty, value);
    }

    private const double Gutter = 176, RightPad = 10, Ruler = 22, CpuHeight = 34, EventRow = 12, LaneHeight = 15, LaneGap = 3, Pad = 6;
    private static readonly TraceEventKind[] KindOrder = [TraceEventKind.UiFreeze, TraceEventKind.GarbageCollection, TraceEventKind.Exception, TraceEventKind.Contention, TraceEventKind.Span, TraceEventKind.ThreadPool, TraceEventKind.Custom];
    private readonly List<(Rect Bounds, TraceMarker Marker)> _markerHits = [];
    private TraceEventKind[] _kinds = [];
    private double _scroll, _hoverX = double.NaN, _dragFrom, _dragTo;
    private int _hoverLane = -1;
    private bool _dragging;
    private TraceMarker? _hoverMarker;

    public ThreadTimeline()
    {
        Focusable = true;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        ToolTipService.SetInitialShowDelay(this, 200);
        ToolTipService.SetBetweenShowDelay(this, 0);
    }

    private void TimelineChanged()
    {
        var present = Timeline?.Markers.Select(marker => marker.Kind).ToHashSet() ?? [];
        _kinds = [.. KindOrder.Where(present.Contains)];
        _hoverMarker = null;
        _hoverLane = -1;
        ToolTip = null;
    }

    private double EventsTop => Ruler + CpuHeight + 4;
    private double LanesTop => EventsTop + _kinds.Length * EventRow + (_kinds.Length > 0 ? 5 : 0);
    private double LanesHeight => (Timeline?.Lanes.Count ?? 0) * (LaneHeight + LaneGap);
    private double PlotWidth => Math.Max(1, ActualWidth - Gutter - RightPad);
    private double MaxScroll => Math.Max(0, LanesHeight - Math.Max(0, ActualHeight - LanesTop - Pad));

    protected override Size MeasureOverride(Size availableSize)
    {
        double natural = LanesTop + LanesHeight + Pad;
        return new(double.IsInfinity(availableSize.Width) ? 480 : 0, Math.Min(natural, availableSize.Height));
    }

    private double X(TraceTimeline t, double ms) => Gutter + (ms - t.StartMs) / (t.EndMs - t.StartMs) * PlotWidth;
    private double Ms(TraceTimeline t, double x) => t.StartMs + Math.Clamp((x - Gutter) / PlotWidth, 0, 1) * (t.EndMs - t.StartMs);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(ChartPalette.Brush(this, "SurfaceBrush"), null, new Rect(0, 0, w, h));
        _markerHits.Clear();
        var muted = ChartPalette.Resource(this, "MutedBrush", Colors.Gray);
        if (Timeline is not { } t || t.EndMs <= t.StartMs || w < Gutter + 40)
        {
            dc.DrawText(ChartPalette.Text(this, "The timeline appears when a trace is open", 12, muted, Math.Max(10, w - 24)), new Point(12, 10));
            return;
        }
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
        var text = ChartPalette.Resource(this, "TextBrush", Colors.White);
        var subtle = ChartPalette.Resource(this, "SubtleBrush", Colors.Gray);
        var border = ChartPalette.Resource(this, "BorderBrush", Colors.DimGray);
        var accent = ChartPalette.Resource(this, "AccentBrush", Colors.SlateBlue);
        var surface = ChartPalette.Resource(this, "SurfaceBrush", Colors.Black);
        double plot = PlotWidth, span = t.EndMs - t.StartMs, lanesTop = LanesTop;

        // Ruler: ticks at round times, and a faint line down through everything below.
        double step = NiceStep(span / Math.Max(2, plot / 96));
        int decimals = step >= 1000 ? 0 : step >= 100 ? 1 : step >= 10 ? 2 : 3;
        var grid = ChartPalette.Pen(ChartPalette.WithAlpha(border, 0.7), 1);
        for (double tick = Math.Ceiling(t.StartMs / step) * step; tick <= t.EndMs + step * 0.001; tick += step)
        {
            double x = Math.Round(X(t, tick)) + 0.5;
            dc.DrawLine(grid, new Point(x, Ruler - 5), new Point(x, h));
            var label = ChartPalette.Text(this, (tick / 1000).ToString("F" + decimals, CultureInfo.CurrentCulture) + " s", 10.5, muted, 90);
            if (x + 4 + label.Width < w) dc.DrawText(label, new Point(x + 4, 4));
        }
        dc.DrawLine(ChartPalette.Pen(border, 1), new Point(0, Ruler + 0.5), new Point(w, Ruler + 0.5));

        // Cores running managed code.
        float peak = t.Cpu.Length == 0 ? 0 : t.Cpu.Max();
        double scale = Math.Max(1, Math.Ceiling(peak));
        var cpuColor = ChartPalette.Series(this, TraceColors.StateIndex(TraceThreadState.Running));
        double cpuBottom = Ruler + CpuHeight, bucket = plot / Math.Max(1, t.Cpu.Length);
        if (t.Cpu.Length > 0)
        {
            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(Gutter, cpuBottom), true, true);
                for (int i = 0; i < t.Cpu.Length; i++)
                {
                    double y = cpuBottom - Math.Min(1, t.Cpu[i] / scale) * (CpuHeight - 6);
                    g.LineTo(new Point(Gutter + i * bucket, y), true, false);
                    g.LineTo(new Point(Gutter + (i + 1) * bucket, y), true, false);
                }
                g.LineTo(new Point(Gutter + plot, cpuBottom), true, false);
            }
            area.Freeze();
            dc.DrawGeometry(ChartPalette.Frozen(ChartPalette.WithAlpha(cpuColor, 0.55)), null, area);
        }
        dc.DrawText(ChartPalette.Text(this, "CPU", 11, text, 60, bold: true), new Point(10, Ruler + 4));
        dc.DrawText(ChartPalette.Text(this, $"peak {peak:0.0} of {scale:0} core{(scale > 1 ? "s" : "")}", 10, muted, Gutter - 20), new Point(10, Ruler + 18));

        // One row per kind of event: a bar for what took time, a tick for an instant.
        for (int row = 0; row < _kinds.Length; row++)
        {
            double y = EventsTop + row * EventRow;
            var color = ChartPalette.Series(this, TraceEventColors.Index(_kinds[row]));
            var brush = ChartPalette.Frozen(color);
            dc.DrawRectangle(brush, null, new Rect(10, y + 3, 6, 6));
            dc.DrawText(ChartPalette.Text(this, KindLabel(_kinds[row]), 10, muted, Gutter - 30), new Point(21, y - 1.5));
            foreach (var marker in t.Markers)
            {
                if (marker.Kind != _kinds[row]) continue;
                double x0 = X(t, Math.Max(marker.TimeMs, t.StartMs)), x1 = X(t, Math.Min(marker.TimeMs + marker.DurationMs, t.EndMs));
                var rect = new Rect(x0, y + 1.5, Math.Max(2, x1 - x0), EventRow - 4);
                dc.DrawRectangle(ReferenceEquals(marker, _hoverMarker) ? ChartPalette.Frozen(ChartPalette.Mix(color, text, 0.45)) : brush, null, rect);
                _markerHits.Add((new Rect(rect.X - 1, y, rect.Width + 2, EventRow), marker));
            }
        }

        // Thread lanes.
        var lanesArea = new Rect(0, lanesTop, w, Math.Max(0, h - lanesTop));
        dc.PushClip(new RectangleGeometry(lanesArea));
        var brushes = StateBrushes(surface, subtle);
        var track = ChartPalette.Frozen(ChartPalette.WithAlpha(border, 0.35));
        bool anySelected = t.Lanes.Any(lane => lane.ThreadId == SelectedThreadId);
        for (int i = 0; i < t.Lanes.Count; i++)
        {
            double y = lanesTop + i * (LaneHeight + LaneGap) - _scroll;
            if (y + LaneHeight < lanesTop || y > h) continue;
            var lane = t.Lanes[i];
            bool selected = lane.ThreadId == SelectedThreadId, dim = anySelected && !selected;
            if (selected) dc.DrawRoundedRectangle(ChartPalette.Brush(this, "AccentSoftBrush"), null, new Rect(4, y - 1.5, Gutter - 10, LaneHeight + 3), 4, 4);
            else if (i == _hoverLane && double.IsNaN(_hoverX)) dc.DrawRoundedRectangle(ChartPalette.Brush(this, "HoverBrush"), null, new Rect(4, y - 1.5, Gutter - 10, LaneHeight + 3), 4, 4);
            var name = ChartPalette.Text(this, lane.Name, 11, selected ? accent : dim ? subtle : text, Gutter - 22, bold: lane.Kind is "UI" or "Main");
            dc.DrawText(name, new Point(10, y - 0.5));
            if (dim) dc.PushOpacity(0.35);
            dc.DrawRectangle(track, null, new Rect(Gutter, y, plot, LaneHeight));
            int count = lane.States.Length;
            double width = plot / Math.Max(1, count);
            for (int b = 0; b < count;)
            {
                int key = StateKey(lane, b), from = b;
                while (++b < count && StateKey(lane, b) == key) { }
                if (key >= 0) dc.DrawRectangle(brushes[key], null, new Rect(Gutter + from * width, y, Math.Max(0.5, (b - from) * width), LaneHeight));
            }
            if (dim) dc.Pop();
        }
        dc.Pop();
        if (MaxScroll > 0)
        {
            double visible = h - lanesTop - Pad, thumb = Math.Max(18, visible * visible / LanesHeight);
            dc.DrawRoundedRectangle(ChartPalette.Frozen(ChartPalette.WithAlpha(muted, 0.55)), null, new Rect(w - 6, lanesTop + (visible - thumb) * (_scroll / MaxScroll), 3, thumb), 1.5, 1.5);
        }

        // The selected range: everything outside it steps back.
        double from0 = _dragging ? Math.Min(_dragFrom, _dragTo) : RangeStartMs, to0 = _dragging ? Math.Max(_dragFrom, _dragTo) : RangeEndMs;
        if (to0 > from0 && to0 > t.StartMs && from0 < t.EndMs)
        {
            double x0 = X(t, Math.Max(from0, t.StartMs)), x1 = X(t, Math.Min(to0, t.EndMs));
            var veil = ChartPalette.Frozen(ChartPalette.WithAlpha(surface, 0.62));
            if (x0 > Gutter) dc.DrawRectangle(veil, null, new Rect(Gutter, Ruler + 1, x0 - Gutter, h - Ruler - 1));
            if (x1 < Gutter + plot) dc.DrawRectangle(veil, null, new Rect(x1, Ruler + 1, Gutter + plot - x1, h - Ruler - 1));
            dc.DrawRectangle(ChartPalette.Frozen(ChartPalette.WithAlpha(accent, 0.22)), null, new Rect(x0, 0, Math.Max(1, x1 - x0), Ruler));
            var edge = ChartPalette.Pen(accent, 1.5);
            dc.DrawLine(edge, new Point(x0, 0), new Point(x0, h));
            dc.DrawLine(edge, new Point(x1, 0), new Point(x1, h));
            var length = ChartPalette.Text(this, TraceFormat.Ms(to0 - from0), 10.5, accent, 120, bold: true);
            if (x1 - x0 > length.Width + 10)
            {
                dc.DrawRectangle(ChartPalette.Frozen(ChartPalette.WithAlpha(surface, 0.85)), null, new Rect((x0 + x1 - length.Width) / 2 - 4, 3, length.Width + 8, 16));
                dc.DrawText(length, new Point((x0 + x1 - length.Width) / 2, 4));
            }
        }

        // Where the pointer is, and what the thread under it was doing then.
        if (!double.IsNaN(_hoverX) && _hoverX >= Gutter && _hoverX <= Gutter + plot)
        {
            dc.DrawLine(ChartPalette.Pen(ChartPalette.WithAlpha(text, 0.55), 1), new Point(Math.Round(_hoverX) + 0.5, Ruler), new Point(Math.Round(_hoverX) + 0.5, h));
            double ms = Ms(t, _hoverX);
            string readout = TraceFormat.Time(ms);
            if (_hoverLane >= 0 && _hoverLane < t.Lanes.Count)
            {
                var lane = t.Lanes[_hoverLane];
                int index = Math.Clamp((int)((_hoverX - Gutter) / plot * lane.States.Length), 0, lane.States.Length - 1);
                readout += lane.States.Length == 0 || lane.States[index] == byte.MaxValue ? "  ·  not running" : "  ·  " + TraceFormat.State((TraceThreadState)lane.States[index]);
            }
            var label = ChartPalette.Text(this, readout, 11, text, Gutter - 16, bold: true);
            dc.DrawRectangle(ChartPalette.Brush(this, "SurfaceBrush"), null, new Rect(0, 0, Gutter - 2, Ruler));
            dc.DrawText(label, new Point(10, 3.5));
        }
        else if (t.HiddenThreads > 0)
            dc.DrawText(ChartPalette.Text(this, $"{t.Lanes.Count} busiest of {t.Lanes.Count + t.HiddenThreads} threads", 10.5, muted, Gutter - 16), new Point(10, 4));
        if (IsKeyboardFocused) dc.DrawRectangle(null, ChartPalette.Pen(ChartPalette.WithAlpha(muted, 0.5), 1), new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)));
    }

    // One brush per state and, for running and native code, per quarter of the bucket the thread was busy.
    private Brush[] StateBrushes(Color surface, Color subtle)
    {
        var brushes = new Brush[8 * 4];
        for (int state = 0; state < 8; state++)
        {
            var kind = (TraceThreadState)state;
            var color = kind == TraceThreadState.Idle ? ChartPalette.WithAlpha(subtle, 0.16) : ChartPalette.Series(this, TraceColors.StateIndex(kind));
            for (int level = 0; level < 4; level++)
                brushes[state * 4 + level] = ChartPalette.Frozen(kind is TraceThreadState.Running or TraceThreadState.Native ? ChartPalette.Mix(surface, color, 0.4 + 0.2 * level)
                    : kind == TraceThreadState.Waiting ? ChartPalette.WithAlpha(color, 0.5) : color);
        }
        return brushes;
    }

    private static int StateKey(TraceLane lane, int bucket)
    {
        byte state = lane.States[bucket];
        if (state >= 8) return -1;
        return state * 4 + (state <= (int)TraceThreadState.Native ? lane.Activity[bucket] >> 6 : 3);
    }

    private static string KindLabel(TraceEventKind kind) => kind switch
    {
        TraceEventKind.UiFreeze => "UI freezes", TraceEventKind.GarbageCollection => "Garbage collections", TraceEventKind.Exception => "Exceptions", TraceEventKind.Contention => "Lock waits",
        TraceEventKind.Span => "Spans", TraceEventKind.ThreadPool => "Thread pool", _ => "Custom events",
    };

    /// <summary>The round number of ms (1, 2 or 5 times a power of ten) at or above <paramref name="ms"/>.</summary>
    internal static double NiceStep(double ms)
    {
        if (!(ms > 0)) return 1;
        double power = Math.Pow(10, Math.Floor(Math.Log10(ms))), fraction = ms / power;
        return (fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10) * power;
    }

    private int LaneAt(Point point)
    {
        if (Timeline is not { } t || point.Y < LanesTop) return -1;
        int index = (int)((point.Y - LanesTop + _scroll) / (LaneHeight + LaneGap));
        return index >= 0 && index < t.Lanes.Count ? index : -1;
    }

    private TraceMarker? MarkerAt(Point point)
    {
        for (int i = _markerHits.Count - 1; i >= 0; i--) if (_markerHits[i].Bounds.Contains(point)) return _markerHits[i].Marker;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Timeline is not { } t) return;
        var point = e.GetPosition(this);
        if (_dragging)
        {
            _dragTo = Ms(t, point.X);
            _hoverX = point.X;
            InvalidateVisual();
            return;
        }
        var marker = MarkerAt(point);
        if (!ReferenceEquals(marker, _hoverMarker))
        {
            _hoverMarker = marker;
            ToolTip = marker is null ? null : $"{marker.Title}\n{TraceFormat.Kind(marker.Kind)} at {TraceFormat.Time(marker.TimeMs)}" + (marker.DurationMs > 0 ? " for " + TraceFormat.Ms(marker.DurationMs) : "") + "\nClick to open the event";
        }
        _hoverLane = LaneAt(point);
        _hoverX = point.X >= Gutter ? point.X : double.NaN;
        Cursor = marker is not null || point.X < Gutter && _hoverLane >= 0 ? Cursors.Hand : point.X >= Gutter ? Cursors.IBeam : null;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragging) return;
        _hoverX = double.NaN;
        _hoverLane = -1;
        _hoverMarker = null;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (Timeline is not { } t) return;
        var point = e.GetPosition(this);
        e.Handled = true;
        if (MarkerAt(point) is { } marker)
        {
            if (MarkerCommand?.CanExecute(marker) == true) MarkerCommand.Execute(marker);
            return;
        }
        if (point.X < Gutter)
        {
            // A lane's name limits the views to that thread; the same name again shows every thread.
            if (LaneAt(point) is >= 0 and var lane) SetCurrentValue(SelectedThreadIdProperty, t.Lanes[lane].ThreadId == SelectedThreadId ? -1 : t.Lanes[lane].ThreadId);
            return;
        }
        _dragging = true;
        _dragFrom = _dragTo = Ms(t, point.X);
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging || Timeline is not { } t) return;
        _dragging = false;
        ReleaseMouseCapture();
        double from = Math.Min(_dragFrom, _dragTo), to = Math.Max(_dragFrom, _dragTo);
        // Less than three pixels is a click, which clears the selection.
        bool click = (to - from) / (t.EndMs - t.StartMs) * PlotWidth < 3;
        SetRange(click ? 0 : from, click ? 0 : to);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging)
        {
            _dragging = false;
            InvalidateVisual();
        }
    }

    private void SetRange(double from, double to)
    {
        // The end first when the range moves right, so that the pair never passes through an empty or reversed range.
        if (to >= RangeEndMs)
        {
            SetCurrentValue(RangeEndMsProperty, to);
            SetCurrentValue(RangeStartMsProperty, from);
        }
        else
        {
            SetCurrentValue(RangeStartMsProperty, from);
            SetCurrentValue(RangeEndMsProperty, to);
        }
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Timeline is not { } t) return;
        var modifiers = Keyboard.Modifiers;
        double total = Math.Max(DurationMs, t.EndMs), span = t.EndMs - t.StartMs;
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            double pivot = Ms(t, e.GetPosition(this).X), wanted = Math.Clamp(span * (e.Delta > 0 ? 0.6 : 1 / 0.6), Math.Min(total, 2), total);
            double start = Math.Clamp(pivot - (pivot - t.StartMs) * wanted / span, 0, total - wanted);
            SetView(start, start + wanted, total);
            e.Handled = true;
        }
        else if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            double start = Math.Clamp(t.StartMs - Math.Sign(e.Delta) * span * 0.2, 0, total - span);
            SetView(start, start + span, total);
            e.Handled = true;
        }
        else if (MaxScroll > 0)
        {
            double next = Math.Clamp(_scroll - Math.Sign(e.Delta) * (LaneHeight + LaneGap) * 3, 0, MaxScroll);
            // At either end the wheel goes on to whatever scrolls outside.
            if (next == _scroll) return;
            _scroll = next;
            e.Handled = true;
            InvalidateVisual();
        }
    }

    private void SetView(double start, double end, double total)
    {
        bool everything = end - start >= total * 0.999;
        SetCurrentValue(ViewStartMsProperty, everything ? 0 : start);
        SetCurrentValue(ViewEndMsProperty, everything ? 0 : end);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape) return;
        if (_dragging)
        {
            _dragging = false;
            ReleaseMouseCapture();
            InvalidateVisual();
        }
        else SetRange(0, 0);
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TimelinePeer(this);

    private sealed class TimelinePeer(ThreadTimeline owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(ThreadTimeline);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
        protected override string GetNameCore() => "Thread timeline";
        protected override string GetHelpTextCore() => "Threads over time, coloured by what each was doing. Drag to select a time range, Escape clears it. Control and the mouse wheel zoom.";
    }
}
