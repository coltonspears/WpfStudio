using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls.Editor;

/// <summary>Underlines the words no dictionary knows, once typing pauses. Until then those found before move with the text.</summary>
internal sealed class SpellingRenderer : IBackgroundRenderer
{
    // Longer files are generated, or logs.
    private const int MaximumCharacters = 1_000_000;
    private readonly EditorSurface _owner;
    private readonly DispatcherTimer _timer;
    private readonly ShiftingRanges<string> _words = new();
    private CancellationTokenSource? _reading;
    private SpellChecker? _observed;
    private Pen? _pen;

    public SpellingRenderer(EditorSurface owner)
    {
        _owner = owner;
        _timer = new(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Update(), owner.Dispatcher) { IsEnabled = false };
        owner.TextArea.TextView.BackgroundRenderers.Add(this);
    }

    public KnownLayer Layer => KnownLayer.Selection;

    private SpellChecker? Checker => _owner.ViewModel?.Preferences is { CheckSpelling: true } preferences ? preferences.Spelling : null;

    /// <summary>The unknown word at an offset, its end included.</summary>
    public (int Start, string Word)? At(int offset)
    {
        for (int index = Math.Max(0, _words.FirstStartingAt(offset) - 1); index < _words.Count && _words[index].Start <= offset; index++)
            if (_words[index] is var (start, length, word) && offset <= start + length && start + length <= _owner.Document.TextLength && _owner.Document.GetText(start, length) == word) return (start, word);
        return null;
    }

    public void Clear()
    {
        _timer.Stop();
        _reading?.Cancel();
        Observe(null);
        _words.Clear();
    }

    public void Shift(int offset, int removed, int inserted)
    {
        if (Checker is null) return;
        _words.Shift(offset, removed, inserted);
        _timer.Stop();
        _timer.Start();
    }

    public void ApplyPreferences()
    {
        if (!ReferenceEquals(Checker, _observed)) Update();
    }

    /// <summary>Checks the file, or takes the lines away when the setting is off.</summary>
    public void Update()
    {
        _timer.Stop();
        _reading?.Cancel();
        Observe(Checker);
        if (_observed is null || _owner.AttachedModel is not { } model || !SpellableText.Supports(model.State.Extension) || _owner.Document.TextLength > MaximumCharacters)
        {
            if (_words.Count == 0) return;
            _words.Clear();
            _owner.TextArea.TextView.InvalidateLayer(Layer);
            return;
        }
        ReadAsync(_observed, _owner.Document.CreateSnapshot(), model.State.Extension, (_reading = new()).Token).Forget(model.ReportFault);
    }

    private async Task ReadAsync(SpellChecker checker, ITextSource text, string extension, CancellationToken cancellationToken)
    {
        try
        {
            var unknown = await checker.FindUnknownAsync(text.Text, extension, cancellationToken);
            if (cancellationToken.IsCancellationRequested) return;
            _words.Set(unknown.Select(word => (word.Offset, word.Text.Length, word.Text)));
            _owner.TextArea.TextView.InvalidateLayer(Layer);
        }
        catch (OperationCanceledException)
        {
            // The text changed again.
        }
    }

    private void Observe(SpellChecker? checker)
    {
        if (ReferenceEquals(checker, _observed)) return;
        if (_observed is not null) _observed.OwnWordsChanged -= Update;
        _observed = checker;
        if (checker is not null) checker.OwnWordsChanged += Update;
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_words.Count == 0 || !textView.VisualLinesValid || textView.VisualLines.Count == 0) return;
        int first = textView.VisualLines[0].FirstDocumentLine.Offset, last = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        var pen = EditorSurface.ThemedPen(_owner.TryFindResource("SuccessBrush") as Brush ?? Brushes.SeaGreen, 1.1, ref _pen);
        for (int index = Math.Max(0, _words.FirstStartingAt(first)); index < _words.Count && _words[index].Start < last; index++)
        {
            var (start, length, _) = _words[index];
            if (length <= 0 || start + length > _owner.Document.TextLength) continue;
            foreach (Rect place in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = start, Length = length }))
                DiagnosticRenderer.DrawWave(drawingContext, pen, place.Left, place.Right, place.Bottom - 1);
        }
    }
}
