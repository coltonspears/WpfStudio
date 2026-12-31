using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Services;
using WpfStudio.Core.Text.StickyScopes;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Sticky scroll: the header lines of the C# blocks or XAML elements the top of the view is inside, pinned over the top of the text
/// area once they have scrolled out of sight, each with its line number and in the editor's own colours. Click one to go to it.
/// An adorner over the text area, so it changes nothing in the document's layout or line numbering and is not drawn at all until
/// the view is scrolled. It follows scrolling and, after a pause, typing; the caret moving alone changes nothing it shows.
/// </summary>
internal sealed class StickyScrollStrip : Adorner
{
    /// <summary>Files shorter than this show everything they declare on one screen or two; larger ones are read only by folding's limit.</summary>
    private const char ZeroWidthNonJoiner = '\u200C';
    private const int MinimumLines = 50, MaximumCharacters = 2_000_000, LongestShownLine = 400;
    private enum ScopeLanguage { None, CSharp, Xaml }

    private readonly EditorSurface _owner;
    private readonly TextView _view;
    private readonly DispatcherTimer _timer;
    private readonly int[] _rows = new int[StickyScopeList.MaximumRows];
    private readonly int[] _lines = new int[StickyScopeList.MaximumRows];
    private readonly Row?[] _cache = new Row?[StickyScopeList.MaximumRows];
    private StickyScopeList? _scopes;
    private bool _scopesStale;
    private int _textVersion;
    private int _count, _hover = -1;
    private double _shift, _rowHeight, _horizontal;
    private Look _look;
    private TextDocument? _document;
    private StickyScrollPreferences? _preferences;
    private AdornerLayer? _layer;
    private Pen? _rule;
    private static readonly Brush Shadow = CreateShadow();

    public StickyScrollStrip(EditorSurface owner) : base(owner.TextArea)
    {
        _owner = owner;
        _view = owner.TextArea.TextView;
        Visibility = Visibility.Collapsed;
        _timer = new(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => Reread(), owner.Dispatcher) { IsEnabled = false };
        owner.Loaded += (_, _) => Attach();
        owner.Unloaded += (_, _) => Detach();
    }

    /// <summary>How many lines are pinned now: for tests.</summary>
    internal int PinnedCount => _count;
    /// <summary>The 1-based line pinned on a row: for tests.</summary>
    internal int PinnedLine(int row) => row < _count ? _lines[row] : 0;

    private void Attach()
    {
        if (_layer is null && AdornerLayer.GetAdornerLayer(_owner.TextArea) is { } layer) { _layer = layer; layer.Add(this); }
        _view.ScrollOffsetChanged += ViewChanged;
        _view.VisualLinesChanged += ViewChanged;
        _owner.TextArea.DocumentChanged += DocumentSwapped;
        ObserveDocument(_owner.Document);
        ObservePreferences();
        Refresh(force: true);
    }

    private void Detach()
    {
        _timer.Stop();
        _view.ScrollOffsetChanged -= ViewChanged;
        _view.VisualLinesChanged -= ViewChanged;
        _owner.TextArea.DocumentChanged -= DocumentSwapped;
        ObserveDocument(null);
        if (_preferences is not null) { _preferences.PropertyChanged -= PreferencesChanged; _preferences = null; }
        _layer?.Remove(this);
        _layer = null;
        Show(0, 0);
    }

    private void ObserveDocument(TextDocument? document)
    {
        if (ReferenceEquals(document, _document)) return;
        if (_document is not null) _document.Changed -= TextChanged;
        _document = document;
        if (document is not null) document.Changed += TextChanged;
        _scopes = null; _scopesStale = false; _textVersion++;
        _timer.Stop();
    }

    private void ObservePreferences()
    {
        var preferences = _owner.ViewModel?.Preferences is { } editor ? StickyScrollPreferences.For(editor) : null;
        if (ReferenceEquals(preferences, _preferences)) return;
        if (_preferences is not null) _preferences.PropertyChanged -= PreferencesChanged;
        _preferences = preferences;
        if (preferences is not null) preferences.PropertyChanged += PreferencesChanged;
    }

    // Another tab in a pooled view, or the same tab reattached: its own buffer and possibly another language.
    private void DocumentSwapped(object? sender, EventArgs e)
    {
        ObserveDocument(_owner.Document);
        ObservePreferences();
        Refresh(force: true);
    }

    private void PreferencesChanged(object? sender, PropertyChangedEventArgs e) => Refresh(force: true);

    private void ViewChanged(object? sender, EventArgs e) => Refresh(force: false);

    private void TextChanged(object? sender, DocumentChangeEventArgs e)
    {
        _textVersion++;
        _scopesStale = true;
        // Read again once typing pauses, and only while something could be pinned; scrolled to the top, the next scroll reads it.
        if (_count > 0 || _view.VerticalOffset > 0) { _timer.Stop(); _timer.Start(); }
    }

    private void Reread()
    {
        _timer.Stop();
        if (LanguageShown() is not ScopeLanguage.None and var language) { Read(language); Refresh(force: true); }
    }

    private void Read(ScopeLanguage language)
    {
        var text = _owner.Text; // The document's own cached string: folding reads the same one, and the C# scan is shared through it.
        _scopes = language == ScopeLanguage.CSharp ? CSharpStickyScopes.Build(text) : XamlStickyScopes.Build(text);
        _scopesStale = false;
    }

    /// <summary>The language whose scopes could be pinned now; None when nothing is, which costs a few comparisons.</summary>
    private ScopeLanguage LanguageShown()
    {
        if (_preferences is { IsEnabled: false } || _document is not { } document || _view.VerticalOffset <= 0) return ScopeLanguage.None;
        if (!ReferenceEquals(_owner.AttachedModel, _owner.ViewModel) || _owner.ViewModel is not { } model) return ScopeLanguage.None;
        if (document.LineCount < MinimumLines || document.TextLength > MaximumCharacters) return ScopeLanguage.None;
        return model.State.Extension switch { ".cs" => ScopeLanguage.CSharp, ".xaml" => ScopeLanguage.Xaml, _ => ScopeLanguage.None };
    }

    private void Refresh(bool force)
    {
        int count = 0; double shift = 0;
        double height = _view.DefaultLineHeight;
        if (LanguageShown() is not ScopeLanguage.None and var language && _document is { } document && height > 0)
        {
            // While typing, the last reading serves until the pause; with none yet, or none since, it is read now.
            if (_scopes is null || (_scopesStale && !_timer.IsEnabled)) Read(language);
            count = _scopes!.Pin(new ViewLines(_view, document.LineCount), _view.VerticalOffset, height, _preferences?.MaximumLines ?? StickyScopeList.DefaultRows, _rows, out shift);
            for (int i = 0; i < count; i++) _rows[i] = _scopes[_rows[i]].HeaderLine;
        }
        bool same = count == _count && shift == _shift && height == _rowHeight && _horizontal == _view.HorizontalOffset;
        for (int i = 0; same && i < count; i++) same = _rows[i] == _lines[i];
        if (same && !force) return;
        _rowHeight = height; _horizontal = _view.HorizontalOffset;
        Show(count, shift);
    }

    private void Show(int count, double shift)
    {
        Array.Copy(_rows, _lines, count);
        (_count, _shift) = (count, shift);
        if (count == 0) _hover = -1;
        Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (count > 0) InvalidateVisual();
    }

    // ------------------------------------------------------------------ Drawing
    protected override void OnRender(DrawingContext context)
    {
        if (_count == 0 || _document is not { } document) return;
        double width = AdornedElement.RenderSize.Width, row = _rowHeight, height = _count * row - _shift;
        if (width <= 0 || row <= 0) return;
        var look = CurrentLook();
        if (look != _look) { Array.Clear(_cache); _look = look; }
        double textLeft = _view.TranslatePoint(default, AdornedElement).X;
        double numbersRight = NumbersRight();
        var background = _owner.Background ?? Brushes.White;
        var hover = _owner.TryFindResource("EditorLineBrush") as Brush;
        context.PushClip(new RectangleGeometry(new Rect(0, 0, width, height + 4)));
        // The last row is drawn first: when the end of its scope pushes it up, it slides under the rows above it.
        for (int i = _count - 1; i >= 0; i--)
        {
            double top = i * row - (i == _count - 1 ? _shift : 0);
            var band = new Rect(0, top, width, row);
            context.DrawRectangle(background, null, band);
            if (i == _hover && hover is not null) context.DrawRectangle(hover, null, band);
            if (Visuals(i, document) is not { } visuals) continue;
            if (numbersRight > 0) context.DrawText(visuals.Number, new Point(numbersRight - visuals.Number.Width, top + (row - visuals.Number.Height) / 2));
            context.PushClip(new RectangleGeometry(new Rect(textLeft, top, Math.Max(0, width - textLeft), row)));
            context.DrawText(visuals.Text, new Point(textLeft - _view.HorizontalOffset, top + (row - visuals.Text.Height) / 2));
            context.Pop();
        }
        // A hairline and a short fading shadow part the pinned lines from the text scrolling under them.
        var rule = EditorSurface.ThemedPen(_owner.TryFindResource("BorderBrush") as Brush ?? Brushes.Gray, 1, ref _rule);
        context.DrawLine(rule, new Point(0, height - 0.5), new Point(width, height - 0.5));
        context.DrawRectangle(Shadow, null, new Rect(0, height, width, 4));
        context.Pop();
    }

    /// <summary>Where the line numbers end, so a pinned line's number sits where it would in the gutter; 0 while they are hidden.</summary>
    private double NumbersRight()
    {
        foreach (var margin in _owner.TextArea.LeftMargins)
            if (margin is LineNumberMargin { IsVisible: true } numbers) return numbers.TranslatePoint(new Point(numbers.ActualWidth, 0), AdornedElement).X;
        return 0;
    }

    private Row? Visuals(int index, TextDocument document)
    {
        int line = _lines[index];
        if (_cache[index] is { } cached && cached.Line == line && cached.Version == _textVersion) return cached;
        if (line < 1 || line > document.LineCount) return null;
        var row = CreateRow(document, line);
        _cache[index] = row;
        return row;
    }

    /// <summary>
    /// The header line as the editor draws it: indentation kept, tabs at the editor's width, coloured by the highlighting the view
    /// already computed for the lines above. Semantic colours, which the language service adds over it, are not applied here.
    /// </summary>
    private Row CreateRow(TextDocument document, int number)
    {
        var line = document.GetLineByNumber(number);
        int length = Math.Min(line.Length, LongestShownLine);
        string raw = document.GetText(line.Offset, length);
        int tab = Math.Max(1, _owner.Options.IndentationSize);
        var text = new StringBuilder(raw.Length + 16);
        var columns = new int[raw.Length + 1];
        var hasLigatures = _owner.HasLigatures;
        var column = 0;

        for (int i = 0; i < raw.Length; i++)
        {
            columns[i] = text.Length;
            var width = raw[i] == '\t' ? tab - column % tab : 1;
            text.Append(raw[i] == '\t' ? ' ' : raw[i], width);
            column += width;

            // Formatted text has no setting for ligatures. This character has no width and keeps its neighbours from joining.
            if (!hasLigatures)
            {
                text.Append(ZeroWidthNonJoiner);
            }
        }

        columns[raw.Length] = text.Length;
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(_owner.FontFamily, FontStyles.Normal, _owner.TextArea.FontWeight, FontStretches.Normal);
        var formatted = new FormattedText(text.ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, _owner.FontSize, _owner.Foreground ?? Brushes.Black, dip);
        if (_view.GetService(typeof(IHighlighter)) is IHighlighter highlighter)
        {
            HighlightedLine? highlighted = null;
            try { highlighted = highlighter.HighlightLine(number); }
            catch (InvalidOperationException) { } // The view is highlighting right now; the plain line is drawn this once.
            foreach (var section in highlighted?.Sections ?? [])
            {
                int start = Math.Clamp(section.Offset - line.Offset, 0, length), end = Math.Clamp(section.Offset + section.Length - line.Offset, start, length);
                if (end <= start) continue;
                int from = columns[start], count = columns[end] - from;
                if (section.Color.Foreground?.GetBrush(null) is { } brush) formatted.SetForegroundBrush(brush, from, count);
                if (section.Color.FontWeight is { } weight) formatted.SetFontWeight(weight, from, count);
                if (section.Color.FontStyle is { } fontStyle) formatted.SetFontStyle(fontStyle, from, count);
            }
        }
        var numberText = new FormattedText(number.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, _owner.FontSize, _owner.LineNumbersForeground ?? Brushes.Gray, dip);
        return new Row(number, _textVersion, formatted, numberText);
    }

    /// <summary>What a cached row was drawn with: a change of font, theme, highlighting or tab width draws the rows again.</summary>
    private Look CurrentLook() => new(_owner.FontFamily, _owner.FontSize, _owner.TextArea.FontWeight, _owner.HasLigatures, (_owner.Foreground as SolidColorBrush)?.Color ?? default,
        _owner.SyntaxHighlighting, _owner.Options.IndentationSize, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static Brush CreateShadow()
    {
        var brush = new LinearGradientBrush(Color.FromArgb(0x38, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90);
        brush.Freeze();
        return brush;
    }

    // ------------------------------------------------------------------ Pointer
    private int RowAt(double y)
    {
        // Upper rows are drawn over a pushed-up last row, so they win where the two overlap.
        for (int i = 0; i < _count; i++)
        {
            double top = i * _rowHeight - (i == _count - 1 ? _shift : 0);
            if (y >= top && y < top + _rowHeight) return i;
        }
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int row = RowAt(e.GetPosition(this).Y);
        Cursor = row >= 0 ? Cursors.Hand : null;
        if (row == _hover) return;
        _hover = row;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover < 0) return;
        _hover = -1;
        InvalidateVisual();
    }

    /// <summary>
    /// The wheel over the strip does what it does over the text. Its preview has already passed the editor on its way here (Ctrl+wheel
    /// zoom handles it there); the wheel itself is passed on from the text area, so the handlers on it run (an open completion list
    /// scrolls instead of the text) and it reaches the scroll viewer once, as from the text. The strip is not on the text area's route,
    /// so the event passed on does not come back here.
    /// </summary>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Handled) return;
        var wheel = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = _owner.TextArea };
        _owner.TextArea.RaiseEvent(wheel);
        e.Handled = wheel.Handled;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        int row = RowAt(e.GetPosition(this).Y);
        if (row < 0) return;
        e.Handled = true;
        GoTo(row, _lines[row]);
    }

    /// <summary>Scrolls the header to where it was pinned, under the scopes around it, and puts the caret at its first word.</summary>
    internal void GoTo(int row, int number)
    {
        if (_document is not { } document || number < 1 || number > document.LineCount) return;
        var line = document.GetLineByNumber(number);
        _owner.ScrollToVerticalOffset(Math.Max(0, _view.GetVisualTopByDocumentLine(number) - row * _rowHeight));
        _owner.CaretOffset = TextUtilities.GetLeadingWhitespace(document, line).EndOffset;
        _owner.TextArea.Focus();
    }

    private sealed record Row(int Line, int Version, FormattedText Text, FormattedText Number);

    private readonly record struct Look(FontFamily Font, double Size, FontWeight Weight, bool HasLigatures, Color Foreground, IHighlightingDefinition? Highlighting, int Tab, double Dip);

    /// <summary>The view's own line positions: folded regions, wrapped lines and rows between lines count as drawn.</summary>
    private readonly struct ViewLines(TextView view, int lineCount) : IStickyViewport
    {
        // The heights are added up in another order than the rows. Scrolled by whole lines, a row starts right where a line does,
        // and must not be taken for the end of the line above.
        private const double Rounding = 0.01;

        public int LineAt(double y) => view.GetDocumentLineByVisualTop(Math.Max(0, y + Rounding)).LineNumber;
        public double LineBottom(int line) => line >= lineCount ? view.DocumentHeight : view.GetVisualTopByDocumentLine(line + 1);
    }
}
