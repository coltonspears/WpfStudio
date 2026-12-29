using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Debugging.DebugInline;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Draws the stopped frame's values after the end of each line that uses them, in a dimmed italic, with a value that changed since
/// the previous stop in the accent colour of warnings, and one the user pinned in the text's own colour. The notes are worked out once per stop by the shell and held by the model as
/// a line-to-note map; drawing only looks up the visible lines and reuses their formatted text, so scrolling a long file costs the
/// same with or without them. Like the blame note, they are painted beside the text, never part of it: never selected or copied,
/// and the caret cannot reach them.
/// </summary>
internal sealed class DebugInlineView : IBackgroundRenderer
{
    private readonly EditorSurface _owner;
    private EditorViewModel? _model;
    private DebugInlineNotes? _notes;
    // Each note's text, made the first time its line is drawn or measured, until the notes, the font or the theme change.
    private readonly Dictionary<DebugInlineNote, FormattedText> _formatted = new(ReferenceEqualityComparer.Instance);
    private (double Size, FontFamily Font, Color Dim, Color Changed, Color Pinned, double Dpi)? _formatKey;

    private DebugInlineView(EditorSurface owner)
    {
        _owner = owner;
        var view = owner.TextArea.TextView;
        view.BackgroundRenderers.Add(this);
        // The surface gives each file a document of its own, so a new document means another file's model.
        view.DocumentChanged += (_, _) => { if (_owner.IsLoaded) Bind(_owner.ViewModel); };
        owner.Loaded += (_, _) => Bind(_owner.ViewModel);
        owner.Unloaded += (_, _) => Bind(null);
    }

    /// <summary>Adds the values to an editor; they follow whichever model the editor shows.</summary>
    public static void Install(EditorSurface owner) => owner.InlineValues = new DebugInlineView(owner);

    public KnownLayer Layer => KnownLayer.Background;

    internal DebugInlineNotes? Notes => _notes;

    internal void Bind(EditorViewModel? model)
    {
        if (ReferenceEquals(model, _model)) return;
        if (_model is not null) _model.PropertyChanged -= ModelChanged;
        _model = model;
        if (model is not null) model.PropertyChanged += ModelChanged;
        Show(model?.DebugInlineNotes);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorViewModel.DebugInlineNotes)) Show(_model?.DebugInlineNotes);
    }

    private void Show(DebugInlineNotes? notes)
    {
        if (ReferenceEquals(notes, _notes)) return;
        bool redraw = _notes is { Count: > 0 } || notes is { Count: > 0 };
        _notes = notes;
        _formatted.Clear();
        if (redraw) _owner.TextArea.TextView.InvalidateLayer(Layer);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_notes is not { Count: > 0 } notes || !textView.VisualLinesValid || textView.Document is not { } document) return;
        // Only lines on screen have visual lines: the work is the same for any length of file.
        foreach (var line in textView.VisualLines)
        {
            int number = line.FirstDocumentLine.LineNumber;
            if (number > document.LineCount || notes.At(number) is not { } note) continue;
            var text = Format(textView, note);
            var end = line.GetVisualPosition(line.VisualLength, VisualYPosition.TextTop) - textView.ScrollOffset;
            var x = end.X + textView.WideSpaceWidth * 2; // Two spaces of padding after the text, as the blame note has.
            var y = end.Y + Math.Max(0, (textView.DefaultLineHeight - text.Height) / 2);
            drawingContext.DrawText(text, new Point(x, y));
        }
    }

    /// <summary>The room a 1-based line's values take after its text, padding included; 0 when it shows none.</summary>
    internal double WidthAt(int line)
    {
        var textView = _owner.TextArea.TextView;
        if (_notes?.At(line) is not { } note || textView.Document is not { } document || line > document.LineCount) return 0;
        return textView.WideSpaceWidth * 2 + Format(textView, note).WidthIncludingTrailingWhitespace;
    }

    private FormattedText Format(TextView textView, DebugInlineNote note)
    {
        var dim = _owner.TryFindResource("InlayHintBrush") as SolidColorBrush ?? Brushes.Gray;
        var changed = _owner.TryFindResource("WarningBrush") as SolidColorBrush ?? Brushes.Goldenrod;
        var pinned = _owner.TryFindResource("TextBrush") as SolidColorBrush ?? Brushes.Black;
        var dpi = VisualTreeHelper.GetDpi(textView).PixelsPerDip;
        var key = (_owner.FontSize, _owner.FontFamily, dim.Color, changed.Color, pinned.Color, dpi);
        if (!Equals(_formatKey, key)) { _formatted.Clear(); _formatKey = key; }
        if (_formatted.TryGetValue(note, out var cached)) return cached;
        var text = new FormattedText(note.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(_owner.FontFamily, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), _owner.FontSize, (Brush)dim.GetCurrentValueAsFrozen(), dpi);
        var changedBrush = (Brush)changed.GetCurrentValueAsFrozen();
        var pinnedBrush = (Brush)pinned.GetCurrentValueAsFrozen();
        int offset = 0;
        foreach (var value in note.Values)
        {
            if (offset > 0) offset += DebugInlineNote.Separator.Length;
            int start = offset + value.Label.Length + " = ".Length;
            if (value.Pinned) text.SetForegroundBrush(pinnedBrush, offset, start - offset + value.Value.Length);
            if (value.Changed && value.Value.Length > 0) text.SetForegroundBrush(changedBrush, start, value.Value.Length);
            offset = start + value.Value.Length;
        }
        _formatted[note] = text;
        return text;
    }
}
