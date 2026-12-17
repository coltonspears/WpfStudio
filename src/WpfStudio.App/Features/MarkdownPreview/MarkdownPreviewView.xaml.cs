using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfStudio.App.Features.MarkdownPreview;
using WpfStudio.App.Features.QuickLook;
using WpfStudio.Contracts;
using WpfStudio.Core.Text.Markdown;

namespace WpfStudio.App.Controls;

/// <summary>
/// The rendered Markdown of a tab, over its editor. It renders only while visible, keeps the blocks whose source did not
/// change and replaces the rest, follows the editor's first visible line when side by side, and narrows the editor to
/// the text column so no line hides under the preview. It is in the Controls namespace because the editor's template in
/// ShellDocuments.xaml can only name types of a namespace its root declares: WPF's markup compiler rejects a namespace of
/// this assembly declared inside a template.
/// </summary>
public partial class MarkdownPreviewView : UserControl
{
    /// <summary>Pictures in the preview are decoded at most this wide; a README never needs more.</summary>
    private const int PictureSide = 4096;
    private readonly FlowDocument _document;
    private readonly Dictionary<string, Task<BitmapSource?>> _pictures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Block> _anchors = new(StringComparer.Ordinal);
    private List<(string Source, MarkdownBlock Model, Block Block)> _rendered = [];
    private int[] _lines = [];
    private MarkdownDocument? _shown;
    private MarkdownPreviewViewModel? _model;
    private EditorSurface? _surface;
    private ScrollViewer? _scroller;
    private bool _syncQueued;

    public MarkdownPreviewView()
    {
        InitializeComponent();
        _document = new FlowDocument { PagePadding = new Thickness(28, 14, 28, 28), FontFamily = new FontFamily("Segoe UI"), FontSize = 14, TextAlignment = TextAlignment.Left };
        _document.SetResourceReference(FlowDocument.ForegroundProperty, "TextBrush");
        _document.SetResourceReference(FlowDocument.BackgroundProperty, "EditorBrush");
        Viewer.Document = _document;
        DataContextChanged += (_, _) => Attach(DataContext as MarkdownPreviewViewModel);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += (_, _) => { ApplyMode(); if (IsVisible) Rebuild(); };
        PreviewPane.SizeChanged += (_, _) => UpdateEditorMargin();
        Attach(DataContext as MarkdownPreviewViewModel);
    }

    private void Attach(MarkdownPreviewViewModel? model)
    {
        if (ReferenceEquals(model, _model)) return;
        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
        _model = model;
        // Only a loaded view listens, so a tab's model does not keep views that are gone alive.
        if (_model is not null && IsLoaded) _model.PropertyChanged += OnModelChanged;
        ApplyMode();
        Rebuild();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(MarkdownPreviewViewModel.Document): Rebuild(); break;
            case nameof(MarkdownPreviewViewModel.Mode):
                ApplyMode();
                // Preview only hides the text: keys must not edit what cannot be seen.
                if (_model?.Mode == MarkdownPreviewMode.Preview) Viewer.Focus();
                else if (_model?.Mode == MarkdownPreviewMode.Text) _surface?.Focus();
                break;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (_model is not null) { _model.PropertyChanged -= OnModelChanged; _model.PropertyChanged += OnModelChanged; }
        _surface = FindEditor();
        if (_surface is not null) _surface.TextArea.TextView.ScrollOffsetChanged += OnEditorScrolled;
        ApplyMode();
        Rebuild();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
        if (_surface is null) return;
        _surface.TextArea.TextView.ScrollOffsetChanged -= OnEditorScrolled;
        _surface.Margin = new Thickness(0);
        _surface = null;
    }

    /// <summary>The editor this preview lies over: a sibling in the tab's editor grid.</summary>
    private EditorSurface? FindEditor()
    {
        DependencyObject? parent = VisualTreeHelper.GetParent(this);
        for (var depth = 0; parent is not null && depth < 8; depth++, parent = VisualTreeHelper.GetParent(parent))
            if (parent is Panel panel && panel.Children.OfType<EditorSurface>().FirstOrDefault() is { } surface) return surface;
        return null;
    }

    private void ApplyMode()
    {
        var split = _model?.Mode == MarkdownPreviewMode.Split;
        TextColumn.Width = split ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Splitter.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        UpdateEditorMargin();
        if (split) QueueSync();
    }

    /// <summary>Side by side, the editor ends where the preview starts, so its lines wrap and scroll in the text column.</summary>
    private void UpdateEditorMargin()
    {
        if (_surface is null) return;
        var cover = IsVisible && _model?.Mode == MarkdownPreviewMode.Split ? PreviewPane.ActualWidth + Splitter.Width : 0;
        if (Math.Abs(_surface.Margin.Right - cover) > 0.5) _surface.Margin = new Thickness(0, 0, cover, 0);
    }

    // ------------------------------------------------------------------ Rendering

    /// <summary>
    /// Shows the model's newest document. The blocks before and after the changed part are kept as they are; the blocks in
    /// between are taken from the old ones with the same source when there are any, and rendered otherwise. A block is kept
    /// only when it also parsed the same, since a reference link's address comes from a definition elsewhere in the file.
    /// </summary>
    private void Rebuild()
    {
        if (_model is null || !IsVisible || ReferenceEquals(_model.Document, _shown)) return;
        var model = _model.Document;
        _shown = model;
        var sources = model.Sources;
        int prefix = 0, suffix = 0;
        bool Same(int old, int now) => _rendered[old].Source == sources[now] && MarkdownComparison.RendersSame(_rendered[old].Model, model.Blocks[now]);
        while (prefix < _rendered.Count && prefix < sources.Count && Same(prefix, prefix)) prefix++;
        while (suffix < _rendered.Count - prefix && suffix < sources.Count - prefix && Same(_rendered.Count - 1 - suffix, sources.Count - 1 - suffix)) suffix++;

        var reusable = new Dictionary<string, Queue<(MarkdownBlock Model, Block Block)>>(StringComparer.Ordinal);
        foreach (var (source, parsed, block) in _rendered.Skip(prefix).Take(_rendered.Count - prefix - suffix))
        {
            _document.Blocks.Remove(block);
            if (!reusable.TryGetValue(source, out var queue)) reusable[source] = queue = new();
            queue.Enqueue((parsed, block));
        }
        var renderer = new MarkdownPreviewRenderer(_surface?.FontFamily ?? new FontFamily("Cascadia Code, Cascadia Mono, Consolas"), Math.Max(10, (_surface?.FontSize ?? 13) - 0.5), OnLink, CreatePicture);
        var rendered = new List<(string, MarkdownBlock, Block)>(sources.Count);
        rendered.AddRange(_rendered.Take(prefix));
        Block? previous = prefix > 0 ? _rendered[prefix - 1].Block : null;
        var firstKept = suffix > 0 ? _rendered[^suffix].Block : null;
        for (var i = prefix; i < sources.Count - suffix; i++)
        {
            var block = reusable.TryGetValue(sources[i], out var queue) && queue.TryDequeue(out var old) && MarkdownComparison.RendersSame(old.Model, model.Blocks[i])
                ? old.Block : renderer.Render(model.Blocks[i]);
            if (previous is not null) _document.Blocks.InsertAfter(previous, block);
            else if (firstKept is not null) _document.Blocks.InsertBefore(firstKept, block);
            else _document.Blocks.Add(block);
            previous = block;
            rendered.Add((sources[i], model.Blocks[i], block));
        }
        rendered.AddRange(_rendered.Skip(_rendered.Count - suffix));
        _rendered = rendered;
        _lines = [.. model.Blocks.Select(block => block.Line)];
        _anchors.Clear();
        for (var i = 0; i < model.Blocks.Count; i++)
            if (model.Blocks[i] is MarkdownHeading heading) _anchors.TryAdd(heading.Anchor, _rendered[i].Block);
        QueueSync();
    }

    private Image? CreatePicture(string url)
    {
        if (_model?.ImagePath(url) is not { } path) return null;
        var image = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        image.SetBinding(MaxWidthProperty, new Binding(nameof(ActualWidth)) { Source = Viewer, Converter = MarkdownPreviewWidthConverter.Instance });
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        ShowPictureAsync(image, path).Forget();
        return image;
    }

    /// <summary>Decodes off the UI thread, once per file version, and sets the picture when it is ready.</summary>
    private async Task ShowPictureAsync(Image image, string path)
    {
        var key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!_pictures.TryGetValue(key, out var loading)) _pictures[key] = loading = QuickLookImageLoader.LoadPictureAsync(path, PictureSide, CancellationToken.None);
        BitmapSource? picture;
        try { picture = await loading; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or OverflowException)
        {
            image.ToolTip = "The picture could not be shown: " + exception.Message;
            return;
        }
        if (picture is null) return;
        image.Source = picture;
        image.Width = picture.PixelWidth;
    }

    private void OnLink(string url)
    {
        if (url.StartsWith('#'))
        {
            var anchor = Uri.UnescapeDataString(url[1..]).ToLowerInvariant();
            if (_anchors.TryGetValue(anchor, out var block)) ScrollTo(block);
            return;
        }
        _model?.OpenLink(url);
    }

    // ------------------------------------------------------------------ Following the editor

    private void OnEditorScrolled(object? sender, EventArgs args) => QueueSync();

    /// <summary>Scrolling fires many times a second; the preview follows once per pass of the dispatcher.</summary>
    private void QueueSync()
    {
        if (_syncQueued || _model?.Mode != MarkdownPreviewMode.Split || !IsVisible) return;
        _syncQueued = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(SyncToEditor));
    }

    /// <summary>Puts the block that holds the editor's first visible line at the top of the preview.</summary>
    private void SyncToEditor()
    {
        _syncQueued = false;
        if (_surface is null || _model?.Mode != MarkdownPreviewMode.Split || _lines.Length == 0) return;
        var view = _surface.TextArea.TextView;
        var line = view.Document is null ? 1 : view.GetDocumentLineByVisualTop(view.ScrollOffset.Y)?.LineNumber ?? 1;
        var index = Array.BinarySearch(_lines, line);
        if (index < 0) index = ~index - 1;
        if (index < 0) { Scroller()?.ScrollToTop(); return; }
        ScrollTo(_rendered[Math.Min(index, _rendered.Count - 1)].Block);
    }

    private void ScrollTo(Block block)
    {
        if (Scroller() is not { } scroller || _document.Blocks.FirstBlock is not { } first) return;
        // Both positions are measured the same way, so their difference is the block's place in the document whatever
        // the scroll position is now.
        var top = block.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward);
        var origin = first.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward);
        if (top.IsEmpty || origin.IsEmpty) { block.BringIntoView(); return; }
        scroller.ScrollToVerticalOffset(Math.Max(0, top.Top - origin.Top));
    }

    private ScrollViewer? Scroller()
    {
        if (_scroller is not null) return _scroller;
        Viewer.ApplyTemplate();
        return _scroller = Viewer.Template?.FindName("PART_ContentHost", Viewer) as ScrollViewer ?? FindDescendant<ScrollViewer>(Viewer);
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (FindDescendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
