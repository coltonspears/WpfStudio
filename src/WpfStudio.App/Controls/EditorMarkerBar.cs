using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Services;

namespace WpfStudio.App.Controls;

/// <summary>
/// The strip between the editor and its scroll bar that shows the whole file at once: where its problems are, which lines
/// differ from the last commit, where else the selected word occurs and where the caret is. A mark says what it is when
/// pointed at, and a click goes there.
/// </summary>
public sealed class EditorMarkerBar : FrameworkElement
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(EditorSurface), typeof(EditorMarkerBar), new PropertyMetadata(null, EditorChanged));
    private const double BarWidth = 12, MarkHeight = 4, Reach = 4;
    private readonly ToolTip _tip = new() { Placement = PlacementMode.Left };
    private IReadOnlyList<EditorMark>? _marks;
    private EditorPreferences? _preferences;
    private EditorSurface? _observed;

    public EditorMarkerBar()
    {
        Width = BarWidth;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
        _tip.PlacementTarget = this;
        Loaded += (_, _) => Observe(Editor);
        Unloaded += (_, _) => Observe(null);
    }

    public EditorSurface? Editor
    {
        get => (EditorSurface?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private static void EditorChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is EditorMarkerBar { IsLoaded: true } bar) bar.Observe(bar.Editor);
    }

    private void Observe(EditorSurface? editor)
    {
        if (!ReferenceEquals(editor, _observed))
        {
            if (_observed is { } previous)
            {
                previous.MarkersChanged -= OnMarkersChanged;
                previous.TextArea.TextView.ScrollOffsetChanged -= OnViewChanged;
                previous.TextArea.TextView.VisualLinesChanged -= OnViewChanged;
                previous.TextArea.Caret.PositionChanged -= OnViewChanged;
            }
            _observed = editor;
            if (editor is not null)
            {
                editor.MarkersChanged += OnMarkersChanged;
                editor.TextArea.TextView.ScrollOffsetChanged += OnViewChanged;
                editor.TextArea.TextView.VisualLinesChanged += OnViewChanged;
                editor.TextArea.Caret.PositionChanged += OnViewChanged;
            }
        }
        OnMarkersChanged();
    }

    private void OnMarkersChanged()
    {
        _marks = null;
        // A pooled document view is given another model, whose settings may be another instance.
        if (!ReferenceEquals(_preferences, _observed?.ViewModel?.Preferences))
        {
            if (_preferences is not null) _preferences.PropertyChanged -= PreferenceChanged;
            _preferences = _observed?.ViewModel?.Preferences;
            if (_preferences is not null) _preferences.PropertyChanged += PreferenceChanged;
        }
        Visibility = _preferences?.ShowMarkerBar == false ? Visibility.Collapsed : Visibility.Visible;
        InvalidateVisual();
    }

    private void PreferenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(EditorPreferences.ShowMarkerBar) or nameof(EditorPreferences.HighlightOccurrences)) OnMarkersChanged();
    }

    private void OnViewChanged(object? sender, EventArgs args) => InvalidateVisual();

    private IReadOnlyList<EditorMark> Marks => _marks ??= _observed?.Marks() ?? [];

    /// <summary>Pixels on the bar for each pixel of the document. A document shorter than the view is drawn at its own size, beside its lines.</summary>
    private double Scale(EditorSurface editor)
    {
        var view = editor.TextArea.TextView;
        return ActualHeight / Math.Max(1, Math.Max(view.DocumentHeight, view.ActualHeight));
    }

    private static double Top(EditorSurface editor, int line, double scale) => editor.TextArea.TextView.GetVisualTopByDocumentLine(Math.Clamp(line, 1, editor.Document.LineCount)) * scale;
    private static double Bottom(EditorSurface editor, int line, double scale) => line >= editor.Document.LineCount ? editor.TextArea.TextView.DocumentHeight * scale : Top(editor, line + 1, scale);

    /// <summary>Where a mark of some height goes so that it stands beside the middle of its line.</summary>
    private double Beside(EditorSurface editor, int line, double scale, double height) =>
        Math.Clamp((Top(editor, line, scale) + Bottom(editor, line, scale) - height) / 2, 0, Math.Max(0, ActualHeight - height));

    protected override void OnRender(DrawingContext drawing)
    {
        var bounds = new Rect(RenderSize);
        drawing.DrawRectangle(Find("EditorBrush", Brushes.Transparent), null, bounds);
        if (_observed is not { ViewModel: not null, Document: not null } editor || bounds.Height <= 0) return;
        double scale = Scale(editor);
        // The caret's line lies under the marks, and they are drawn least severe first, so that nothing ever hides an error.
        drawing.DrawRectangle(Find("SubtleBrush", Brushes.Gray), null, new Rect(0, Beside(editor, editor.TextArea.Caret.Line, scale, 1), bounds.Width, 1));
        foreach (var mark in Marks.OrderBy(mark => mark.Kind))
        {
            var brush = Find(BrushKey(mark.Kind), Brushes.Gray);
            if (mark.IsChange)
            {
                // Removed lines are between two others, so they have a place but no height.
                double top = Top(editor, mark.FirstLine, scale), height = mark.Kind == EditorMarkKind.Deleted ? 2 : Math.Max(MarkHeight, Bottom(editor, mark.LastLine, scale) - top);
                drawing.DrawRectangle(brush, null, new Rect(1, top, 3, height));
            }
            else drawing.DrawRectangle(brush, null, new Rect(5, Beside(editor, mark.FirstLine, scale, MarkHeight), bounds.Width - 6, MarkHeight));
        }
    }

    private Brush Find(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    private static string BrushKey(EditorMarkKind kind) => kind switch
    {
        EditorMarkKind.Error or EditorMarkKind.Deleted => "DangerBrush",
        EditorMarkKind.Warning => "WarningBrush",
        EditorMarkKind.Added => "SuccessBrush",
        EditorMarkKind.Modified or EditorMarkKind.Occurrence or EditorMarkKind.Bookmark => "AccentBrush",
        _ => "SubtleBrush"
    };

    /// <summary>The mark at a height on the bar: the nearest one, and of several there the most severe.</summary>
    internal EditorMark? MarkAt(double y)
    {
        if (_observed is not { } editor) return null;
        double scale = Scale(editor);
        double Distance(EditorMark mark)
        {
            double top = mark.IsChange ? Top(editor, mark.FirstLine, scale) : Beside(editor, mark.FirstLine, scale, MarkHeight);
            double bottom = mark.IsChange && mark.Kind != EditorMarkKind.Deleted ? Math.Max(top + MarkHeight, Bottom(editor, mark.LastLine, scale)) : top + MarkHeight;
            return y < top ? top - y : y > bottom ? y - bottom : 0;
        }
        return Marks.Select(mark => (mark, distance: Distance(mark))).Where(item => item.distance <= Reach)
            .OrderBy(item => item.mark.IsChange).ThenBy(item => item.distance > 0).ThenByDescending(item => item.mark.Kind).ThenBy(item => item.distance).Select(item => item.mark).FirstOrDefault();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        double y = e.GetPosition(this).Y;
        if (IsMouseCaptured)
        {
            Scroll(y);
            return;
        }
        var mark = MarkAt(y);
        _tip.Content = mark is null ? null : new TextBlock { Text = mark.Text, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
        _tip.PlacementRectangle = new Rect(0, Math.Max(0, y - 8), ActualWidth, 16);
        // An empty tooltip would show as a small empty box.
        ToolTip = mark is null ? null : _tip;
        if (mark is null) _tip.IsOpen = false;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = true;
        double y = e.GetPosition(this).Y;
        if (MarkAt(y) is { } mark)
        {
            _tip.IsOpen = false;
            _observed?.ViewModel?.Navigate(mark.Offset);
            return;
        }
        CaptureMouse();
        Scroll(y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    /// <summary>Brings the part of the document at a height on the bar to the middle of the view.</summary>
    private void Scroll(double y)
    {
        if (_observed is not { } editor) return;
        editor.ScrollToVerticalOffset(Math.Max(0, y / Scale(editor) - editor.TextArea.TextView.ActualHeight / 2));
    }
}
