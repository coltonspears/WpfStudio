using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.ViewModels;
using WpfStudio.Workspace.Coverage;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// A thin bar beside each line that the last coverage run measured: it ran (green), ran with branches never taken (amber), or never ran
/// (red). Without coverage for the file it is zero wide and draws nothing. When the text is the one that ran, the marks are anchored to the
/// lines and follow edits; once the text differs from the run, they are dimmed.
/// </summary>
internal sealed class CoverageMargin : AbstractMargin
{
    private readonly EditorSurface _owner;
    private EditorViewModel? _model;
    private FileCoverage? _coverage;
    private TextDocument? _document;
    // Set when the text was the run's: one empty segment at the start of each measured line, which edits move with the line.
    private TextSegmentCollection<LineMark>? _marks;
    private bool _isEdited;

    private sealed class LineMark(CoverageLine line) : TextSegment
    {
        public CoverageLine Line { get; } = line;
    }

    private CoverageMargin(EditorSurface owner)
    {
        _owner = owner;
        Loaded += (_, _) => Bind(_owner.ViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    /// <summary>Puts the margin after the line numbers.</summary>
    public static void Install(EditorSurface owner)
    {
        var numbers = owner.TextArea.LeftMargins.OfType<LineNumberMargin>().FirstOrDefault();
        owner.TextArea.LeftMargins.Insert(numbers is null ? owner.TextArea.LeftMargins.Count : owner.TextArea.LeftMargins.IndexOf(numbers) + 1, new CoverageMargin(owner));
    }

    // The surface gives each file a document of its own, so a new document means another file's model.
    protected override void OnDocumentChanged(TextDocument? oldDocument, TextDocument? newDocument)
    {
        base.OnDocumentChanged(oldDocument, newDocument);
        if (IsLoaded) Bind(_owner.ViewModel);
    }

    private void Bind(EditorViewModel? model)
    {
        if (!ReferenceEquals(model, _model))
        {
            if (_model is not null) _model.CoverageChanged -= Apply;
            _model = model;
            if (model is not null) model.CoverageChanged += Apply;
        }
        Apply();
    }

    private void Apply()
    {
        if (_document is not null) _document.Changed -= Edited;
        _document = null;
        _marks = null;
        _isEdited = false;
        _coverage = _model?.Coverage;
        if (_coverage is { } coverage && Document is { } document)
        {
            // Read once per result, not per edit.
            _isEdited = !coverage.Matches(document.Text);
            if (!_isEdited)
            {
                _marks = new TextSegmentCollection<LineMark>(document);
                foreach (var line in coverage.Lines)
                    if (line.Number <= document.LineCount) _marks.Add(new LineMark(line) { StartOffset = document.GetLineByNumber(line.Number).Offset, Length = 0 });
            }
            _document = document;
            document.Changed += Edited;
        }
        ToolTip = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void Edited(object? sender, DocumentChangeEventArgs e)
    {
        if (_isEdited) return;
        _isEdited = true;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(_coverage is null ? 0 : 5, 0);

    protected override void OnRender(DrawingContext context)
    {
        if (_coverage is null || TextView is not { VisualLinesValid: true } view) return;
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // Hit-testable for the tooltip.
        var covered = _owner.TryFindResource("SuccessBrush") as Brush ?? Brushes.SeaGreen;
        var partial = _owner.TryFindResource("WarningBrush") as Brush ?? Brushes.Goldenrod;
        var missed = _owner.TryFindResource("DangerBrush") as Brush ?? Brushes.IndianRed;
        if (_isEdited) context.PushOpacity(0.4);
        foreach (var visual in view.VisualLines)
        {
            var state = Find(visual.FirstDocumentLine)?.State ?? LineCoverage.None;
            if (state == LineCoverage.None) continue;
            // Start at the text, below any lens row above the line.
            var top = visual.GetTextLineVisualYPosition(visual.TextLines[0], VisualYPosition.TextTop) - view.VerticalOffset;
            var height = visual.VisualTop + visual.Height - view.VerticalOffset - top;
            context.DrawRectangle(state == LineCoverage.Covered ? covered : state == LineCoverage.Partial ? partial : missed, null, new Rect(1, top, 3, height));
        }
        if (_isEdited) context.Pop();
    }

    private CoverageLine? Find(DocumentLine line)
    {
        if (_marks is null) return _coverage?.StateOf(line.LineNumber) == LineCoverage.None ? null : _coverage?.LineAt(line.LineNumber);
        foreach (var mark in _marks.FindOverlappingSegments(line.Offset, line.Length)) return mark.Line;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_coverage is null || TextView is null) return;
        var line = TextView.GetVisualLineFromVisualTop(e.GetPosition(TextView).Y + TextView.VerticalOffset)?.FirstDocumentLine;
        var text = line is null || Find(line) is not { } found ? null : Describe(found) + (_isEdited ? "\nThe file was edited since this run, so this may have moved." : "");
        if (!Equals(ToolTip, text)) ToolTip = text;
    }

    private static string Describe(CoverageLine line) => line.State switch
    {
        LineCoverage.NotCovered => "Not covered: no test ran this line",
        LineCoverage.Partial => $"Partly covered: {line.CoveredBranches} of {line.Branches} branches taken",
        _ => $"Covered: ran {(line.Hits == 1 ? "once" : $"{line.Hits:N0} times")}" + (line.Branches > 0 ? $", all {line.Branches} branches taken" : ""),
    };

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView != null) oldTextView.VisualLinesChanged -= Refresh;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView != null) newTextView.VisualLinesChanged += Refresh;
    }

    // Scrolling and edits build new visual lines; a file without coverage has nothing to draw again.
    private void Refresh(object? sender, EventArgs e)
    {
        if (_coverage is not null) InvalidateVisual();
    }
}
