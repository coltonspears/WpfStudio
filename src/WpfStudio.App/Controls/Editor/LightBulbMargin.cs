using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Languages.Actions;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// A light bulb beside the caret line when Ctrl+. would offer something there: amber for a fix, quiet for a refactoring. It asks the
/// language worker and extensions once the caret has rested, never while typing, and a newer caret or edit cancels the question.
/// Clicking it opens the quick actions menu. In other files than C# ones there is only room for it once an extension has offered something.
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
    private bool _hasOffers;

    private LightBulbMargin(EditorSurface owner)
    {
        _owner = owner;
        // Long enough that moving through the text, or typing, asks nothing.
        _rest = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _rest.Tick += (_, _) => { _rest.Stop(); _ = ProbeAsync(); };
        owner.TextArea.Caret.PositionChanged += (_, _) => Restart();
        Unloaded += (_, _) => Hide();
    }

    private bool CanOffer => _owner.ViewModel is { IsReadOnly: false } model && (model.IsCSharp || model.CodeHelp is not null);

    /// <summary>Puts the margin last, beside the text.</summary>
    public static void Install(EditorSurface owner) => owner.TextArea.LeftMargins.Add(new LightBulbMargin(owner));

    protected override Size MeasureOverride(Size availableSize) => new(CanOffer && (_hasOffers || _owner.ViewModel is { IsCSharp: true }) ? BulbWidth : 0, 0);

    protected override void OnDocumentChanged(TextDocument? oldDocument, TextDocument? newDocument)
    {
        if (oldDocument != null) oldDocument.Changing -= DocumentChanging;
        base.OnDocumentChanged(oldDocument, newDocument);
        if (newDocument != null) newDocument.Changing += DocumentChanging;
        // Another file: it may not be C#, and the bulb belonged to the last one.
        _hasOffers = false;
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
        if (CanOffer && IsLoaded)
        {
            _rest.Start();
        }
    }

    private void Hide()
    {
        _rest.Stop();
        _probe?.Cancel();
        if (_kind == LightBulbKind.None && _line == 0) return;
        _kind = LightBulbKind.None; _line = 0;
        ToolTip = null; Cursor = null;
        InvalidateVisual();
    }

    private async Task ProbeAsync()
    {
        if (!CanOffer || _owner.ViewModel is not { } model || !IsVisible)
        {
            return;
        }

        _probe?.Cancel(); _probe?.Dispose();
        _probe = new CancellationTokenSource();
        var token = _probe.Token;
        int offset = _owner.CaretOffset, line = _owner.TextArea.Caret.Line;
        var kind = LightBulbKind.None;
        try
        {
            if (model.IsCSharp)
            {
                kind = await model.ProbeQuickActionsAsync(offset, token);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            // A stale buffer or a file outside the loaded projects has no answer; the bulb just stays away.
            kind = LightBulbKind.None;
        }

        if (kind != LightBulbKind.Fix && model.CodeHelp is { } help && !token.IsCancellationRequested)
        {
            kind = Max(kind, await ProbeExtensionsAsync(help, offset, token));
        }

        if (token.IsCancellationRequested || _owner.CaretOffset != offset || !ReferenceEquals(model, _owner.ViewModel)) return;
        _kind = kind; _line = kind == LightBulbKind.None ? 0 : line;
        ToolTip = kind == LightBulbKind.Fix ? "Fixes and refactorings (Ctrl+.)" : kind == LightBulbKind.Refactoring ? "Refactorings (Ctrl+.)" : null;
        Cursor = kind == LightBulbKind.None ? null : Cursors.Hand;
        InvalidateVisual();
    }

    private async Task<LightBulbKind> ProbeExtensionsAsync(ICodeHelp help, int offset, CancellationToken token = default)
    {
        try
        {
            var found = await help.ProbeActionsAsync(_owner.PlaceAt(offset), token);
            if (found is not null && !_hasOffers)
            {
                _hasOffers = true;
                InvalidateMeasure();
            }

            return found switch
            {
                CodeActionKind.Fix         => LightBulbKind.Fix,
                CodeActionKind.Refactoring => LightBulbKind.Refactoring,
                _                          => LightBulbKind.None
            };
        }
        catch (OperationCanceledException)
        {
            return LightBulbKind.None;
        }
    }

    private static LightBulbKind Max(LightBulbKind first, LightBulbKind second) => first > second ? first : second;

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
        context.Pop(); context.Pop();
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

    private static Geometry Frozen(Geometry geometry) { geometry.Freeze(); return geometry; }
}
