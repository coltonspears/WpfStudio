using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls.Editor;

/// <summary>Semantic colours from Roslyn layered over syntax highlighting: types, members, parameters.</summary>
internal sealed class SemanticColorizer : DocumentColorizingTransformer
{
    // Only the spans that are coloured, and in a form an edit can move without allocating: a file has one per identifier,
    // and every change to the document, one per line of a batch edit, moves them all.
    private readonly ShiftingRanges<string> _spans = new();
    public void Set(IReadOnlyList<SemanticSpan> spans) => _spans.Set(spans.Where(span => IsColoured(span.Kind)).Select(span => (span.Start, span.Length, span.Kind)));
    public void Clear() => _spans.Clear();
    public void Shift(int offset, int removed, int inserted) => _spans.Shift(offset, removed, inserted);
    protected override void ColorizeLine(DocumentLine line)
    {
        if (_spans.Count == 0) return;
        int lineStart = line.Offset, lineEnd = line.EndOffset;
        // Spans do not overlap, so the first candidate is at most one before the first span starting on the line.
        for (var index = Math.Max(0, _spans.FirstStartingAt(lineStart) - 1); index < _spans.Count && _spans[index].Start < lineEnd; index++)
        {
            var span = _spans[index];
            int start = Math.Max(span.Start, lineStart), end = Math.Min(span.Start + span.Length, lineEnd);
            if (end <= start || Application.Current?.TryFindResource(KeyOf(span.Value)) is not Brush brush) continue;
            ChangeLinePart(start, end, element => element.TextRunProperties.SetForegroundBrush(brush));
        }
    }
    /// <summary>The spans that touch a stretch of the text, with the names of their colours.</summary>
    public IEnumerable<(int Start, int End, string Colour)> Between(int start, int end)
    {
        for (var index = Math.Max(0, _spans.FirstStartingAt(start) - 1); index < _spans.Count && _spans[index].Start < end; index++)
        {
            var span = _spans[index];
            if (span.Start + span.Length > start) yield return (span.Start, span.Start + span.Length, KeyOf(span.Value));
        }
    }
    // Locals and namespaces keep the text colour.
    private static bool IsColoured(string kind) => kind is not ("Local" or "Namespace");
    private static string KeyOf(string kind) => kind switch
    {
        "Type" => "SyntaxType",
        "Interface" => "SyntaxInterface",
        "Enum" => "SyntaxEnum",
        "TypeParameter" => "SyntaxTypeParameter",
        "Method" => "SyntaxMethod",
        "Parameter" => "SyntaxParameter",
        "Escape" or "Number" => "SyntaxNumber",
        "Comment" => "SyntaxComment",
        "Keyword" or "RegexGroup" => "SyntaxKeyword",
        "RegexClass" => "SyntaxType",
        "JsonName" => "SyntaxAttribute", // as in a .json file
        _ => "SyntaxMember"
    };
}
/// <summary>
/// Renders inline hints as zero-length elements. The caret never stops on a hint, and each offset emits at most
/// one hint per visual line, so generation always advances.
/// </summary>
internal sealed class InlayHintGenerator(EditorSurface owner) : VisualLineElementGenerator
{
    // Where each hint is now, beside the hint as it arrived: every keystroke moves them all, and moving them in place
    // does not make a new list and a new hint for each one.
    private readonly ShiftingPoints<InlayHint> _hints = new();
    private int _emittedAt = -1;
    public bool Enabled { get; set; } = true;
    public void Set(IReadOnlyList<InlayHint> hints) => _hints.Set(hints.Select(hint => (hint.Position, hint)));
    public void Clear() => _hints.Clear();
    public void Shift(int offset, int removed, int inserted) => _hints.Shift(offset, removed, inserted);
    public override void StartGeneration(ITextRunConstructionContext context) { base.StartGeneration(context); _emittedAt = -1; }
    public override int GetFirstInterestedOffset(int startOffset)
    {
        if (!Enabled || _hints.Count == 0) return -1;
        var index = _hints.FirstAtOrAfter(startOffset);
        if (index < _hints.Count && _hints[index].Position == _emittedAt) index++;
        if (index >= _hints.Count) return -1;
        var position = _hints[index].Position;
        return position <= CurrentContext.VisualLine.LastDocumentLine.EndOffset ? position : -1;
    }
    public override VisualLineElement? ConstructElement(int offset)
    {
        var index = _hints.FirstAtOrAfter(offset);
        if (index >= _hints.Count || _hints[index].Position != offset || offset == _emittedAt) return null;
        _emittedAt = offset;
        var hint = _hints[index].Value;
        var size = Math.Max(8, owner.FontSize - 1.5);
        var padding = new Thickness(3, 0, 3, 0);
        var text = new TextBlock { Text = hint.Text, FontFamily = owner.FontFamily, FontSize = size };
        text.SetResourceReference(TextBlock.ForegroundProperty, "InlayHintBrush");
        var chip = new Border
        {
            Child = text, Padding = padding, CornerRadius = new CornerRadius(3), Cursor = Cursors.Arrow,
            Margin = hint.Kind == "Parameter" ? new Thickness(0, 0, 3, 0) : new Thickness(1, 0, 0, 0)
        };
        chip.SetResourceReference(Border.BackgroundProperty, "InlayHintBackgroundBrush");
        // Align the hint's text baseline with the line's baseline instead of its bottom edge.
        TextBlock.SetBaselineOffset(chip, padding.Top + size * owner.FontFamily.Baseline);
        return new BaselineNote(chip);
    }
}
internal sealed class DiagnosticRenderer(EditorSurface owner) : IBackgroundRenderer
{
    private static readonly Brush ExecutionLine = (Brush)new SolidColorBrush(Color.FromArgb(46, 227, 180, 88)).GetAsFrozen();
    private Pen? _errorPen, _warningPen, _infoPen;
    public KnownLayer Layer => KnownLayer.Selection;
    public void Draw(TextView textView, DrawingContext context)
    {
        if (!textView.VisualLinesValid || owner.ViewModel == null) return;
        var vm = owner.ViewModel;
        if (vm.ExecutionLine > 0 && vm.ExecutionLine <= owner.Document.LineCount)
        {
            var line = owner.Document.GetLineByNumber(vm.ExecutionLine);
            foreach (var rect in TextRows.Of(textView, line)) context.DrawRectangle(ExecutionLine, null, rect);
        }
        if (textView.VisualLines.Count == 0) return;
        // A file can have hundreds of problems, of which only those on screen are drawn.
        int first = textView.VisualLines[0].FirstDocumentLine.Offset, last = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        foreach (var (start, diagnostic) in owner.Problems.Between(first, last))
        {
            if (start >= owner.Document.TextLength) continue;
            var segment = new TextSegment { StartOffset = start, Length = Math.Min(Math.Max(1, diagnostic.Length), owner.Document.TextLength - start) };
            var pen = diagnostic.Severity switch
            {
                "Error" => EditorSurface.ThemedPen(owner.TryFindResource("DangerBrush") as Brush ?? Brushes.IndianRed, 1.1, ref _errorPen),
                "Warning" => EditorSurface.ThemedPen(owner.TryFindResource("WarningBrush") as Brush ?? Brushes.IndianRed, 1.1, ref _warningPen),
                // A suggestion is not something wrong, so it is not underlined as if it were.
                _ => EditorSurface.ThemedPen(owner.TryFindResource("SubtleBrush") as Brush ?? Brushes.Gray, 1, ref _infoPen)
            };
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
            {
                if (diagnostic.Severity is "Error" or "Warning") DrawWave(context, pen, rect.Left, Math.Min(rect.Right, rect.Left + 4000), rect.Bottom - 1);
                else context.DrawLine(pen, new Point(rect.Left, rect.Bottom), new Point(rect.Right, rect.Bottom));
            }
        }
    }

    /// <summary>A wavy line, which is told apart from the straight ones of links and underscores.</summary>
    internal static void DrawWave(DrawingContext context, Pen pen, double left, double right, double middle)
    {
        const double Step = 2, Height = 1.5;
        var wave = new StreamGeometry();
        using (var line = wave.Open())
        {
            line.BeginFigure(new Point(left, middle + Height), isFilled: false, isClosed: false);
            bool up = true;
            // A problem of one letter still gets a whole wave.
            for (double x = left + Step; x <= Math.Max(right, left + 3 * Step); x += Step, up = !up)
                line.LineTo(new Point(x, middle + (up ? -Height : Height)), isStroked: true, isSmoothJoin: true);
        }
        wave.Freeze();
        context.DrawGeometry(null, pen, wave);
    }
}
