using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Tags;

/// <summary>
/// Shows in an editor what the taggers and classifiers of extensions say about its text.
/// </summary>
internal sealed class ViewTags : IDisposable
{
    private readonly IReadOnlyList<IDisposable> _shown;

    /// <summary>
    /// Begins to show it.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="parts">Has the tags and the looks.</param>
    public ViewTags(EditorView view, ViewParts parts) =>
        _shown =
        [
            new ClassificationColorizer(view, parts),
            new MarkerRenderer(view, parts),
            new ErrorRenderer(view, parts),
            new InTextGenerator(view, parts),
        ];

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var shown in _shown)
        {
            shown.Dispose();
        }
    }
}
