namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// The XAML designer, which draws the file being edited and knows its elements.
/// </summary>
public interface IXamlDesigner : IStudioFeature
{
    /// <summary>
    /// Opens a XAML file with the designer beside it.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>False when it isn't a XAML file that can be shown.</returns>
    Task<bool> OpenAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the designer shows now.
    /// </summary>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>Null when it has no file.</returns>
    Task<DesignerState?> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Selects an element.
    /// </summary>
    /// <param name="elementId">Its <see cref="XamlElement.Id"/> from the latest <see cref="DesignerState"/>.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>False when the designer has another drawing by now, without that element.</returns>
    Task<bool> SelectAsync(string elementId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The properties of the selected element.
    /// </summary>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>None when nothing is selected.</returns>
    Task<IReadOnlyList<ElementProperty>> ReadPropertiesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Calls back on the UI thread whenever the designer has drawn again or the selection has changed.
    /// </summary>
    /// <param name="changed">What to do then.</param>
    /// <returns>Ends it when disposed.</returns>
    IDisposable Follow(Action changed);
}
