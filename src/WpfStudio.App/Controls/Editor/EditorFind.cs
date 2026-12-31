using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Search;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// What a find panel lacks: how many matches there are and which one is selected, and finding in the lines that were selected
/// only. The panel keeps its matches and the way it finds them to itself. Where they cannot be reached, in another version of
/// AvalonEdit, the panel works as it does without this.
/// </summary>
public sealed class EditorFind : IBackgroundRenderer
{
    /// <summary>"3 of 12", "12" while no match is selected, "No matches", or nothing while there is nothing to find.</summary>
    public static readonly DependencyProperty SummaryProperty = DependencyProperty.RegisterAttached("Summary", typeof(string), typeof(EditorFind), new PropertyMetadata(""));
    /// <summary>The panel can find in a selection, which is what shows the switch for it.</summary>
    public static readonly DependencyProperty HasSelectionSwitchProperty = DependencyProperty.RegisterAttached("HasSelectionSwitch", typeof(bool), typeof(EditorFind), new PropertyMetadata(false));
    /// <summary>Only the text that was selected when this was set is searched, and replaced in.</summary>
    public static readonly DependencyProperty InSelectionProperty = DependencyProperty.RegisterAttached("InSelection", typeof(bool), typeof(EditorFind),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, InSelectionChanged));
    private static readonly DependencyProperty InstanceProperty = DependencyProperty.RegisterAttached("Instance", typeof(EditorFind), typeof(EditorFind));

    public static string GetSummary(DependencyObject target) => (string)target.GetValue(SummaryProperty);
    public static void SetSummary(DependencyObject target, string value) => target.SetValue(SummaryProperty, value);
    public static bool GetHasSelectionSwitch(DependencyObject target) => (bool)target.GetValue(HasSelectionSwitchProperty);
    public static void SetHasSelectionSwitch(DependencyObject target, bool value) => target.SetValue(HasSelectionSwitchProperty, value);
    public static bool GetInSelection(DependencyObject target) => (bool)target.GetValue(InSelectionProperty);
    public static void SetInSelection(DependencyObject target, bool value) => target.SetValue(InSelectionProperty, value);

    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo? StrategyField = typeof(SearchPanel).GetField("strategy", Hidden);
    private static readonly FieldInfo? RendererField = typeof(SearchPanel).GetField("renderer", Hidden);
    private static readonly PropertyInfo? ResultsProperty = RendererField?.FieldType.GetProperty("CurrentResults");
    private static readonly MethodInfo? UpdateMethod = typeof(SearchPanel).GetMethod("UpdateSearch", Hidden, []);

    private readonly SearchPanel _panel;
    private readonly TextArea _area;
    private readonly Action<string> _report;
    private TextDocument? _document;
    private AnchorSegment? _scope;
    private DispatcherOperation? _summary;

    private EditorFind(SearchPanel panel, TextArea area, Action<string> report)
    {
        _panel = panel;
        _area = area;
        _report = report;
    }

    /// <summary>Gives a text area the find panel, with its matches in the application's colour and their number.</summary>
    /// <param name="report">Says why finding in the selection was not possible. Null for a panel without the switch for it.</param>
    public static SearchPanel Install(TextArea area, Action<string>? report = null)
    {
        var panel = SearchPanel.Install(area);
        if (RendererField is null || ResultsProperty is null)
        {
            // The panel's own marker is a light green that hides the text it marks on a dark surface.
            if (Application.Current?.TryFindResource("FindMatchBrush") is Brush findMatch) panel.MarkerBrush = findMatch;
            return panel;
        }

        var find = new EditorFind(panel, area, report ?? (_ => { }));
        // The matches are drawn here: in the theme's colour of the moment, and as high as their text.
        panel.MarkerBrush = null;
        area.TextView.BackgroundRenderers.Add(new MatchRenderer(find));
        panel.SetValue(InstanceProperty, find);
        SetHasSelectionSwitch(panel, report is not null && StrategyField is not null && UpdateMethod is not null);
        panel.SearchOptionsChanged += (_, _) => find.OptionsChanged();
        area.SelectionChanged += (_, _) => find.SummarizeSoon();
        area.DocumentChanged += (_, _) => find.Follow(area.Document);
        find.Follow(area.Document);
        // Before the panel opens. It takes selected text as what to look for, unless that spans lines.
        CommandManager.AddPreviewExecutedHandler(area, (_, args) =>
        {
            if (args.Command == ApplicationCommands.Find) find.StartWithSelection();
        });
        panel.Loaded += (_, _) => find.SummarizeSoon();
        panel.Unloaded += (_, _) =>
        {
            // The panel also leaves with the tab it is in, and is as it was when that comes back.
            if (panel.IsClosed) SetInSelection(panel, false);
        };
        return panel;
    }

    /// <summary>The way to find with the panel's switches, kept to the selection it searches if it does.</summary>
    internal static ISearchStrategy Within(SearchPanel panel, ISearchStrategy strategy) =>
        panel.GetValue(InstanceProperty) is EditorFind { _scope: { } scope } ? new ScopedStrategy(strategy, scope) : strategy;

    private static void InSelectionChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target.GetValue(InstanceProperty) is EditorFind find) find.Scope(args.NewValue is true);
    }

    private void StartWithSelection()
    {
        if (!GetHasSelectionSwitch(_panel) || _area.Selection is not { IsEmpty: false, IsMultiline: true } selection || selection.SurroundingSegment.Length == _area.Document.TextLength) return;
        SetInSelection(_panel, false);
        SetInSelection(_panel, true);
    }

    private void Follow(TextDocument? document)
    {
        SetInSelection(_panel, false);
        if (_document is not null) WeakEventManager<TextDocument, EventArgs>.RemoveHandler(_document, nameof(TextDocument.TextChanged), TextChanged);
        _document = document;
        if (_document is not null) WeakEventManager<TextDocument, EventArgs>.AddHandler(_document, nameof(TextDocument.TextChanged), TextChanged);
        SummarizeSoon();
    }

    private void TextChanged(object? sender, EventArgs args) => SummarizeSoon();

    private void Scope(bool on)
    {
        if (on)
        {
            var selection = _area.Selection;
            // A match that was found is selected too, and there is no use in looking for it in itself.
            if (selection.IsEmpty || Matches().Any(match => match.Offset == selection.SurroundingSegment.Offset && match.Length == selection.SurroundingSegment.Length))
            {
                _report("Select the text to find in first");
                // Its button is still in the middle of switching on.
                _ = _panel.Dispatcher.BeginInvoke(() => SetInSelection(_panel, false));
                return;
            }
            _scope = new AnchorSegment(_area.Document, selection.SurroundingSegment);
            // The panel goes to the first match after the caret.
            _area.Caret.Offset = _scope.Offset;
            _area.TextView.BackgroundRenderers.Add(this);
        }
        else
        {
            if (_scope is null) return;
            _scope = null;
            _area.TextView.BackgroundRenderers.Remove(this);
        }
        _area.TextView.InvalidateLayer(Layer);
        try
        {
            UpdateMethod?.Invoke(_panel, null);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is SearchPatternException)
        {
            // What was typed last is no regular expression. The panel says so once it searches by itself.
        }
    }

    private void OptionsChanged()
    {
        // The panel made its way to find anew and searches right after this.
        if (_scope is not null && StrategyField?.GetValue(_panel) is ISearchStrategy strategy) StrategyField.SetValue(_panel, new ScopedStrategy(strategy, _scope));
        SummarizeSoon();
    }

    // The panel searches when the text changes, so this follows the text through the selection, once it is all done.
    private void SummarizeSoon()
    {
        if (_panel.IsClosed || _summary is { Status: DispatcherOperationStatus.Pending }) return;
        _summary = _panel.Dispatcher.InvokeAsync(() => SetSummary(_panel, Summarize()), DispatcherPriority.Background);
    }

    private string Summarize()
    {
        if (_panel.IsClosed || string.IsNullOrEmpty(_panel.SearchPattern)) return "";
        int count = 0, current = 0;
        var selection = _area.Selection.SurroundingSegment;
        foreach (var match in Matches())
        {
            count++;
            if (selection is not null && match.Offset == selection.Offset && match.Length == selection.Length) current = count;
        }
        return count == 0 ? "No matches" : current > 0 ? $"{current:N0} of {count:N0}" : $"{count:N0}";
    }

    private IEnumerable<ISearchResult> Matches() => RendererField?.GetValue(_panel) is { } renderer && ResultsProperty?.GetValue(renderer) is IEnumerable<ISearchResult> results ? results : [];

    public KnownLayer Layer => KnownLayer.Background;

    /// <summary>Tints the lines that are searched.</summary>
    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_scope is null || !textView.VisualLinesValid || textView.TryFindResource("HoverBrush") is not Brush tint) return;
        foreach (var rectangle in BackgroundGeometryBuilder.GetRectsForSegment(textView, _scope, extendToFullWidthAtLineEnd: true)) drawingContext.DrawRectangle(tint, null, rectangle);
    }

    private sealed class MatchRenderer(EditorFind find) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (find._panel.IsClosed || !textView.VisualLinesValid || textView.VisualLines.Count == 0 || textView.TryFindResource("FindMatchBrush") is not Brush fill) return;
            int first = textView.VisualLines[0].FirstDocumentLine.Offset, last = textView.VisualLines[^1].LastDocumentLine.EndOffset;
            foreach (var match in find.Matches())
            {
                if (match.Offset > last) break;
                if (match.EndOffset < first) continue;
                var shape = new BackgroundGeometryBuilder
                {
                    AlignToWholePixels = true,
                    CornerRadius = 3
                };
                TextRows.AddSelected(shape, textView, match);
                if (shape.CreateGeometry() is { } geometry) drawingContext.DrawGeometry(fill, null, geometry);
            }
        }
    }

    /// <summary>Finds as another does, but only what lies in a part of the text. That part follows the text as it is edited.</summary>
    private sealed class ScopedStrategy(ISearchStrategy inner, ISegment scope) : ISearchStrategy
    {
        public IEnumerable<ISearchResult> FindAll(ITextSource document, int offset, int length)
        {
            int start = Math.Max(offset, scope.Offset), end = Math.Min(offset + length, scope.EndOffset);
            return end < start ? [] : inner.FindAll(document, start, end - start);
        }

        public ISearchResult? FindNext(ITextSource document, int offset, int length) => FindAll(document, offset, length).FirstOrDefault();

        public bool Equals(ISearchStrategy? other) => other is ScopedStrategy scoped && scoped.Within(inner, scope);

        private bool Within(ISearchStrategy strategy, ISegment part) => inner.Equals(strategy) && ReferenceEquals(scope, part);
    }
}
