using WpfStudio.App.Features.MarkdownPreview;

namespace WpfStudio.App.ViewModels;

/// <summary>The rendered preview of a Markdown tab.</summary>
public sealed partial class EditorViewModel
{
    private MarkdownPreviewViewModel? _markdownPreview;

    public bool IsMarkdown => State.Extension is ".md" or ".markdown";

    /// <summary>
    /// The preview of a Markdown tab, created the first time the tab's context bar asks for it; null for other files. It
    /// does no work until it is shown.
    /// </summary>
    public MarkdownPreviewViewModel? MarkdownPreview => IsMarkdown ? _markdownPreview ??= new(this) : null;

    /// <summary>Opens another file in WpfStudio, as a related-file chip does.</summary>
    internal void RequestOpen(string path) => OpenRequested?.Invoke(path);
}
