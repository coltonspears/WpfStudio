namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// Draws XAML files without opening them.
/// </summary>
public interface IXamlPreviews : IStudioFeature
{
    /// <summary>
    /// Draws a window or view. Edits that aren't saved yet are in the picture.
    /// </summary>
    /// <param name="request">What to draw.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="InvalidOperationException">The file can't be drawn. The message says why.</exception>
    Task<XamlPreview> DrawAsync(XamlPreviewRequest request, CancellationToken cancellationToken = default);
}
