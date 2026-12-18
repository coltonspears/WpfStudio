using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Files.QuickLook;
using WpfStudio.Core.Text.Markdown;

namespace WpfStudio.App.Features.MarkdownPreview;

/// <summary>What a Markdown tab shows: its text, its text beside the rendered preview, or the preview alone.</summary>
public enum MarkdownPreviewMode { Text, Split, Preview }

/// <summary>
/// The rendered preview of a Markdown tab. Nothing happens until the preview is shown; then the text is parsed on a
/// worker thread 250 ms after typing stops, and only the newest parse is kept. Files over 300 KB are parsed when shown and
/// when the user presses Refresh, never while typing.
/// </summary>
public sealed partial class MarkdownPreviewViewModel(EditorViewModel editor) : ObservableObject
{
    /// <summary>Above this many characters the preview does not follow typing.</summary>
    public const int LiveLimit = 300 * 1024;
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(250);
    private long _changedAt;
    private bool _debouncing, _listening;
    private int _requested;

    /// <summary>For tests: where web links go.</summary>
    public IDesktopService Desktop { get; set; } = new DesktopService();

    public EditorViewModel Editor => editor;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsShown), nameof(IsSplit), nameof(ChipLabel), nameof(ChipHint))]
    public partial MarkdownPreviewMode Mode { get; set; }
    partial void OnModeChanged(MarkdownPreviewMode value)
    {
        if (value == MarkdownPreviewMode.Text) Stop();
        else Start();
    }

    public bool IsShown => Mode != MarkdownPreviewMode.Text;
    public bool IsSplit => Mode == MarkdownPreviewMode.Split;
    /// <summary>The chip names what the next press shows.</summary>
    public string ChipLabel => Mode switch { MarkdownPreviewMode.Text => "Preview", MarkdownPreviewMode.Split => "Preview only", _ => "Text" };
    public string ChipHint => Mode switch
    {
        MarkdownPreviewMode.Text => "Show the rendered Markdown beside the text",
        MarkdownPreviewMode.Split => "Show only the rendered Markdown",
        _ => "Show only the text",
    };

    /// <summary>The newest parse of the text.</summary>
    [ObservableProperty]
    public partial MarkdownDocument Document { get; set; } = MarkdownDocument.Empty;

    /// <summary>False for a file too large to follow typing; the preview then shows a Refresh button.</summary>
    [ObservableProperty]
    public partial bool IsLive { get; set; } = true;

    /// <summary>The folder relative links and pictures are resolved against.</summary>
    public string Folder => Path.GetDirectoryName(editor.State.Path) ?? "";

    [RelayCommand]
    private void Cycle() => Mode = Mode switch { MarkdownPreviewMode.Text => MarkdownPreviewMode.Split, MarkdownPreviewMode.Split => MarkdownPreviewMode.Preview, _ => MarkdownPreviewMode.Text };

    [RelayCommand]
    private Task RefreshAsync() => RenderAsync();

    private void Start()
    {
        if (!_listening) { editor.State.ContentChanged += OnContentChanged; _listening = true; }
        RenderAsync().Forget(editor.ReportFault);
    }

    private void Stop()
    {
        if (_listening) { editor.State.ContentChanged -= OnContentChanged; _listening = false; }
        // A parse still running is not wanted any more.
        _requested++;
    }

    /// <summary>On the UI thread, for every edit while the preview is shown: only notes the time.</summary>
    private void OnContentChanged(object? sender, EventArgs args)
    {
        if (!IsLive) return;
        _changedAt = Environment.TickCount64;
        if (_debouncing) return;
        _debouncing = true;
        DebounceAsync().Forget(editor.ReportFault);
    }

    private async Task DebounceAsync()
    {
        try
        {
            while (_changedAt + (long)Quiet.TotalMilliseconds - Environment.TickCount64 is var wait and > 0) await Task.Delay(TimeSpan.FromMilliseconds(wait));
        }
        finally { _debouncing = false; }
        if (IsShown) await RenderAsync();
    }

    /// <summary>Parses the current text off the UI thread and shows it, unless a newer parse has started meanwhile.</summary>
    public async Task RenderAsync()
    {
        var text = editor.State.Content;
        var request = ++_requested;
        IsLive = text.Length <= LiveLimit;
        var document = await Task.Run(() => MarkdownParser.Parse(text));
        if (request != _requested) return;
        Document = document;
    }

    /// <summary>
    /// A link in the preview was clicked. Web addresses open in the browser; a relative path opens in WpfStudio (a picture in
    /// quick look). Fragments within the file are scrolled to by the view.
    /// </summary>
    public void OpenLink(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var absolute) && !absolute.IsFile)
        {
            if (absolute.Scheme is "http" or "https") Desktop.OpenUrl(absolute.AbsoluteUri);
            return;
        }
        if (LocalPath(url) is { } path && File.Exists(path)) editor.RequestOpen(path);
    }

    /// <summary>The picture a Markdown image names, when it is a file WpfStudio can decode; null for a web address or anything else.</summary>
    public string? ImagePath(string url) => LocalPath(url) is { } path && QuickLookFileTypes.IsImage(path) && File.Exists(path) ? path : null;

    /// <summary>A relative or file: address resolved against the Markdown file's folder; null for any other address.</summary>
    private string? LocalPath(string url)
    {
        if (url.Length == 0) return null;
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var absolute)) return absolute.IsFile ? absolute.LocalPath : null;
            var end = url.IndexOfAny(['#', '?']);
            var relative = Uri.UnescapeDataString(end < 0 ? url : url[..end]);
            if (relative.Length == 0) return null;
            return Path.GetFullPath(Path.Combine(Folder, relative.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException) { return null; }
    }
}
