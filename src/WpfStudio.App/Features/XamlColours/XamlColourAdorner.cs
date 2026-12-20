using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;
using WpfStudio.Core.Text.XamlColours;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.Features.XamlColours;

/// <summary>
/// Colour swatches in the XAML editor: a small square before each colour literal and each resource reference that resolves to a colour.
/// They are found off the UI thread from the model's text, for the visible lines and a margin, after a pause in typing; an edit cancels the
/// search and moves the swatches already shown. The UI thread only draws them. Clicking a literal's swatch opens the colour picker, which
/// writes its change as one undo step; clicking a resource's swatch goes to the resource's definition.
/// </summary>
internal sealed class XamlColourAdorner
{
    private static readonly ConditionalWeakTable<EditorSurface, XamlColourAdorner> Installed = new();
    /// <summary>Lines scanned above and below the visible ones, so a short scroll finds its swatches already there.</summary>
    private const int MarginLines = 80;
    private readonly EditorSurface _owner;
    private readonly SwatchGenerator _generator;
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource? _scan;
    private TextDocument? _document;
    // Sorted by start. Each edit moves them in place; a scan replaces them.
    private List<Swatch> _swatches = [];
    private int _scannedFrom = -1, _scannedTo = -1;
    private WpfIndexSnapshot? _scannedIndex;
    private readonly Popup _popup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, PopupAnimation = PopupAnimation.Fade };
    private PickerSession? _session;

    /// <summary>A swatch: where its value is, the colour it shows, and for a resource what the key resolves to.</summary>
    internal sealed class Swatch(int start, int length, XamlColour colour, XamlColourToken token, XamlColourResolution? resolution)
    {
        public int Start = start, Length = length;
        public XamlColour Colour { get; } = colour;
        public XamlColourToken Token { get; } = token;
        public XamlColourResolution? Resolution { get; } = resolution;
        public bool IsLiteral => Token.Literal is not null;
    }

    private sealed record PickerSession(TextDocument Document, int Start, string Original, XamlColourPicker Picker, EditorViewModel Model)
    {
        public bool Cancelled { get; set; }
    }

    private XamlColourAdorner(EditorSurface owner)
    {
        _owner = owner;
        _generator = new SwatchGenerator(this);
        _timer = new DispatcherTimer(DispatcherPriority.Background, owner.Dispatcher);
        _timer.Tick += (_, _) => StartScan();
        owner.TextArea.TextView.ElementGenerators.Add(_generator);
        owner.DocumentChanged += (_, _) => Rebind();
        owner.Loaded += (_, _) =>
        {
            Rebind();
            ObserveModel(owner.ViewModel);
        };
        owner.Unloaded += (_, _) =>
        {
            Cancel();
            _timer.Stop();
            ClosePicker(accept: false);
            ObserveModel(null);
        };
        owner.TextArea.TextView.VisualLinesChanged += (_, _) =>
        {
            if (!VisibleRangeScanned()) Schedule(60);
        };
        owner.GotKeyboardFocus += (_, _) =>
        {
            if (_owner.ViewModel is { IsXaml: true } vm && !ReferenceEquals(vm.XamlColourIndex, _scannedIndex)) Schedule(60);
        };
        _popup.Closed += (_, _) => Finish();
        Rebind();
    }

    /// <summary>Adds colour swatches to an editor. One call in the editor's constructor.</summary>
    public static void Install(EditorSurface owner) => Installed.GetValue(owner, surface => new XamlColourAdorner(surface));

    internal static XamlColourAdorner? Of(EditorSurface owner) => Installed.TryGetValue(owner, out var adorner) ? adorner : null;

    internal IReadOnlyList<Swatch> Swatches => _swatches;
    internal XamlColourPicker? OpenPicker => _popup.IsOpen ? _session?.Picker : null;

    // ------------------------------------------------------------------ Finding swatches

    private EditorViewModel? _observed;

    private void ObserveModel(EditorViewModel? model)
    {
        if (ReferenceEquals(model, _observed)) return;
        if (_observed is not null) _observed.XamlColourPickRequested -= PickAtCaret;
        _observed = model;
        if (model is not null) model.XamlColourPickRequested += PickAtCaret;
    }

    // The surface gives each file a document of its own, so a new document means another file.
    private void Rebind()
    {
        if (_document is not null) _document.Changed -= OnDocumentChanged;
        _document = _owner.Document;
        if (_document is not null) _document.Changed += OnDocumentChanged;
        if (_owner.IsLoaded) ObserveModel(_owner.ViewModel);
        Cancel();
        ClosePicker(accept: false); // Another file: what was picked belongs to the one that was shown.
        if (_swatches.Count > 0)
        {
            _swatches = [];
            _owner.TextArea.TextView.Redraw();
        }
        _scannedFrom = _scannedTo = -1;
        _scannedIndex = null;
        Schedule(0);
    }

    // The only work on the typing path: move what is shown, and restart the pause before the next scan.
    private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        Cancel();
        if (_swatches.Count > 0)
        {
            var kept = new List<Swatch>(_swatches.Count);
            foreach (var swatch in _swatches)
                if (DecorationOffsets.MapRange(swatch.Start, swatch.Length, e.Offset, e.RemovalLength, e.InsertionLength) is { } moved)
                {
                    swatch.Start = moved.Start;
                    kept.Add(swatch);
                }
            _swatches = kept;
        }
        if (_scannedTo >= 0) _scannedTo = Math.Max(_scannedFrom, _scannedTo + e.InsertionLength - e.RemovalLength);
        Schedule(250);
    }

    private void Schedule(int milliseconds)
    {
        if (_owner.ViewModel is not { IsXaml: true })
        {
            if (_swatches.Count > 0)
            {
                _swatches = [];
                _owner.TextArea.TextView.Redraw();
            }
            return;
        }
        _timer.Stop();
        _timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _timer.Start();
    }

    private void Cancel()
    {
        _scan?.Cancel();
        _scan?.Dispose();
        _scan = null;
    }

    private (int From, int To)? VisibleRange()
    {
        var view = _owner.TextArea.TextView;
        var document = _owner.Document;
        if (document is null || document.LineCount == 0) return null;
        int first = 1, last = Math.Min(document.LineCount, 60);
        if (view.VisualLinesValid && view.VisualLines.Count > 0)
        {
            first = view.VisualLines[0].FirstDocumentLine.LineNumber;
            last = view.VisualLines[^1].LastDocumentLine.LineNumber;
        }
        return (document.GetLineByNumber(Math.Max(1, first - MarginLines)).Offset, document.GetLineByNumber(Math.Min(document.LineCount, last + MarginLines)).EndOffset);
    }

    private bool VisibleRangeScanned()
    {
        if (_owner.ViewModel is not { IsXaml: true } || _owner.Document is not { } document || document.TextLength > XamlColourScanner.MaximumLength) return true;
        var view = _owner.TextArea.TextView;
        if (!view.VisualLinesValid || view.VisualLines.Count == 0) return true;
        return _scannedFrom >= 0 && view.VisualLines[0].FirstDocumentLine.Offset >= _scannedFrom && view.VisualLines[^1].LastDocumentLine.EndOffset <= _scannedTo;
    }

    private void StartScan()
    {
        _timer.Stop();
        if (_owner.ViewModel is not { IsXaml: true } vm || !ReferenceEquals(vm, _owner.AttachedModel)) return;
        // The model's text is the editor's, kept as a string on every edit already: reading it costs nothing here.
        string text = vm.State.Content;
        if (text.Length > XamlColourScanner.MaximumLength || text.Length != _owner.Document.TextLength)
        {
            if (_swatches.Count > 0)
            {
                _swatches = [];
                _owner.TextArea.TextView.Redraw();
            }
            return;
        }
        if (VisibleRange() is not { } range) return;
        Cancel();
        _scan = new CancellationTokenSource();
        ScanAsync(vm, text, vm.State.Version, range.From, range.To, vm.XamlColourIndex, _scan.Token).Forget(vm.ReportFault);
    }

    private async Task ScanAsync(EditorViewModel vm, string text, long version, int from, int to, WpfIndexSnapshot? index, CancellationToken token)
    {
        string path = vm.State.Path;
        List<Swatch> found;
        try
        {
            found = await Task.Run(() => Find(text, from, to, index, path, token), token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (token.IsCancellationRequested || !ReferenceEquals(vm, _owner.AttachedModel) || vm.State.Version != version || _owner.Document.TextLength != text.Length) return;
        bool same = found.Count == _swatches.Count && found.Zip(_swatches).All(pair => pair.First.Start == pair.Second.Start && pair.First.Colour == pair.Second.Colour
            && pair.First.Length == pair.Second.Length && pair.First.Resolution?.Describe() == pair.Second.Resolution?.Describe());
        // Only the scanned range keeps swatches, so what an edit moves stays bounded by what is on screen.
        _scannedFrom = from;
        _scannedTo = to;
        _scannedIndex = index;
        if (same) return;
        _swatches = found;
        _owner.TextArea.TextView.Redraw(from, Math.Max(0, Math.Min(to, _owner.Document.TextLength) - from));
    }

    internal static List<Swatch> Find(string text, int from, int to, WpfIndexSnapshot? index, string path, CancellationToken token)
    {
        var swatches = new List<Swatch>();
        XamlColourResources? resources = null;
        foreach (var colourToken in XamlColourScanner.Scan(text, from, to, token))
        {
            if (colourToken.Literal is { } literal)
            {
                swatches.Add(new(colourToken.Start, colourToken.Length, literal.Colour, colourToken, null));
                continue;
            }
            if (index is null || colourToken.ResourceKey is not { } key) continue;
            resources ??= XamlColourResources.For(index, token);
            if (resources.Resolve(key, path) is { Colour: { } colour } resolution) swatches.Add(new(colourToken.Start, colourToken.Length, colour, colourToken, resolution));
        }
        return swatches;
    }

    // ------------------------------------------------------------------ Drawing

    private int IndexAtOrAfter(int offset)
    {
        int low = 0, high = _swatches.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_swatches[middle].Start < offset) low = middle + 1; else high = middle;
        }
        return low;
    }

    private UIElement CreateSwatch(Swatch swatch)
    {
        double size = Math.Max(8, Math.Round(_owner.FontSize * 0.75));
        var chip = new Border
        {
            Width = size, Height = size, Margin = new Thickness(1, 0, 4, 0), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
            Background = XamlColourBrushes.Checked(swatch.Colour), Tag = EditorAdornment.Tag, Cursor = Cursors.Hand, SnapsToDevicePixels = true,
        };
        chip.SetResourceReference(Border.BorderBrushProperty, "StrongBorderBrush");
        TextBlock.SetBaselineOffset(chip, size - 1);
        bool editable = !_owner.IsReadOnly;
        chip.ToolTip = swatch.Resolution is { } resolution
            ? resolution.Describe() + "\nClick to go to the definition"
            : swatch.Colour.Describe() + (editable ? "\nClick to change the colour" : "");
        bool pressed = false;
        chip.MouseLeftButtonDown += (_, e) =>
        {
            pressed = true;
            e.Handled = true;
        };
        chip.MouseLeave += (_, _) => pressed = false;
        chip.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            pressed = false;
            e.Handled = true;
            // Opened once the click is over: a popup opened while the button is down is closed again by the release.
            _ = _owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Activate(swatch));
        };
        return chip;
    }

    private void Activate(Swatch swatch)
    {
        if (!_swatches.Contains(swatch) || _owner.ViewModel is not { } vm) return;
        if (swatch.IsLiteral)
        {
            if (!_owner.IsReadOnly) Open(swatch.Token, swatch.Start);
            return;
        }
        // The editor's own go to definition, from the key, which also knows resources it could not colour.
        _owner.CaretOffset = Math.Clamp(swatch.Start + (swatch.Token.KeyStart - swatch.Token.Start) + 1, 0, _owner.Document.TextLength);
        vm.ActionCommand.Execute(EditorAction.Definition);
    }

    private sealed class SwatchGenerator(XamlColourAdorner adorner) : VisualLineElementGenerator
    {
        private int _emittedAt = -1;

        public override void StartGeneration(ITextRunConstructionContext context)
        {
            base.StartGeneration(context);
            _emittedAt = -1;
        }

        public override int GetFirstInterestedOffset(int startOffset)
        {
            var swatches = adorner._swatches;
            if (swatches.Count == 0) return -1;
            int index = adorner.IndexAtOrAfter(startOffset);
            if (index < swatches.Count && swatches[index].Start == _emittedAt) index++;
            if (index >= swatches.Count) return -1;
            int position = swatches[index].Start;
            return position <= CurrentContext.VisualLine.LastDocumentLine.EndOffset ? position : -1;
        }

        public override VisualLineElement? ConstructElement(int offset)
        {
            var swatches = adorner._swatches;
            int index = adorner.IndexAtOrAfter(offset);
            if (index >= swatches.Count || swatches[index].Start != offset || offset == _emittedAt) return null;
            _emittedAt = offset;
            return new SwatchElement(adorner.CreateSwatch(swatches[index]));
        }
    }

    private sealed class SwatchElement(UIElement element) : InlineObjectElement(0, element)
    {
        public override int GetNextCaretPosition(int visualColumn, System.Windows.Documents.LogicalDirection direction, CaretPositioningMode mode) => -1;
    }

    // ------------------------------------------------------------------ The picker

    /// <summary>"Pick colour…": the literal at the caret, found off the UI thread.</summary>
    private void PickAtCaret() => PickAtCaretAsync().Forget(_owner.ViewModel is { } vm ? vm.ReportFault : null);

    internal async Task PickAtCaretAsync()
    {
        if (_owner.ViewModel is not { IsXaml: true } vm || _owner.IsReadOnly) return;
        string text = vm.State.Content;
        long version = vm.State.Version;
        int caret = _owner.CaretOffset;
        var found = await Task.Run(() => XamlColourScanner.At(text, caret));
        if (!ReferenceEquals(vm, _owner.AttachedModel) || vm.State.Version != version) return;
        if (found?.Literal is null)
        {
            vm.LanguageStatus = found is null ? "Put the caret in a colour value to pick a colour" : "This colour comes from a resource; pick it where the resource is defined";
            return;
        }
        Open(found, found.Start);
    }

    /// <summary>Opens the picker for the literal at <paramref name="start"/>. Internal so tests can open it without a click.</summary>
    internal XamlColourPicker? Open(XamlColourToken token, int start)
    {
        if (_owner.ViewModel is not { } vm || token.Literal is null || _owner.Document is not { } document) return null;
        if (start < 0 || start + token.Length > document.TextLength || document.GetText(start, token.Length) != token.Text) return null;
        ClosePicker(accept: false);
        var model = new XamlColourPickerModel(token);
        var picker = new XamlColourPicker(model);
        var session = new PickerSession(document, start, token.Text, picker, vm);
        picker.Accepted += () =>
        {
            if (ReferenceEquals(_session, session)) ClosePicker(accept: true);
        };
        picker.Cancelled += () =>
        {
            if (ReferenceEquals(_session, session)) ClosePicker(accept: false);
        };
        _session = session;
        LoadResourcesAsync(model, vm.XamlColourIndex, token.IsColorTyped, vm.State.Path, vm.State.Content, start).Forget(vm.ReportFault);

        var view = _owner.TextArea.TextView;
        var location = document.GetLocation(start);
        _owner.ScrollTo(location.Line, location.Column);
        view.EnsureVisualLines();
        var top = view.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(location), VisualYPosition.LineTop) - view.ScrollOffset;
        var bottom = view.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(location), VisualYPosition.LineBottom) - view.ScrollOffset;
        _popup.PlacementTarget = view;
        _popup.PlacementRectangle = new Rect(new Point(top.X, top.Y), new Point(top.X + 1, bottom.Y));
        _popup.Child = picker;
        _popup.IsOpen = true;
        return picker;
    }

    private async Task LoadResourcesAsync(XamlColourPickerModel model, WpfIndexSnapshot? index, bool colorTyped, string path, string text, int offset)
    {
        if (index is null) return;
        var (keys, colours) = await Task.Run(() =>
        {
            var resources = XamlColourResources.For(index);
            return (resources.KeysByColour(colorTyped, path, text, offset), resources.ProjectColours());
        });
        model.SetResources(keys, colours);
    }

    /// <summary>Closes the picker as Enter does (<paramref name="accept"/>) or as Escape does.</summary>
    internal void ClosePicker(bool accept)
    {
        if (_session is { } session && !accept) session.Cancelled = true;
        _popup.IsOpen = false;
        Finish(); // Closed may come later while the popup fades; the session ends now, once.
    }

    // Enter and a click elsewhere both close the popup and apply; Escape closes it with the session cancelled.
    private void Finish()
    {
        if (_session is not { } session) return;
        _session = null;
        _popup.Child = null;
        if (session.Cancelled || _owner.IsReadOnly || !ReferenceEquals(_owner.Document, session.Document) || !ReferenceEquals(_owner.ViewModel, session.Model))
        {
            _owner.Focus();
            return;
        }
        var document = session.Document;
        // The text may have changed under the popup (a reload from disk): write only over the value that was picked from.
        if (session.Start + session.Original.Length > document.TextLength || document.GetText(session.Start, session.Original.Length) != session.Original) return;
        if (session.Picker.Model.Replacement(session.Model.State.Content) is { } replacement && replacement != session.Original)
        {
            using (document.RunUpdate()) document.Replace(session.Start, session.Original.Length, replacement);
        }
        _owner.Focus();
    }
}
