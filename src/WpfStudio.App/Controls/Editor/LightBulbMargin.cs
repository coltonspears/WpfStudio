using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// A light bulb beside the caret line of a C# file when Ctrl+. would offer something there: amber for a fix, quiet for a
/// refactoring. It asks the language worker once the caret has rested, never while typing, and a newer caret or edit cancels the
/// question. Clicking it opens the quick actions menu.
/// </summary>
internal sealed class LightBulbMargin : AbstractMargin
{
    /// <summary>The same bulb as the "Bulb" glyph, on its 16-unit grid.</summary>
    private static readonly Geometry Bulb = Frozen(Geometry.Parse("M6.25,12 H9.75 M6.75,14 H9.25 M8,1.75 A4,4 0 0 0 5.6,8.95 C6,9.3 6.25,9.75 6.25,10.25 V10.5 H9.75 V10.25 C9.75,9.75 10,9.3 10.4,8.95 A4,4 0 0 0 8,1.75 Z"));
    private const double BulbWidth = 16;
    private readonly EditorSurface _owner;
    private readonly DispatcherTimer _rest;
    private CancellationTokenSource? _probe;
    private LightBulbKind _kind;
    private int _line;

    private LightBulbMargin(EditorSurface owner)
    {
        _owner = owner;
        // Long enough that moving through the text, or typing, asks nothing.
        _rest = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _rest.Tick += (_, _) =>
        {
            _rest.Stop();
            _ = ProbeAsync();
        };
        owner.TextArea.Caret.PositionChanged += (_, _) => Restart();
        Unloaded += (_, _) => Hide();
    }

    /// <summary>Puts the margin last, beside the text.</summary>
    public static void Install(EditorSurface owner) => owner.TextArea.LeftMargins.Add(new LightBulbMargin(owner));

    private bool Applies => _owner.ViewModel is { IsCSharp: true, IsReadOnly: false };

    protected override Size MeasureOverride(Size availableSize) => new(Applies ? BulbWidth : 0, 0);

    protected override void OnDocumentChanged(TextDocument? oldDocument, TextDocument? newDocument)
    {
        if (oldDocument != null) oldDocument.Changing -= DocumentChanging;
        base.OnDocumentChanged(oldDocument, newDocument);
        if (newDocument != null) newDocument.Changing += DocumentChanging;
        // Another file: it may not be C#, and the bulb belonged to the last one.
        Hide();
        InvalidateMeasure();
    }

    private void DocumentChanging(object? sender, DocumentChangeEventArgs e) => Hide();

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView != null) oldTextView.VisualLinesChanged -= Redraw;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView != null) newTextView.VisualLinesChanged += Redraw;
    }

    private void Redraw(object? sender, EventArgs e) => InvalidateVisual();

    private void Restart()
    {
        _rest.Stop();
        _probe?.Cancel();
        if (_kind != LightBulbKind.None && _owner.TextArea.Caret.Line != _line) Hide();
        if (Applies && IsLoaded) _rest.Start();
    }

    private void Hide()
    {
        _rest.Stop();
        _probe?.Cancel();
        if (_kind == LightBulbKind.None && _line == 0) return;
        _kind = LightBulbKind.None;
        _line = 0;
        ToolTip = null;
        Cursor = null;
        InvalidateVisual();
    }

    private async Task ProbeAsync()
    {
        if (_owner.ViewModel is not { IsCSharp: true, IsReadOnly: false } model || !IsVisible) return;
        _probe?.Cancel();
        _probe?.Dispose();
        _probe = new CancellationTokenSource();
        var token = _probe.Token;
        int offset = _owner.CaretOffset, line = _owner.TextArea.Caret.Line;
        LightBulbKind kind;
        try
        {
            kind = await model.ProbeQuickActionsAsync(offset, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        // A stale buffer or a file outside the loaded projects has no answer; the bulb just stays away.
        catch (Exception)
        {
            kind = LightBulbKind.None;
        }
        if (token.IsCancellationRequested || _owner.CaretOffset != offset || !ReferenceEquals(model, _owner.ViewModel)) return;
        _kind = kind;
        _line = kind == LightBulbKind.None ? 0 : line;
        ToolTip = kind == LightBulbKind.Fix ? "Fixes and refactorings (Ctrl+.)" : kind == LightBulbKind.Refactoring ? "Refactorings (Ctrl+.)" : null;
        Cursor = kind == LightBulbKind.None ? null : Cursors.Hand;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        // Transparent, not empty: clicks anywhere in the strip reach the margin.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_kind == LightBulbKind.None || _line == 0 || TextView is not { VisualLinesValid: true } view || view.GetVisualLine(_line) is not { } visual) return;
        var brush = (_kind == LightBulbKind.Fix ? _owner.TryFindResource("WarningBrush") : _owner.TryFindResource("MutedBrush")) as Brush ?? Brushes.Goldenrod;
        double size = Math.Min(BulbWidth, visual.Height), top = visual.VisualTop - view.VerticalOffset + (visual.Height - size) / 2;
        context.PushTransform(new TranslateTransform((RenderSize.Width - size) / 2, top));
        context.PushTransform(new ScaleTransform(size / 16, size / 16));
        context.DrawGeometry(null, new Pen(brush, 1.35) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Bulb);
        context.Pop();
        context.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_kind == LightBulbKind.None || TextView is not { } view) return;
        var visual = view.GetVisualLineFromVisualTop(e.GetPosition(view).Y + view.VerticalOffset);
        if (visual?.FirstDocumentLine.LineNumber != _line) return;
        e.Handled = true;
        _owner.ShowQuickActionsFromLightBulb();
    }

    private static Geometry Frozen(Geometry geometry)
    {
        geometry.Freeze();
        return geometry;
    }
}
