using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.Core;
using WpfStudio.Core.Markdown;

namespace WpfStudio.App.Features.Documents;

/// <summary>
/// Shows a <see cref="DocumentPreviewViewModel"/>'s Markdown as a page. While the text is edited only the blocks that
/// changed are built again, so the page neither flickers nor loses its place, and it scrolls along with the editor.
/// A page is built from its top in short steps with room for input between them: a long file takes most of a second.
/// </summary>
public partial class MarkdownView : UserControl
{
    /// <summary>The editor whose scrolling the page follows.</summary>
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(EditorSurface), typeof(MarkdownView), new PropertyMetadata(null, (owner, _) => ((MarkdownView)owner).Observe()));
    private static readonly DependencyPropertyKey PageWidthPropertyKey = DependencyProperty.RegisterReadOnly(nameof(PageWidth), typeof(double), typeof(MarkdownView), new PropertyMetadata(600.0));
    public static readonly DependencyProperty PageWidthProperty = PageWidthPropertyKey.DependencyProperty;

    /// <summary>How long one step of building a page may take before the window gets its turn. Laying out what it made takes several times as long.</summary>
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(5);
    /// <summary>The blocks of the first step, about what one screen shows, whatever they take: the page does not open empty.</summary>
    private const int FirstBlocks = 16;
    /// <summary>What is on the page: for every block of the document, or as many as are built so far, the element it became.</summary>
    private readonly List<Block> _blocks = [];
    /// <summary>The next step of building the page, while it is not complete.</summary>
    private DispatcherOperation? _building;
    private MarkdownDocument _shown = MarkdownDocument.Empty;
    private MarkdownRenderer? _renderer;
    private DocumentPreviewViewModel? _preview;
    private EditorSurface? _observed;
    private bool _isFollowing;
    /// <summary>Where the page was last put, and whether it is still meant to be there: no longer once the reader scrolled it.</summary>
    private double _place;
    private bool _isPlaced = true;

    public MarkdownView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Observe();
        Loaded += (_, _) => Observe();
        Unloaded += (_, _) => Observe();
        SizeChanged += (_, _) => FitPage();
        Viewer.PreviewMouseLeftButtonDown += OnMouseDown;
        Viewer.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(PageScrolled));
    }

    public EditorSurface? Editor { get => (EditorSurface?)GetValue(EditorProperty); set => SetValue(EditorProperty, value); }
    /// <summary>The width of the text on the page, which pictures are not to exceed.</summary>
    public double PageWidth { get => (double)GetValue(PageWidthProperty); private set => SetValue(PageWidthPropertyKey, value); }

    private ScrollViewer? Scroller => field ??= Viewer.Template?.FindName("PART_ContentHost", Viewer) as ScrollViewer;

    /// <summary>Attaches to what is to be shown now: a view is taken off the screen with its tab and can come back with another document.</summary>
    private void Observe()
    {
        var preview = IsLoaded && DataContext is DocumentPreviewViewModel { Kind: PreviewKind.Markdown } shown ? shown : null;
        if (!ReferenceEquals(preview, _preview))
        {
            if (_preview is { } previous)
            {
                previous.PropertyChanged -= PreviewChanged; previous.AnchorRequested -= ShowAnchor;
                previous.ScrollOffset = _isPlaced && double.IsFinite(_place) ? _place : Scroller?.VerticalOffset ?? 0;
            }
            _preview = preview;
            _building?.Abort();
            _building = null;
            Viewer.Opacity = 1;
            Page.Blocks.Clear(); _blocks.Clear(); _shown = MarkdownDocument.Empty; _renderer = null;
            _place = 0; _isPlaced = true;
            if (preview is not null)
            {
                _renderer = new(preview, this);
                FitPage();
                preview.PropertyChanged += PreviewChanged; preview.AnchorRequested += ShowAnchor;
                Update();
            }
        }
        var editor = IsLoaded ? Editor : null;
        if (ReferenceEquals(editor, _observed)) return;
        if (_observed is { } old) old.TextArea.TextView.ScrollOffsetChanged -= EditorScrolled;
        _observed = editor;
        if (editor is not null) editor.TextArea.TextView.ScrollOffsetChanged += EditorScrolled;
    }

    private void PreviewChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DocumentPreviewViewModel.Markdown)) Update();
        else if (args.PropertyName == nameof(DocumentPreviewViewModel.Mode)) FollowEditorSoon();
    }

    private void Update()
    {
        if (_preview?.Markdown is not { } document || _renderer is not { } renderer || ReferenceEquals(document, _shown)) return;
        if (_blocks.Count == 0)
        {
            _shown = document;
            if (document.Blocks.Count == 0) return;
            Build(count: FirstBlocks);
            // Until the place it was left at is there, the page would be seen sliding down to it.
            if (_building is not null && (_preview.Mode == DocumentLayout.Split ? _observed is { VerticalOffset: > 0 } : _preview.ScrollOffset > 0)) Viewer.Opacity = 0;
            RestoreScrollSoon();
            return;
        }
        BuildRest();
        int start = 0, end = 0;
        // A link definition can change any paragraph, so after one changed nothing is known to look the same.
        if (document.References == _shown.References)
        {
            var most = Math.Min(document.Keys.Count, _shown.Keys.Count);
            while (start < most && document.Keys[start] == _shown.Keys[start]) start++;
            while (end < most - start && document.Keys[^(end + 1)] == _shown.Keys[^(end + 1)]) end++;
        }
        for (var index = start; index < _blocks.Count - end; index++) Page.Blocks.Remove(_blocks[index]);
        _blocks.RemoveRange(start, _blocks.Count - end - start);
        Block[] added = [.. document.Blocks.Skip(start).Take(document.Blocks.Count - end - start).Select(renderer.Create)];
        if (start < _blocks.Count) foreach (var block in added) Page.Blocks.InsertBefore(_blocks[start], block); else Page.Blocks.AddRange(added);
        _blocks.InsertRange(start, added);
        _shown = document;
    }

    /// <summary>Adds the next blocks to the end of the page: at least so many, and more until the step is over.</summary>
    private void Build(int count)
    {
        _building = null;
        if (_renderer is not { } renderer) return;
        var clock = Stopwatch.StartNew();
        for (int added = 0; _blocks.Count < _shown.Blocks.Count && (added < count || clock.Elapsed < Step); added++)
        {
            var block = renderer.Create(_shown.Blocks[_blocks.Count]);
            Page.Blocks.Add(block);
            _blocks.Add(block);
        }
        // Background comes after input and after the layout of what was added.
        if (_blocks.Count < _shown.Blocks.Count) _building = Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Build(count: 1));
        else if (Viewer.Opacity < 1) _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Viewer.Opacity = 1);
    }

    /// <summary>Completes the page at once, for what needs all of it.</summary>
    private void BuildRest()
    {
        if (_building is not { } next) return;
        next.Abort();
        Build(count: int.MaxValue);
    }

    /// <summary>The text's width is the view's, less the page's margins and its scroll bar.</summary>
    private void FitPage()
    {
        if (ActualWidth <= 0) return;
        PageWidth = Math.Max(120, ActualWidth - Page.PagePadding.Left - Page.PagePadding.Right - SystemParameters.VerticalScrollBarWidth);
        if (_renderer is { } renderer) renderer.PageWidth = PageWidth;
    }

    // ------------------------------------------------------------------ Scrolling
    private void RestoreScrollSoon() => _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (_preview?.Mode == DocumentLayout.Split) FollowEditor();
        else if (_preview is { ScrollOffset: > 0 } preview) Place(preview.ScrollOffset);
    });

    private void Place(double offset)
    {
        _place = Math.Max(0, offset); _isPlaced = true;
        if (Scroller is not { } scroller) return;
        scroller.ScrollToVerticalOffset(_place);
        if (_place <= scroller.ScrollableHeight) Viewer.Opacity = 1;
    }

    /// <summary>Pictures arrive after the text and make the page longer, above the place it was put at or before there was room for it.</summary>
    private void PageScrolled(object sender, ScrollChangedEventArgs args)
    {
        // Code that is too wide for the page scrolls by itself.
        if (_preview is not { } preview || Scroller is not { } scroller || !ReferenceEquals(args.OriginalSource, scroller)) return;
        if (args.ExtentHeightChange == 0 && args.ViewportHeightChange == 0)
        {
            if (args.VerticalChange != 0) _isPlaced = Math.Abs(args.VerticalOffset - Math.Min(_place, scroller.ScrollableHeight)) < 1;
        }
        else if (!_isPlaced) return;
        else if (preview.Mode == DocumentLayout.Split) FollowEditorSoon();
        else if (args.VerticalOffset < _place) Place(_place);
    }

    private void EditorScrolled(object? sender, EventArgs args) => FollowEditorSoon();

    /// <summary>Once for all the scrolling of one frame, and after the editor has laid out its lines.</summary>
    private void FollowEditorSoon()
    {
        if (_isFollowing || _preview?.Mode != DocumentLayout.Split) return;
        _isFollowing = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { _isFollowing = false; FollowEditor(); });
    }

    /// <summary>
    /// Puts what the editor shows at the same height beside it: between two blocks, as far as the editor is between their
    /// lines. The height it goes by moves from the top of the view to its bottom as the editor goes from the first line to
    /// the last, so that both begin and end together however much longer one of them is.
    /// </summary>
    private void FollowEditor()
    {
        if (_preview?.Mode != DocumentLayout.Split || _observed is not { IsVisible: true, Document: { } source } editor || Scroller is not { } scroller || _blocks.Count == 0) return;
        var view = editor.TextArea.TextView;
        var range = editor.ExtentHeight - editor.ViewportHeight;
        var progress = range > 0 ? Math.Clamp(editor.VerticalOffset / range, 0, 1) : 0;
        if (progress is <= 0 or >= 1) { Place(progress <= 0 ? 0 : double.PositiveInfinity); return; }
        var at = editor.VerticalOffset + progress * editor.ViewportHeight;
        if (view.GetDocumentLineByVisualTop(at) is not { } beside) return;
        var line = beside.LineNumber + Math.Clamp((at - view.GetVisualTopByDocumentLine(beside.LineNumber)) / view.DefaultLineHeight, 0, 1);
        var index = IndexOfLine(line);
        // Not built yet. The page grows by it, and that asks again.
        if (index >= _blocks.Count) return;
        var (above, aboveLine) = index < 0 ? (0.0, 1.0) : (Top(index, scroller), _shown.Blocks[index].Line);
        var (below, belowLine) = index + 1 < _blocks.Count ? (Top(index + 1, scroller), _shown.Blocks[index + 1].Line) : (scroller.ExtentHeight, source.LineCount + 1);
        if (double.IsNaN(above) || double.IsNaN(below)) return;
        var place = above + (below - above) * Math.Clamp((line - aboveLine) / Math.Max(1, belowLine - aboveLine), 0, 1);
        Place(place - progress * scroller.ViewportHeight);
    }

    /// <summary>The last block that starts on or before a line, or -1.</summary>
    private int IndexOfLine(double line)
    {
        int low = 0, high = _shown.Blocks.Count - 1;
        while (low <= high) { var middle = (low + high) / 2; if (_shown.Blocks[middle].Line <= line) low = middle + 1; else high = middle - 1; }
        return high;
    }

    /// <summary>How far down the page a block is, or NaN before the page was laid out.</summary>
    private double Top(int index, ScrollViewer scroller)
    {
        var place = _blocks[index].ContentStart.GetCharacterRect(LogicalDirection.Forward);
        return place.IsEmpty ? double.NaN : place.Top + scroller.VerticalOffset;
    }

    private void ShowAnchor(string anchor)
    {
        if (Scroller is not { } scroller) return;
        if (anchor is "" or "top") { Place(0); return; }
        BuildRest();
        for (var index = 0; index < _blocks.Count; index++)
            if (_shown.Blocks[index] is MarkdownHeading heading && heading.Anchor == anchor)
            {
                if (Top(index, scroller) is var top && !double.IsNaN(top)) Place(top - 10);
                return;
            }
    }

    /// <summary>A double click goes to the text of what was clicked on, if the text is on screen. Otherwise it only selects a word.</summary>
    private void OnMouseDown(object sender, MouseButtonEventArgs args)
    {
        if (args.ClickCount == 2 && Scroller is { } scroller) ShowSourceAt(args.GetPosition(scroller).Y);
    }

    /// <param name="y">How far down the view, whatever the page is scrolled to.</param>
    internal void ShowSourceAt(double y)
    {
        if (_preview is not { Mode: DocumentLayout.Split } preview || Scroller is not { } scroller) return;
        var at = y + scroller.VerticalOffset;
        int low = 0, high = _blocks.Count - 1;
        while (low <= high) { var middle = (low + high) / 2; if (Top(middle, scroller) <= at) low = middle + 1; else high = middle - 1; }
        if (high >= 0) preview.ShowLine(_shown.Blocks[high].Line);
    }
}
