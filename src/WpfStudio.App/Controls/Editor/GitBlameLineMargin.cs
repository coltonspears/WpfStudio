using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// The blame margin left of the line numbers: a bar along each run of lines from one commit, shaded by the commit's age
/// (newest in the accent colour, oldest subtle), and the author and date on the run's first line. Zero wide while it is
/// off, outside Git or for a very large file. Only visible lines are drawn, from blame the model already holds.
/// </summary>
internal sealed class GitBlameLineMargin : AbstractMargin
{
    private const double BarWidth = 3, TextGap = 6, RightGap = 10;
    private readonly EditorSurface _owner;
    private readonly GitBlameLineView _view;
    // Per blame result: each line's age shade, and the text of each commit's runs.
    private IReadOnlyList<BlameLine>? _layoutOf;
    private int[] _ages = [];
    private readonly Dictionary<string, FormattedText> _texts = new(StringComparer.Ordinal);
    private (double Size, FontFamily Font, Color Text, double Dpi)? _textKey;
    private Brush[]? _shades;
    private (Color Accent, Color Subtle)? _shadeKey;

    public GitBlameLineMargin(EditorSurface owner, GitBlameLineView view)
    {
        _owner = owner;
        _view = view;
        Loaded += (_, _) => _view.Bind(_owner.ViewModel);
        Unloaded += (_, _) => _view.Bind(null);
    }

    // The surface gives each file a document of its own, so a new document means another file's model.
    protected override void OnDocumentChanged(TextDocument? oldDocument, TextDocument? newDocument)
    {
        base.OnDocumentChanged(oldDocument, newDocument);
        if (IsLoaded) _view.Bind(_owner.ViewModel);
    }

    /// <summary>The note, margin and card this margin belongs to.</summary>
    internal GitBlameLineView View => _view;

    public void Refresh()
    {
        _layoutOf = null;
        ToolTip = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!_view.ShowsMargin) return new(0, 0);
        var digit = Format("0", Brushes.Gray).WidthIncludingTrailingWhitespace;
        // "author  date": the author column, two spaces and a date of ten characters.
        return new(BarWidth + TextGap + digit * (GitBlameLineText.AuthorWidth + 2 + 10) + RightGap, 0);
    }

    protected override void OnRender(DrawingContext context)
    {
        if (!_view.ShowsMargin || TextView is not { VisualLinesValid: true } view || _view.Model is not { } model || model.Blame.Count == 0) return;
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // Hit-testable for the card and clicks.
        var blame = model.Blame;
        if (!ReferenceEquals(_layoutOf, blame))
        {
            _ages = GitBlameLineText.AgeBuckets(blame);
            _texts.Clear();
            _layoutOf = blame;
        }
        var shades = Shades();
        var textBrush = _owner.TryFindResource("MutedBrush") as SolidColorBrush ?? Brushes.Gray;
        var stale = model.BlameVersion != model.State.Version;
        // Blame is behind the text until typing pauses: lines may have moved, so it is dimmed until it catches up.
        if (stale) context.PushOpacity(0.45);
        var firstVisible = true;
        foreach (var visual in view.VisualLines)
        {
            var number = visual.FirstDocumentLine.LineNumber;
            if (number > blame.Count) continue;
            var top = visual.VisualTop - view.VerticalOffset;
            context.DrawRectangle(shades[Math.Clamp(_ages[number - 1], 0, shades.Length - 1)], null, new Rect(0, top, BarWidth, visual.Height));
            // The text goes on a run's first line, and on the first line shown when the run starts above.
            if (firstVisible || GitBlameLineText.StartsRun(blame, number))
            {
                var text = TextFor(blame[number - 1], textBrush);
                var textTop = visual.GetTextLineVisualYPosition(visual.TextLines[0], VisualYPosition.TextTop) - view.VerticalOffset;
                context.PushClip(new RectangleGeometry(new Rect(BarWidth, top, Math.Max(0, RenderSize.Width - BarWidth - RightGap / 2), visual.Height)));
                context.DrawText(text, new Point(BarWidth + TextGap, textTop + Math.Max(0, (view.DefaultLineHeight - text.Height) / 2)));
                context.Pop();
            }
            firstVisible = false;
        }
        if (stale) context.Pop();
    }

    /// <summary>The rectangle of a line in this margin, for placing its card; empty when the line is not on screen.</summary>
    public Rect LineBounds(int line)
    {
        if (TextView is not { VisualLinesValid: true } view || view.GetVisualLine(line) is not { } visual) return Rect.Empty;
        return new Rect(0, visual.VisualTop - view.VerticalOffset, RenderSize.Width, visual.Height);
    }

    private int LineAt(MouseEventArgs e)
    {
        if (TextView is not { } view) return -1;
        var line = view.GetVisualLineFromVisualTop(e.GetPosition(view).Y + view.VerticalOffset)?.FirstDocumentLine.LineNumber ?? -1;
        return _view.BlameOf(line) is null ? -1 : line;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_view.ShowsMargin) return;
        var line = LineAt(e);
        Cursor = line < 1 ? null : Cursors.Hand;
        _view.MarginHovered(line);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _view.MarginLeft();
    }

    // The line under the press. The commit opens on the release, on the same line.
    private int _pressed = -1;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _pressed = _view.ShowsMargin ? LineAt(e) : -1;
        if (_pressed >= 1) e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var pressed = _pressed;
        _pressed = -1;
        if (pressed < 1 || LineAt(e) != pressed) return;
        e.Handled = true;
        _view.MarginClicked(pressed);
    }

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView != null) oldTextView.VisualLinesChanged -= Redraw;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView != null) newTextView.VisualLinesChanged += Redraw;
    }

    // Scrolling and edits build new visual lines; with the margin off there is nothing to draw again.
    private void Redraw(object? sender, EventArgs e)
    {
        if (_view.ShowsMargin) InvalidateVisual();
    }

    /// <summary>Six shades from the accent colour (newest) to the subtle one (oldest), made again when the theme changes.</summary>
    private Brush[] Shades()
    {
        var accent = (_owner.TryFindResource("AccentBrush") as SolidColorBrush)?.Color ?? Colors.SteelBlue;
        var subtle = (_owner.TryFindResource("SubtleBrush") as SolidColorBrush)?.Color ?? Colors.Gray;
        if (_shades is not null && Equals(_shadeKey, (accent, subtle))) return _shades;
        _shades = new Brush[GitBlameLineText.AgeSteps];
        for (var step = 0; step < _shades.Length; step++)
        {
            var t = step / (double)(_shades.Length - 1);
            var brush = new SolidColorBrush(Color.FromArgb((byte)(255 - 120 * t), Mix(accent.R, subtle.R, t), Mix(accent.G, subtle.G, t), Mix(accent.B, subtle.B, t)));
            brush.Freeze();
            _shades[step] = brush;
        }
        _shadeKey = (accent, subtle);
        return _shades;
        static byte Mix(byte from, byte to, double t) => (byte)Math.Round(from + (to - from) * t);
    }

    private FormattedText TextFor(BlameLine line, SolidColorBrush brush)
    {
        var key = (Math.Max(8, _owner.FontSize - 1), _owner.FontFamily, brush.Color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (!Equals(_textKey, key))
        {
            _texts.Clear();
            _textKey = key;
        }
        if (_texts.TryGetValue(line.Commit, out var known)) return known;
        var text = Format(GitBlameLineText.MarginText(line, TimeZoneInfo.Local), (Brush)brush.GetCurrentValueAsFrozen());
        _texts[line.Commit] = text;
        return text;
    }

    private FormattedText Format(string text, Brush brush) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(_owner.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Math.Max(8, _owner.FontSize - 1), brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
